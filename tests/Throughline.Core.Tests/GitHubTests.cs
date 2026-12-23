using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Throughline.GitHub;

namespace Throughline.Core.Tests;

/// <summary>Reading a document from GitHub and proposing changes to it, against a GitHub that answers from a table.</summary>
public class GitHubTests
{
    /// <summary>Answers "GET repos/o/r/..." from a table and remembers what was sent.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public readonly Dictionary<string, (HttpStatusCode Status, string Body)> Routes = [];
        public readonly List<(string Route, string? Body, string? Auth)> Sent = [];
        public readonly Dictionary<string, byte[]> Files = [];
        public readonly List<string> Agents = [];

        public FakeGitHub On(string route, object body, HttpStatusCode status = HttpStatusCode.OK)
        {
            Routes[route] = (status, body as string ?? System.Text.Json.JsonSerializer.Serialize(body));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var route = $"{request.Method} {request.RequestUri!.AbsoluteUri.Replace(GitHubApi.Root, "")}";
            Sent.Add((route, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancel), request.Headers.Authorization?.ToString()));
            Agents.Add(request.Headers.UserAgent.ToString());
            if (Files.TryGetValue(route, out var bytes)) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            var (status, body) = Routes.TryGetValue(route, out var r) ? r : (HttpStatusCode.NotFound, """{"message":"Not Found"}""");
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    private static FakeGitHub Repo() => new FakeGitHub()
        .On("GET repos/o/r/git/ref/heads/main", new { @object = new { sha = "c1" } })
        .On("GET repos/o/r/git/trees/c1?recursive=1", new
        {
            truncated = false,
            tree = new object[]
            {
                new { path = "README.md", type = "blob", sha = "b0" },
                new { path = ".throughline", type = "tree", sha = "t1" },
                new { path = ".throughline/project.thrln", type = "blob", sha = "b1" },
                new { path = ".throughline/stories/US-01.thrln", type = "blob", sha = "b2" },
                new { path = ".throughline/notes.md", type = "blob", sha = "b3" },
                new { path = "samples/x/project.thrln", type = "blob", sha = "b4" },
            },
        })
        .On("GET repos/o/r/git/blobs/b1", new { encoding = "base64", content = B64("format: throughline/1\n") })
        .On("GET repos/o/r/git/blobs/b2", new { encoding = "base64", content = B64("id: US-01\n") });

    [Fact]
    public async Task LoadsTheThroughlineFolderAndOnlyItsDocumentFiles()
    {
        var gh = Repo();
        var doc = await new GitHubApi(new HttpClient(gh), "tok").Load("o/r", "main");
        Assert.NotNull(doc);
        Assert.Equal(".throughline", doc.Folder);
        Assert.Equal("c1", doc.Commit);
        Assert.Equal(["project.thrln", "stories/US-01.thrln"], doc.Files.Select(f => f.Path));
        Assert.Equal("id: US-01\n", doc.Files[1].Text);
        Assert.Equal(".throughline/stories/US-01.thrln", doc.PathOf("stories/US-01.thrln"));
        Assert.All(gh.Sent, s => Assert.Equal("Bearer tok", s.Auth));
    }

    [Fact]
    public void FolderIsTheOneAskedForThenThroughlineThenTheNearestToTheRoot()
    {
        string[] paths = ["a/b/project.thrln", "c/project.thrln", "README.md"];
        Assert.Equal("c", GitHubApi.FindFolder(paths));
        Assert.Equal("a/b", GitHubApi.FindFolder(paths, "a/b/"));
        Assert.Null(GitHubApi.FindFolder(paths, "x"));
        Assert.Equal(".throughline", GitHubApi.FindFolder([.. paths, ".throughline/project.thrln"]));
        Assert.Equal("", GitHubApi.FindFolder([.. paths, "project.thrln"]));
        Assert.Null(GitHubApi.FindFolder(["README.md"]));
    }

    [Fact]
    public async Task ProposeMakesOneCommitOnTheReadCommitABranchAndAPullRequest()
    {
        var gh = Repo()
            .On("GET repos/o/r/git/commits/c1", new { tree = new { sha = "tree0" } })
            .On("POST repos/o/r/git/trees", new { sha = "tree1" }, HttpStatusCode.Created)
            .On("POST repos/o/r/git/commits", new { sha = "c2" }, HttpStatusCode.Created)
            .On("POST repos/o/r/git/refs", new { @ref = "refs/heads/throughline/x" }, HttpStatusCode.Created)
            .On("POST repos/o/r/pulls", new { number = 7, html_url = "https://github.com/o/r/pull/7" }, HttpStatusCode.Created);
        var api = new GitHubApi(new HttpClient(gh), "tok");
        var doc = (await api.Load("o/r", "main"))!;

        var pr = await api.Propose(doc, [new FileChange("stories/US-01.thrln", "id: US-01\ntitle: T\n"), new FileChange("tasks/T-1.thrln", null)], "throughline/x", "Зміни", "Опис");

        Assert.Equal(7, pr.Number);
        Assert.Equal("c2", pr.Commit);
        Assert.Equal("https://github.com/o/r/pull/7", pr.Url);
        var tree = JsonNode.Parse(gh.Sent.Single(s => s.Route == "POST repos/o/r/git/trees").Body!)!;
        Assert.Equal("tree0", tree["base_tree"]!.GetValue<string>());
        var entries = tree["tree"]!.AsArray();
        Assert.Equal(".throughline/stories/US-01.thrln", entries[0]!["path"]!.GetValue<string>());
        Assert.Equal("id: US-01\ntitle: T\n", entries[0]!["content"]!.GetValue<string>());
        Assert.Equal(".throughline/tasks/T-1.thrln", entries[1]!["path"]!.GetValue<string>());
        Assert.True(entries[1]!.AsObject().ContainsKey("sha"));
        Assert.Null(entries[1]!["sha"]);
        var commit = JsonNode.Parse(gh.Sent.Single(s => s.Route == "POST repos/o/r/git/commits").Body!)!;
        Assert.Equal("c1", commit["parents"]![0]!.GetValue<string>());
        Assert.Equal("refs/heads/throughline/x", JsonNode.Parse(gh.Sent.Single(s => s.Route == "POST repos/o/r/git/refs").Body!)!["ref"]!.GetValue<string>());
        var pull = JsonNode.Parse(gh.Sent.Single(s => s.Route == "POST repos/o/r/pulls").Body!)!;
        Assert.Equal("main", pull["base"]!.GetValue<string>());
        Assert.Equal("throughline/x", pull["head"]!.GetValue<string>());
    }

    [Fact]
    public async Task PushAddsACommitOnTopOfTheLastOneAndMovesTheBranch()
    {
        var gh = Repo()
            .On("GET repos/o/r/git/commits/c2", new { tree = new { sha = "tree1" } })
            .On("POST repos/o/r/git/trees", new { sha = "tree2" }, HttpStatusCode.Created)
            .On("POST repos/o/r/git/commits", new { sha = "c3" }, HttpStatusCode.Created)
            .On("PATCH repos/o/r/git/refs/heads/throughline/x", new { @object = new { sha = "c3" } });
        var api = new GitHubApi(new HttpClient(gh), "tok");
        var source = new RepositoryDocument("o/r", "main", "c2", ".throughline", []);
        var pr = await api.Push(source, new Proposal(7, "u", "throughline/x", "c2"), [new FileChange("project.thrln", "x: 1\n")], "Ще зміни");
        Assert.Equal("c3", pr.Commit);
        Assert.Equal("c2", JsonNode.Parse(gh.Sent.Single(s => s.Route == "POST repos/o/r/git/commits").Body!)!["parents"]![0]!.GetValue<string>());
        var moved = JsonNode.Parse(gh.Sent.Single(s => s.Route.StartsWith("PATCH")).Body!)!;
        Assert.Equal("c3", moved["sha"]!.GetValue<string>());
        Assert.False(moved["force"]!.GetValue<bool>());
        await Assert.ThrowsAsync<GitHubException>(() => api.Push(source, pr, [], "порожньо"));
    }

    [Fact]
    public async Task RefusalsAreExplained()
    {
        var api = new GitHubApi(new HttpClient(new FakeGitHub().On("GET user", """{"message":"Bad credentials"}""", HttpStatusCode.Unauthorized)), "tok");
        var e = await Assert.ThrowsAsync<GitHubException>(() => api.User());
        Assert.Equal(401, e.Status);
        Assert.Contains("увійдіть ще раз", e.Message);
        var missing = await Assert.ThrowsAsync<GitHubException>(() => new GitHubApi(new HttpClient(Repo()), "t").Load("o/r", "dev"));
        Assert.Equal("Такої гілки немає.", missing.Message);
    }

    [Fact]
    public async Task RepositoriesComeFromEveryInstallation()
    {
        var gh = new FakeGitHub()
            .On("GET user/installations?per_page=100", new { installations = new[] { new { id = 1 }, new { id = 2 } } })
            .On("GET user/installations/1/repositories?per_page=100&page=1", new { repositories = new[] { new { full_name = "o/b", default_branch = "main", permissions = new { push = true } } } })
            .On("GET user/installations/2/repositories?per_page=100&page=1", new { repositories = new[] { new { full_name = "a/c", default_branch = "dev", permissions = new { push = false } } } });
        var repos = await new GitHubApi(new HttpClient(gh), "tok").Repositories();
        Assert.Equal([new GitHubRepository("a/c", "dev", false), new GitHubRepository("o/b", "main", true)], repos);
    }

    [Fact]
    public void OnlyFilesThatMeanSomethingElseAreChanged()
    {
        DocumentFile[] before = [new("project.thrln", "# коментар\nformat: throughline/1\nvision:\n  product: A\n  owner: B\n"), new("stories/US-01.thrln", "id: US-01\ntitle: Old\n"), new("tasks/T-1.thrln", "id: T-1\n")];
        DocumentFile[] after = [new("project.thrln", "format: \"throughline/1\"\nvision:\n  owner: B\n  product: A\n"), new("stories/US-01.thrln", "id: US-01\ntitle: New\n"), new("stories/US-02.thrln", "id: US-02\n")];
        var changes = FileChanges.Between(before, after);
        Assert.Equal([new FileChange("stories/US-01.thrln", "id: US-01\ntitle: New\n"), new FileChange("stories/US-02.thrln", "id: US-02\n"), new FileChange("tasks/T-1.thrln", null)], changes);
    }

    [Fact]
    public void TheRealWriterLeavesAnUntouchedSampleUnchanged()
    {
        var files = TestData.RoomBookingFiles().Select(f => new DocumentFile(f.Path, f.Text)).ToList();
        var doc = Yaml.DocumentYaml.LoadFiles([.. files.Select(f => (f.Path, f.Text))]).Document!;
        var written = Yaml.DocumentYamlWriter.WriteFolder(doc).Select(f => new DocumentFile(f.Key, f.Value)).ToList();
        Assert.Empty(FileChanges.Between(files, written));

        var dec = doc.Decisions!.First(x => x.Id == "DEC-01");
        dec.Choice = "Так";
        var decided = Yaml.DocumentYamlWriter.WriteFolder(doc).Select(f => new DocumentFile(f.Key, f.Value)).ToList();
        Assert.Equal(["decisions.thrln"], FileChanges.Between(files, decided).Select(c => c.Path));
    }

    [Fact]
    public void AuthorizeUrlEscapesItsParts()
    {
        Assert.Equal("https://github.com/login/oauth/authorize?client_id=Iv1.x&redirect_uri=https%3A%2F%2Fa.github.io%2FT%2F&state=s%2F1",
            OAuth.AuthorizeUrl("Iv1.x", "https://a.github.io/T/", "s/1"));
    }

    [Fact]
    public void TokenEndpointIsAnAbsoluteAddress()
    {
        Assert.Equal("https://x.azurewebsites.net/api/token", OAuth.Endpoint(" x.azurewebsites.net/api/token\n"));
        Assert.Equal("https://x.azurewebsites.net/api/token", OAuth.Endpoint("https://x.azurewebsites.net/api/token"));
        Assert.Equal("http://localhost:7071/api/token", OAuth.Endpoint("http://localhost:7071/api/token"));
        Assert.Equal("", OAuth.Endpoint(""));
        Assert.Equal("", OAuth.Endpoint(null));
        Assert.Equal("", OAuth.Endpoint("ftp://x/api/token"));
    }

    [Fact]
    public void OnlyTheSiteOriginsMayAskForAToken()
    {
        const string allowed = "https://a.github.io, http://localhost:5199/";
        Assert.True(OAuth.IsAllowedOrigin("https://a.github.io", allowed));
        Assert.True(OAuth.IsAllowedOrigin("http://localhost:5199", allowed));
        Assert.False(OAuth.IsAllowedOrigin("https://a.github.io.evil.com", allowed));
        Assert.False(OAuth.IsAllowedOrigin(null, allowed));
        Assert.False(OAuth.IsAllowedOrigin("https://a.github.io", ""));
    }

    [Fact]
    public async Task ExchangeSendsTheSecretAndReadsTheToken()
    {
        var gh = new FakeGitHub();
        gh.Routes["POST https://github.com/login/oauth/access_token"] = (HttpStatusCode.OK, """{"access_token":"ghu_1","expires_in":28800,"refresh_token":"ghr_1","refresh_token_expires_in":15897600}""");
        var token = await OAuth.Exchange(new HttpClient(gh), "id", "secret", "code1", null);
        Assert.Equal("ghu_1", token.AccessToken);
        Assert.Equal(28800, token.ExpiresIn);
        Assert.Equal("ghr_1", token.RefreshToken);
        Assert.Equal("client_id=id&client_secret=secret&code=code1", gh.Sent[0].Body);

        await OAuth.Exchange(new HttpClient(gh), "id", "secret", null, "ghr_1");
        Assert.Equal("client_id=id&client_secret=secret&grant_type=refresh_token&refresh_token=ghr_1", gh.Sent[1].Body);
    }

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
        return stream.ToArray();
    }

    private static FakeGitHub Artifacts() => new FakeGitHub()
        .On("GET repos/o/r/actions/artifacts?name=throughline-state&per_page=50", new
        {
            artifacts = new object[]
            {
                new { id = 9, expired = false, size_in_bytes = 900, created_at = "2026-12-20T12:00:00Z", workflow_run = new { head_branch = "feature", head_sha = "f1" } },
                new { id = 8, expired = true, size_in_bytes = 900, created_at = "2026-12-20T11:00:00Z", workflow_run = new { head_branch = "main", head_sha = "e1" } },
                new { id = 7, expired = false, size_in_bytes = 900, created_at = "2026-12-19T10:00:00Z", workflow_run = new { head_branch = "main", head_sha = "d1" } },
            },
        });

    [Fact]
    public async Task CiFilesAreTheLastLiveArtifactOfTheBranch()
    {
        var gh = Artifacts();
        gh.Files["GET repos/o/r/actions/artifacts/7/zip"] = Zip(("throughline.state.json", "{\"tasks\":{}}"), ("throughline.tests.json", "{}"), ("other.txt", "x"));
        var ci = await new GitHubApi(new HttpClient(gh), "tok").CiFiles("o/r", "main");
        Assert.NotNull(ci);
        Assert.Equal("d1", ci.Commit);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), ci.Created);
        Assert.Equal(["throughline.state.json", "throughline.tests.json"], ci.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("{\"tasks\":{}}", ci.Files["throughline.state.json"]);
        Assert.All(gh.Sent, s => Assert.Equal("Bearer tok", s.Auth));
        Assert.Null(await new GitHubApi(new HttpClient(gh), "tok").CiFiles("o/r", "other"));
        Assert.All(gh.Agents, a => Assert.Equal(GitHubApi.UserAgent, a));
    }

    [Fact]
    public async Task CiFilesExplainAMissingActionsPermissionAndABrokenArchive()
    {
        var refused = new FakeGitHub().On("GET repos/o/r/actions/artifacts?name=throughline-state&per_page=50",
            new { message = "Resource not accessible by integration" }, HttpStatusCode.Forbidden);
        var e = await Assert.ThrowsAsync<GitHubException>(() => new GitHubApi(new HttpClient(refused), "tok").CiFiles("o/r", "main"));
        Assert.Contains("Actions", e.Message);
        Assert.Contains("Resource not accessible by integration", e.Message);
        Assert.Equal(403, e.Status);

        var gh = Artifacts();
        gh.Files["GET repos/o/r/actions/artifacts/7/zip"] = Encoding.UTF8.GetBytes("not a zip");
        await Assert.ThrowsAsync<GitHubException>(() => new GitHubApi(new HttpClient(gh), "tok").CiFiles("o/r", "main"));
    }

    [Fact]
    public void StateFunctionLiesBesideTheTokenFunction()
    {
        Assert.Equal("https://x.azurewebsites.net/api/state", CiState.Endpoint("https://x.azurewebsites.net/api/token"));
        Assert.Equal("http://localhost:7071/api/state", CiState.Endpoint("http://localhost:7071/api/token/"));
        Assert.Equal("", CiState.Endpoint(""));
    }

    [Fact]
    public void StateRequestNeedsARepositoryAndABranch()
    {
        Assert.True(CiState.IsValid(new CiRequest("o/r.x", "feature/US-08.2")));
        Assert.False(CiState.IsValid(new CiRequest("o/r/../x", "main")));
        Assert.False(CiState.IsValid(new CiRequest("o", "main")));
        Assert.False(CiState.IsValid(new CiRequest("o/r", "")));
        Assert.False(CiState.IsValid(new CiRequest("o/r", "a..b")));
        Assert.False(CiState.IsValid(null));
    }

    private sealed class Answer(HttpStatusCode status, string? body) : HttpMessageHandler
    {
        public string? Auth, Sent;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Auth = request.Headers.Authorization?.ToString();
            Sent = await request.Content!.ReadAsStringAsync(cancel);
            return new HttpResponseMessage(status) { Content = new StringContent(body ?? "", Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task BrowserAsksTheStateFunctionWithTheToken()
    {
        var ok = new Answer(HttpStatusCode.OK, """{"commit":"d1","created":"2026-12-19T10:00:00Z","files":{"throughline.state.json":"{}"}}""");
        var (files, error) = await CiState.Request(new HttpClient(ok), "https://x/api/state", "tok", "o/r", "main");
        Assert.Null(error);
        Assert.Equal("d1", files!.Commit);
        Assert.Equal("Bearer tok", ok.Auth);
        Assert.Equal("""{"repository":"o/r","branch":"main"}""", ok.Sent);

        Assert.Equal((null, null), await CiState.Request(new HttpClient(new Answer(HttpStatusCode.NotFound, null)), "https://x/api/state", "tok", "o/r", "main"));
        var (_, refused) = await CiState.Request(new HttpClient(new Answer(HttpStatusCode.Forbidden, """{"error":"потрібен дозвіл Actions"}""")), "https://x/api/state", "tok", "o/r", "main");
        Assert.Equal("потрібен дозвіл Actions", refused);
    }
}
