using System.Diagnostics;
using Throughline.Git;
using Throughline.Yaml;

namespace Throughline.Core.Tests;

/// <summary>History of a document read from a real git repository (spec: «Стан»), and the cache of what was read.</summary>
public sealed class GitHistoryTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("throughline-git-").FullName;

    public GitHistoryTests()
    {
        Git("init", "-q", "-b", "main");
        GitHistory.Forget();
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(root, recursive: true);
    }

    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private void WriteFolder(string folder, ThroughlineDocument doc)
    {
        var path = Path.Combine(root, folder);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        foreach (var (name, text) in DocumentYamlWriter.WriteFolder(doc))
        {
            var file = Path.Combine(path, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
    }

    private void Commit(string message)
    {
        Git("add", "-A");
        Git("commit", "-q", "--allow-empty", "-m", message);
    }

    private void Branch(string name, string message)
    {
        Git("checkout", "-q", "-b", name);
        File.WriteAllText(Path.Combine(root, name + ".txt"), name);
        Commit(message);
        Git("checkout", "-q", "main");
    }

    private void Merge(string branch, string message) => Git("merge", "-q", "--no-ff", branch, "-m", message);

    private string Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root };
        foreach (var a in (string[])["-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", .. args]) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, error);
        return output;
    }

    private IReadOnlyList<HistoryStep> Read(string doc) => new GitHistory(Path.Combine(root, doc)).Read(Doc());

    /// <summary>A step as text, to compare two reads of the same history.</summary>
    private static string Show(HistoryStep s) =>
        $"{s.Commit} doc:{s.Document?.Tasks?.Count.ToString() ?? "-"} closes:{string.Join(",", s.Closes)} reviewed:{string.Join(",", s.Reviewed)} editorial:{string.Join(",", s.Editorial)} merged:{s.Merged}";

    [Fact]
    public void FirstParentStepsWithTheDocumentWhereItChanged()
    {
        WriteFolder("plan", Doc());
        Commit("План");
        File.WriteAllText(Path.Combine(root, "readme.md"), "Інше");
        Commit("Не документ\n\nEditorial: US-08/AC-2\nReviewed: T-01.1");
        Branch("T-01.1-setup", "Налаштування");
        Merge("T-01.1-setup", "Merge pull request #1 from someone/T-01.1-setup");

        var steps = Read("plan");

        Assert.Equal(3, steps.Count);
        Assert.Equal(41, steps[0].Document!.Tasks!.Count);
        Assert.Null(steps[1].Document);
        Assert.Equal(["US-08/AC-2"], steps[1].Editorial);
        Assert.Equal(["T-01.1"], steps[1].Reviewed);
        Assert.Equal("T-01.1-setup", steps[2].Merged);
        Assert.Equal(["T-01.1"], steps[2].Closes);
    }

    [Fact]
    public void MergeBringsTheLinesOfEveryCommitOfTheBranchOnce()
    {
        WriteFolder("plan", Doc());
        Commit("План");
        Git("checkout", "-q", "-b", "feature");
        Git("checkout", "-q", "-b", "inner");
        Commit("Вкладена\n\nCloses: US-08.1");
        Git("checkout", "-q", "feature");
        Merge("inner", "Merge branch 'inner' into feature");
        Git("checkout", "-q", "main");
        Commit("Основна йде далі");
        Merge("feature", "Merge branch 'feature'\n\nCloses: US-08.2");
        Commit("Далі\n\nCloses: T-02.1");

        var steps = Read("plan");

        Assert.Equal(4, steps.Count);
        Assert.Equal(["US-08.2", "US-08.1"], steps[2].Closes);
        Assert.Equal(["T-02.1"], steps[3].Closes);
    }

    [Fact]
    public void DeletedFileChangesTheDocument()
    {
        WriteFolder("plan", Doc());
        Commit("План");
        File.Delete(Path.Combine(root, "plan", "tasks", "US-08.2" + DocumentFolder.Extension));
        Commit("Без задачі");

        var steps = Read("plan");

        Assert.Equal(40, steps[1].Document!.Tasks!.Count);
    }

    [Fact]
    public void SingleFileWithNonAsciiName()
    {
        File.WriteAllText(Path.Combine(root, "план" + DocumentFolder.Extension), DocumentYamlWriter.Write(Doc()));
        Commit("План одним файлом");
        Commit("Порожній\n\nCloses: T-01.1");

        var steps = Read("план" + DocumentFolder.Extension);

        Assert.Equal(41, steps[0].Document!.Tasks!.Count);
        Assert.Equal(["T-01.1"], steps[1].Closes);
    }

    [Fact]
    public void LaterReadAddsOnlyNewCommitsAndMatchesAFullRead()
    {
        WriteFolder("plan", Doc());
        Commit("План");
        Branch("T-01.1", "Задача");
        Merge("T-01.1", "Merge branch 'T-01.1'");
        Assert.Equal(2, Read("plan").Count);

        var doc = Doc();
        doc.Tasks!.RemoveAll(t => t.Id == "US-08.2");
        WriteFolder("plan", doc);
        Commit("Менше задач");
        Branch("feature", "Робота\n\nCloses: T-01.2");
        Merge("feature", "Merge branch 'feature'");

        var cached = Read("plan").Select(Show).ToList();
        GitHistory.Forget();
        var full = Read("plan").Select(Show).ToList();

        Assert.Equal(4, cached.Count);
        Assert.Equal(full, cached);
        Assert.Contains("doc:40", cached[2]);
    }

    [Fact]
    public void RewrittenHistoryIsReadAgain()
    {
        WriteFolder("plan", Doc());
        Commit("План");
        Commit("Перша\n\nCloses: T-01.1");
        Assert.Equal(["T-01.1"], Read("plan")[1].Closes);

        Git("reset", "-q", "--hard", "HEAD~1");
        Commit("Інша\n\nCloses: T-01.2");

        var steps = Read("plan");

        Assert.Equal(2, steps.Count);
        Assert.Equal(["T-01.2"], steps[1].Closes);
    }
}
