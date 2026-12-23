using System.Diagnostics;
using System.Text;
using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Git;

/// <summary>
/// Reads the history of the current branch from git (spec: «Стан»): first-parent steps, oldest first, with the
/// document after every step that changed it and the "Closes:", "Reviewed:" and "Editorial:" lines of the
/// commits the step brought in.
/// </summary>
/// <remarks>
/// The whole history is one <c>git log</c>, and the files of the document come through one <c>git cat-file --batch</c>,
/// whatever the number of commits. What was read is kept for the life of the process: a later read of the same
/// document reads only the commits added since, so the MCP server does not walk the history on every call.
/// </remarks>
public sealed class GitHistory(string documentPath)
{
    private readonly string path = Path.GetFullPath(documentPath);

    // git runs at the root of the repository the document is in, whatever the current directory:
    // paths in the log are relative to the root.
    private readonly string dir = Run(Directory.Exists(documentPath) ? Path.GetFullPath(documentPath) : Path.GetDirectoryName(Path.GetFullPath(documentPath))!,
        "rev-parse", "--show-toplevel").Trim();

    private static readonly Dictionary<(string Dir, string Doc), Snapshot> Cache = [];
    private static readonly Lock CacheLock = new();

    public IReadOnlyList<HistoryStep> Read(ThroughlineDocument now)
    {
        var doc = Path.GetRelativePath(dir, path).Replace('\\', '/');
        var head = Git("rev-parse", "HEAD").Trim();
        Snapshot snapshot;
        lock (CacheLock)
        {
            Cache.TryGetValue((dir, doc), out var cached);
            snapshot = cached?.Head == head ? cached : Load(doc, head, cached);
            Cache[(dir, doc)] = snapshot;
        }

        var steps = new List<HistoryStep>(snapshot.Steps.Count);
        var taskIds = (now.Tasks ?? []).Select(t => t.Id).Concat((now.Stories ?? []).Select(x => x.Id)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var s in snapshot.Steps)
        {
            if (s.Document?.Tasks is { } tasks) taskIds.UnionWith(tasks.Select(t => t.Id).OfType<string>());
            if (s.Document?.Stories is { } stories) taskIds.UnionWith(stories.Select(t => t.Id).OfType<string>());
            var closes = ProjectState.Trailer(s.Messages, "Closes").ToList();
            if (s.Merged is not null) closes.AddRange(taskIds.Where(t => ProjectState.BranchOf(s.Merged, t)));
            steps.Add(new HistoryStep(s.Commit, s.Document, [.. closes.Distinct()],
                ProjectState.Trailer(s.Messages, "Reviewed"), ProjectState.Trailer(s.Messages, "Editorial"), s.Merged));
        }
        return steps;
    }

    /// <summary>Drops what was read, so that the next read walks the whole history again.</summary>
    internal static void Forget()
    {
        lock (CacheLock) Cache.Clear();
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
            var branches = git.Branches();
            return ProjectState.Compute(now, git.Read(now), branches, git.StoryBranchCloses(now, branches));
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>The messages of the commits of a range, such as "origin/main..HEAD" for the commits of a pull request.</summary>
    public IReadOnlyList<string> Messages(string range) =>
        Git("log", $"--format=%B{Record}", range, "--").Split(Record, StringSplitOptions.RemoveEmptyEntries)
            .Select(m => m.Trim('\n')).Where(m => m.Length > 0).ToList();

    /// <summary>
    /// Tasks finished on the branches of stories not merged yet: "Closes:" lines of their commits and the task
    /// branches merged into them.
    /// </summary>
    public IReadOnlyList<string> StoryBranchCloses(ThroughlineDocument now, IReadOnlyList<string> branches)
    {
        var stories = (now.Stories ?? []).Select(x => x.Id).OfType<string>().ToList();
        var tasks = (now.Tasks ?? []).Select(t => t.Id).OfType<string>().ToList();
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in branches.Where(b => stories.Any(st => ProjectState.BranchOf(b, st))))
            foreach (var m in Messages($"HEAD..{b}"))
            {
                found.UnionWith(ProjectState.Trailer(m, "Closes"));
                if (ProjectState.MergedBranch(m) is { } merged) found.UnionWith(tasks.Where(t => ProjectState.BranchOf(merged, t)));
            }
        return [.. found];
    }

    /// <summary>Local and remote branches, by short name.</summary>
    public IReadOnlyList<string> Branches() =>
        Git("for-each-ref", "--format=%(refname:short)", "refs/heads", "refs/remotes").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A first-parent step before the task ids of the current document are applied to it.</summary>
    private sealed record Step(string Commit, ThroughlineDocument? Document, string Messages, string? Merged);

    /// <summary>
    /// The steps up to <paramref name="Head"/> and the document files as they are there, as JSON (null for a file
    /// with a syntax error): a file is converted from YAML once, when it changes, not for every version.
    /// </summary>
    private sealed record Snapshot(string Head, List<Step> Steps, Dictionary<string, string?> Files);

    private sealed record Commit(string Sha, string[] Parents, string Message, List<(char Status, string Path)> Changes);

    /// <summary>
    /// Reads the history up to <paramref name="head"/>. With an earlier snapshot whose head is on the first-parent
    /// line of <paramref name="head"/>, only the commits after it are read; otherwise the whole history.
    /// </summary>
    private Snapshot Load(string doc, string head, Snapshot? earlier)
    {
        if (earlier is not null && Extend(doc, head, earlier) is { } extended) return extended;
        return Build(doc, Log(head), head, new Snapshot("", [], new(StringComparer.Ordinal)), null)
            ?? new Snapshot(head, [], new(StringComparer.Ordinal));
    }

    private Snapshot? Extend(string doc, string head, Snapshot earlier) =>
        Build(doc, Log($"{earlier.Head}..{head}"), head, earlier, earlier.Head);

    /// <summary>
    /// Adds the first-parent line from <paramref name="head"/> back to <paramref name="from"/> (to the root when it
    /// is null, or to a shallow clone's edge) to <paramref name="start"/>. Null when the line is empty or does not
    /// reach <paramref name="from"/>.
    /// </summary>
    private Snapshot? Build(string doc, Dictionary<string, Commit> commits, string head, Snapshot start, string? from)
    {
        var line = new List<Commit>();
        for (var c = commits.GetValueOrDefault(head); c is not null; c = c.Parents.Length > 0 ? commits.GetValueOrDefault(c.Parents[0]) : null)
            line.Add(c);
        if (line.Count == 0) return null;
        if (from is not null && line[^1].Parents.FirstOrDefault() != from) return null;
        line.Reverse();

        // A commit is consumed when a step has brought it in; the commits a merge brings are those reachable from
        // its other parents that no earlier step brought. Commits outside the log (before an earlier snapshot, or
        // past a shallow clone's edge) were brought before.
        var consumed = new HashSet<string>(line.Select(c => c.Sha), StringComparer.Ordinal);
        var files = new Dictionary<string, string?>(start.Files, StringComparer.Ordinal);
        var steps = new List<Step>(start.Steps);
        using var blobs = new BlobReader(dir);
        foreach (var c in line)
        {
            var messages = c.Message;
            if (c.Parents.Length > 1)
            {
                var brought = new StringBuilder();
                var stack = new Stack<string>(c.Parents.Skip(1));
                while (stack.TryPop(out var sha))
                {
                    if (!commits.TryGetValue(sha, out var b) || !consumed.Add(sha)) continue;
                    brought.Append('\n').Append(b.Message);
                    foreach (var p in b.Parents) stack.Push(p);
                }
                messages += brought.ToString();
            }

            var changed = false;
            foreach (var (status, file) in c.Changes)
            {
                if (!Within(file, doc) || !DocumentFolder.IsDocumentFile(file)) continue;
                changed = true;
                if (status == 'D') files.Remove(file);
                else files[file] = Json(blobs.Read($"{c.Sha}:{file}"));
            }
            var merged = c.Parents.Length > 1 ? ProjectState.MergedBranch(c.Message) : null;
            steps.Add(new Step(c.Sha, changed ? Document(files, doc) : null, messages, merged));
        }
        return new Snapshot(head, steps, files);
    }

    private static bool Within(string file, string doc) =>
        doc == "." || file == doc || file.StartsWith(doc.TrimEnd('/') + "/", StringComparison.Ordinal);

    private static string? Json(string text) =>
        text.TrimStart().StartsWith('{') ? text : DocumentYaml.ToJson(text, new Diagnostics());

    /// <summary>The document made of the files; null if there are none or it could not be read without errors.</summary>
    private static ThroughlineDocument? Document(Dictionary<string, string?> files, string doc)
    {
        if (files.Count == 0 || files.Values.Any(f => f is null)) return null;
        var loaded = files.Count == 1 && files.ContainsKey(doc)
            ? DocumentYaml.Load(files[doc]!, doc)
            : DocumentYaml.LoadFiles([.. files.OrderBy(f => f.Key, StringComparer.Ordinal)
                .Select(f => (doc == "." ? f.Key : f.Key[(doc.TrimEnd('/').Length + 1)..], f.Value!))]);
        return loaded.Success ? loaded.Document : null;
    }

    private const char Record = '\x1e', Field = '\x1f';

    /// <summary>
    /// Every commit of the range with its parents, message and the files it changed against its first parent
    /// (for the first commit, against nothing).
    /// </summary>
    private Dictionary<string, Commit> Log(string range)
    {
        var output = Git("-c", "core.quotepath=off", "log", $"--format={Record}%H %P{Field}%B{Field}",
            "--name-status", "--no-renames", "--diff-merges=first-parent", "--root", range, "--");
        var commits = new Dictionary<string, Commit>(StringComparer.Ordinal);
        foreach (var entry in output.Split(Record, StringSplitOptions.RemoveEmptyEntries))
        {
            var f1 = entry.IndexOf(Field);
            var f2 = entry.IndexOf(Field, f1 + 1);
            if (f1 < 0 || f2 < 0) continue;
            var ids = entry[..f1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var changes = new List<(char, string)>();
            foreach (var l in entry[(f2 + 1)..].Split('\n', StringSplitOptions.RemoveEmptyEntries))
                if (l.IndexOf('\t') is var tab and > 0) changes.Add((l[0], l[(tab + 1)..]));
            commits[ids[0]] = new Commit(ids[0], ids[1..], entry[(f1 + 1)..f2], changes);
        }
        return commits;
    }

    private string Git(params string[] args) => Run(dir, args);

    private static string Run(string workingDirectory, params string[] args)
    {
        var psi = Start(workingDirectory, args);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Не вдалося запустити git.");
        var error = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)}: {error.Result.Trim()}");
        return output;
    }

    private static ProcessStartInfo Start(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            WorkingDirectory = workingDirectory, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>One <c>git cat-file --batch</c> for all the files read; started on the first read.</summary>
    private sealed class BlobReader(string dir) : IDisposable
    {
        private Process? process;

        public string Read(string spec)
        {
            if (process is null)
            {
                var psi = Start(dir, "cat-file", "--batch");
                psi.RedirectStandardInput = true;
                psi.StandardInputEncoding = new UTF8Encoding(false);
                process = Process.Start(psi) ?? throw new InvalidOperationException("Не вдалося запустити git.");
                process.ErrorDataReceived += (_, _) => { };
                process.BeginErrorReadLine();
            }
            process.StandardInput.Write(spec + "\n");
            process.StandardInput.Flush();

            var output = process.StandardOutput.BaseStream;
            var header = ReadLine(output).Split(' ');
            if (header.Length < 3 || !long.TryParse(header[2], out var size))
                throw new InvalidOperationException($"git cat-file {spec}: {string.Join(' ', header)}");
            var bytes = new byte[size];
            output.ReadExactly(bytes);
            output.ReadByte(); // the newline after the content
            return Encoding.UTF8.GetString(bytes);
        }

        private static string ReadLine(Stream s)
        {
            var bytes = new List<byte>();
            for (var b = s.ReadByte(); b is not (-1 or '\n'); b = s.ReadByte()) bytes.Add((byte)b);
            return Encoding.UTF8.GetString([.. bytes]);
        }

        public void Dispose()
        {
            if (process is null) return;
            process.StandardInput.Close();
            process.WaitForExit();
            process.Dispose();
        }
    }
}
