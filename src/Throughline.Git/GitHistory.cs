using System.Diagnostics;
using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Git;

/// <summary>
/// Reads the history of the current branch from git (spec: «Стан»): first-parent steps, oldest first, with the
/// document after every step that changed it and the "Closes:", "Reviewed:" and "Editorial:" lines of the
/// commits the step brought in.
/// </summary>
public sealed class GitHistory(string documentPath)
{
    private readonly string path = Path.GetFullPath(documentPath);

    // git runs at the root of the repository the document is in, whatever the current directory:
    // paths in ls-tree and diff are relative to where git runs.
    private readonly string dir = Run(Directory.Exists(documentPath) ? Path.GetFullPath(documentPath) : Path.GetDirectoryName(Path.GetFullPath(documentPath))!,
        "rev-parse", "--show-toplevel").Trim();

    public IReadOnlyList<HistoryStep> Read(ThroughlineDocument now)
    {
        var doc = Path.GetRelativePath(dir, path).Replace('\\', '/');
        var steps = new List<HistoryStep>();
        var taskIds = (now.Tasks ?? []).Select(t => t.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);

        foreach (var line in Git("rev-list", "--first-parent", "--reverse", "--parents", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var ids = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var (sha, parents) = (ids[0], ids[1..]);
            var message = Git("log", "-1", "--format=%B", sha);
            var messages = parents.Length > 1 ? message + "\n" + Git("log", "--format=%B", $"{parents[0]}..{sha}") : message;
            var merged = parents.Length > 1 ? ProjectState.MergedBranch(message) : null;

            ThroughlineDocument? version = null;
            var changed = parents.Length == 0
                ? Git("ls-tree", "-r", "--name-only", sha, "--", doc).Length > 0
                : Git("diff", "--name-only", parents[0], sha, "--", doc).Length > 0;
            if (changed)
            {
                version = At(sha, doc);
                if (version?.Tasks is { } tasks) taskIds.UnionWith(tasks.Select(t => t.Id).OfType<string>());
            }

            var closes = ProjectState.Trailer(messages, "Closes").ToList();
            if (merged is not null) closes.AddRange(taskIds.Where(t => ProjectState.BranchOf(merged, t)));
            steps.Add(new HistoryStep(sha, version, [.. closes.Distinct()],
                ProjectState.Trailer(messages, "Reviewed"), ProjectState.Trailer(messages, "Editorial"), merged));
        }
        return steps;
    }

    /// <summary>
    /// The state of the work on the document from the git repository it lives in; null when it is not in one
    /// or git is not available.
    /// </summary>
    public static ProjectState? StateOf(string documentPath, ThroughlineDocument now)
    {
        try
        {
            var git = new GitHistory(documentPath);
            return ProjectState.Compute(now, git.Read(now), git.Branches());
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>Local and remote branches, by short name.</summary>
    public IReadOnlyList<string> Branches() =>
        Git("for-each-ref", "--format=%(refname:short)", "refs/heads", "refs/remotes").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The document as it was at the commit; null if it could not be read without errors.</summary>
    private ThroughlineDocument? At(string sha, string doc)
    {
        var files = Git("ls-tree", "-r", "--name-only", sha, "--", doc).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(f => f.EndsWith(".yaml", StringComparison.Ordinal) || f.EndsWith(".json", StringComparison.Ordinal)).ToList();
        if (files.Count == 0) return null;
        var single = files.Count == 1 && files[0] == doc;
        var loaded = single
            ? DocumentYaml.Load(Git("show", $"{sha}:{files[0]}"), files[0])
            : DocumentYaml.LoadFiles([.. files.Select(f => (f[(doc.TrimEnd('/').Length + 1)..], Git("show", $"{sha}:{f}")))]);
        return loaded.Success ? loaded.Document : null;
    }

    private string Git(params string[] args) => Run(dir, args);

    private static string Run(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = workingDirectory };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Не вдалося запустити git.");
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)}: {error.Trim()}");
        return output;
    }
}
