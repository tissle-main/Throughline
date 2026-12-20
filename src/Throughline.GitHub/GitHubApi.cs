using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Throughline.Core;

namespace Throughline.GitHub;

/// <summary>
/// The GitHub REST API on behalf of the signed-in person (a token of the GitHub App): the repositories the app is installed on,
/// a document read from a branch, and the changes to it proposed as a branch and a pull request.
/// </summary>
public sealed class GitHubApi(HttpClient http, string token)
{
    public const string Root = "https://api.github.com/";

    /// <summary>Who asks, for GitHub: required on every request from the server.</summary>
    public const string UserAgent = "Throughline";

    /// <summary>Where a document folder is looked for first: the folder a team keeps it in.</summary>
    public const string DefaultFolder = ".throughline";

    public async Task<GitHubUser> User(CancellationToken cancel = default)
    {
        var u = await Get("user", cancel);
        return new GitHubUser(Str(u, "login")!, Str(u, "name"));
    }

    /// <summary>The repositories the app is installed on that the person can see, by name.</summary>
    public async Task<List<GitHubRepository>> Repositories(CancellationToken cancel = default)
    {
        var repos = new List<GitHubRepository>();
        foreach (var installation in (await Get("user/installations?per_page=100", cancel))["installations"]!.AsArray())
        {
            for (var page = 1; ; page++)
            {
                var list = (await Get($"user/installations/{installation!["id"]}/repositories?per_page=100&page={page}", cancel))["repositories"]!.AsArray();
                repos.AddRange(list.Select(r => new GitHubRepository(Str(r, "full_name")!, Str(r, "default_branch") ?? "main",
                    r!["permissions"]?["push"]?.GetValue<bool>() ?? false)));
                if (list.Count < 100) break;
            }
        }
        return [.. repos.DistinctBy(r => r.FullName).OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Reads the document of a branch: the folder with project.thrln (<paramref name="folder"/>, or .throughline, or the nearest to the root).
    /// Null when the branch holds no document folder.
    /// </summary>
    public async Task<RepositoryDocument?> Load(string repository, string branch, string? folder = null, CancellationToken cancel = default)
    {
        var commit = Str((await Get($"repos/{repository}/git/ref/heads/{Path(branch)}", cancel))["object"], "sha")!;
        var tree = await Get($"repos/{repository}/git/trees/{commit}?recursive=1", cancel);
        if (tree["truncated"]?.GetValue<bool>() == true) throw new GitHubException("Репозиторій завеликий, щоб прочитати його дерево одним запитом.");
        var blobs = tree["tree"]!.AsArray().Where(e => Str(e, "type") == "blob").Select(e => (Path: Str(e, "path")!, Sha: Str(e, "sha")!)).ToList();

        var found = FindFolder(blobs.Select(b => b.Path), folder);
        if (found is null) return null;
        var prefix = found.Length == 0 ? "" : found + "/";
        var mine = blobs.Where(b => b.Path.StartsWith(prefix, StringComparison.Ordinal) && DocumentFolder.IsDocumentFile(b.Path)).ToList();
        var files = await Task.WhenAll(mine.Select(async b => new DocumentFile(b.Path[prefix.Length..], await Blob(repository, b.Sha, cancel))));
        return new RepositoryDocument(repository, branch, commit, found, [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)]);
    }

    /// <summary>The folder of the document among the paths of a tree: the one asked for, .throughline, or the one nearest to the root.</summary>
    public static string? FindFolder(IEnumerable<string> paths, string? folder = null)
    {
        var folders = paths.Where(p => p == DocumentFolder.Project || p.EndsWith("/" + DocumentFolder.Project, StringComparison.Ordinal))
            .Select(p => p.Length == DocumentFolder.Project.Length ? "" : p[..^(DocumentFolder.Project.Length + 1)]).ToList();
        if (folder is not null) return folders.Contains(folder.Trim('/')) ? folder.Trim('/') : null;
        return folders.Contains(DefaultFolder) ? DefaultFolder
            : folders.OrderBy(f => f.Length == 0 ? 0 : f.Count(c => c == '/') + 1).ThenBy(f => f, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>
    /// Proposes the changes: one commit on top of the commit the document was read at, in a new branch, and a pull request into the branch it was read from.
    /// The commit is the person's own (the token acts for them).
    /// </summary>
    public async Task<Proposal> Propose(RepositoryDocument source, IReadOnlyList<FileChange> changes, string branch, string title, string body, CancellationToken cancel = default)
    {
        var repo = source.Repository;
        var commit = await Commit(source, changes, title, cancel);
        await Send(HttpMethod.Post, $"repos/{repo}/git/refs", new JsonObject { ["ref"] = $"refs/heads/{branch}", ["sha"] = commit }, cancel);
        var pr = await Send(HttpMethod.Post, $"repos/{repo}/pulls", new JsonObject
        {
            ["title"] = title,
            ["head"] = branch,
            ["base"] = source.Branch,
            ["body"] = body,
        }, cancel);
        return new Proposal(pr["number"]!.GetValue<int>(), Str(pr, "html_url")!, branch, commit);
    }

    /// <summary>
    /// Adds the changes to a pull request already proposed: one more commit on its branch, on top of <see cref="RepositoryDocument.Commit"/>,
    /// which is that branch's last commit. Fails if someone else pushed to the branch since.
    /// </summary>
    public async Task<Proposal> Push(RepositoryDocument source, Proposal proposal, IReadOnlyList<FileChange> changes, string message, CancellationToken cancel = default)
    {
        var commit = await Commit(source, changes, message, cancel);
        await Send(HttpMethod.Patch, $"repos/{source.Repository}/git/refs/heads/{Path(proposal.Branch)}", new JsonObject { ["sha"] = commit, ["force"] = false }, cancel);
        return proposal with { Commit = commit };
    }

    /// <summary>A commit with the changes on top of the commit the document was read at; its sha.</summary>
    private async Task<string> Commit(RepositoryDocument source, IReadOnlyList<FileChange> changes, string message, CancellationToken cancel)
    {
        if (changes.Count == 0) throw new GitHubException("Змін немає: документ такий самий, як у гілці.");
        var repo = source.Repository;
        var baseTree = Str((await Get($"repos/{repo}/git/commits/{source.Commit}", cancel))["tree"], "sha")!;
        var entries = new JsonArray([.. changes.Select(c => (JsonNode)new JsonObject
        {
            ["path"] = source.PathOf(c.Path),
            ["mode"] = "100644",
            ["type"] = "blob",
            // A null sha deletes the file; content writes it.
            [c.Text is null ? "sha" : "content"] = c.Text,
        })]);
        var tree = await Send(HttpMethod.Post, $"repos/{repo}/git/trees", new JsonObject { ["base_tree"] = baseTree, ["tree"] = entries }, cancel);
        var commit = await Send(HttpMethod.Post, $"repos/{repo}/git/commits", new JsonObject
        {
            ["message"] = message,
            ["tree"] = Str(tree, "sha"),
            ["parents"] = new JsonArray(source.Commit),
        }, cancel);
        return Str(commit, "sha")!;
    }

    /// <summary>The artifact CI uploads with the state of the work and the tests (ci.yml).</summary>
    public const string StateArtifact = "throughline-state";

    /// <summary>A bigger artifact is not the one CI writes: it is not downloaded.</summary>
    public const long MaxArtifactBytes = 5 * 1024 * 1024;

    /// <summary>
    /// The files the last CI run of a branch left for the site (artifact <see cref="StateArtifact"/>); null when no run of that branch
    /// left one or it expired. Needs the app's Actions permission (read). Runs on the server: the archive lies in storage
    /// that does not answer pages of other sites.
    /// </summary>
    public async Task<CiFiles?> CiFiles(string repository, string branch, CancellationToken cancel = default)
    {
        var list = await Get($"repos/{repository}/actions/artifacts?name={StateArtifact}&per_page=50", cancel);
        // Newest first: the first one of this branch is its last run.
        var artifact = list["artifacts"]?.AsArray().FirstOrDefault(a =>
            a?["expired"]?.GetValue<bool>() != true && Str(a?["workflow_run"], "head_branch") == branch);
        if (artifact is null) return null;
        if (artifact["size_in_bytes"]?.GetValue<long>() > MaxArtifactBytes) throw new GitHubException("Артефакт CI завеликий: це не стан робіт.");

        var zipPath = $"repos/{repository}/actions/artifacts/{artifact["id"]}/zip";
        using var request = Request(HttpMethod.Get, zipPath);
        // GitHub answers with a redirect to the archive; HttpClient follows it and does not carry the token there.
        using var response = await http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode)
            throw new GitHubException(Explain(response.StatusCode, zipPath, await response.Content.ReadAsStringAsync(cancel), Accepted(response)), (int)response.StatusCode);
        var zip = await response.Content.ReadAsByteArrayAsync(cancel);
        return new CiFiles(Str(artifact["workflow_run"], "head_sha") ?? "", artifact["created_at"]?.GetValue<DateTimeOffset>() ?? default, Unzip(zip));
    }

    /// <summary>The state and tests files of an artifact archive, by name; anything else in it is left out.</summary>
    public static Dictionary<string, string> Unzip(byte[] zip)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(zip), System.IO.Compression.ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (entry.Name is not (ProjectState.FileName or TestCoverage.FileName) || entry.Length > MaxArtifactBytes) continue;
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                files[entry.Name] = reader.ReadToEnd();
            }
        }
        catch (InvalidDataException) { throw new GitHubException("Артефакт CI пошкоджено: це не архів zip."); }
        return files;
    }

    private async Task<string> Blob(string repository, string sha, CancellationToken cancel)
    {
        var blob = await Get($"repos/{repository}/git/blobs/{sha}", cancel);
        var content = Str(blob, "content") ?? "";
        return Str(blob, "encoding") == "base64" ? Encoding.UTF8.GetString(Convert.FromBase64String(content.Replace("\n", ""))).TrimStart('\uFEFF') : content;
    }

    private Task<JsonNode> Get(string path, CancellationToken cancel) => Send(HttpMethod.Get, path, null, cancel);

    private async Task<JsonNode> Send(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
    {
        using var request = Request(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode) throw new GitHubException(Explain(response.StatusCode, path, text, Accepted(response)), (int)response.StatusCode);
        return JsonNode.Parse(text) ?? new JsonObject();
    }

    private static string? Accepted(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-Accepted-GitHub-Permissions", out var v) ? string.Join(",", v) : null;

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, Root + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        // GitHub refuses a request without User-Agent (403, not JSON). The browser sends its own and keeps it; the server has none.
        if (!OperatingSystem.IsBrowser()) request.Headers.UserAgent.ParseAdd(UserAgent);
        return request;
    }

    /// <summary>A refusal in words the person can act on.</summary>
    /// <param name="accepted">The permissions GitHub says the request needs (X-Accepted-GitHub-Permissions), if it says.</param>
    private static string Explain(HttpStatusCode status, string path, string text, string? accepted = null)
    {
        string? message = null;
        try { message = JsonNode.Parse(text)?["message"]?.GetValue<string>(); }
        catch (JsonException) { message = text.Trim() is { Length: > 0 } plain ? plain[..Math.Min(200, plain.Length)] : null; }
        // GitHub's own words, so a refusal can be told apart from another: "Resource not accessible by integration; потрібно: actions=read".
        var said = string.Join("; ", new[] { message, accepted is null ? null : $"потрібно: {accepted}" }.Where(x => !string.IsNullOrEmpty(x)));
        var github = said.Length == 0 ? "" : $" GitHub: «{said}».";
        return status switch
        {
            HttpStatusCode.Unauthorized => "Вхід у GitHub застарів: увійдіть ще раз.",
            HttpStatusCode.Forbidden when path.Contains("/actions/") && path.EndsWith("/zip", StringComparison.Ordinal) =>
                $"GitHub знайшов запуск CI, але не дав завантажити його артефакт.{github}",
            HttpStatusCode.Forbidden when path.Contains("/actions/") =>
                $"GitHub не дав прочитати запуски CI: застосунку потрібен дозвіл Actions (читання), прийнятий у встановленні, а після зміни дозволів — новий вхід.{github}",
            HttpStatusCode.Forbidden when path.Contains("/git/") || path.Contains("/pulls") => "GitHub не дозволив запис: потрібне право писати в репозиторій, а застосунку — дозволи Contents і Pull requests.",
            HttpStatusCode.NotFound when path.Contains("/git/ref/heads/") => "Такої гілки немає.",
            HttpStatusCode.NotFound => "Не знайдено: репозиторію немає або застосунок на ньому не встановлено.",
            HttpStatusCode.UnprocessableEntity when path.EndsWith("/git/refs", StringComparison.Ordinal) => "Гілка з такою назвою вже є.",
            HttpStatusCode.UnprocessableEntity when path.Contains("/git/refs/heads/") => "У гілку PR тим часом записали інші зміни: відкрийте документ з GitHub заново.",
            _ => $"GitHub відповів {(int)status}{(message is null ? "" : $": {message}")}.",
        };
    }

    private static string? Str(JsonNode? node, string key) => node?[key]?.GetValue<string>();

    /// <summary>A branch name in a URL path: its parts escaped, the slashes kept.</summary>
    private static string Path(string branch) => string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));
}
