using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Throughline.Core;

/// <summary>
/// One step of the history of the main branch, oldest first (spec: «Стан»): what the step did to the document
/// and what its commit messages say. Read from git by the command-line tool; computing the state from steps
/// needs no git.
/// </summary>
/// <param name="Commit">Commit id, for the report.</param>
/// <param name="Document">The document after this step, if the step changed it; null if it did not.</param>
/// <param name="Closes">Tasks and stories the step finished: "Closes: T-12" lines and the branch of a merged PR.</param>
/// <param name="Reviewed">"Reviewed: T-12": the owner confirmed finished work still matches what changed.</param>
/// <param name="Editorial">"Editorial: US-08/AC-2": the wording changed, the meaning did not.</param>
/// <param name="Merged">The branch merged by this step, if any.</param>
public sealed record HistoryStep(
    string Commit,
    ThroughlineDocument? Document,
    IReadOnlyList<string> Closes,
    IReadOnlyList<string> Reviewed,
    IReadOnlyList<string> Editorial,
    string? Merged = null);

/// <summary>Why finished work may no longer match what it was done for.</summary>
/// <param name="Task">The finished task.</param>
/// <param name="Key">What changed: "ac:US-08/AC-2", "req:REQ-016" or "dec:DEC-02".</param>
/// <param name="Commit">The commit that changed it.</param>
public sealed record SuspectLink(string Task, string Key, string Commit);

public static class TaskState
{
    public const string NotStarted = "not-started", InProgress = "in-progress", Done = "done";
}

public sealed record WorkStatus(string State, string? Commit);

public sealed record CriterionStatus(bool Done, IReadOnlyList<string> Waiting);

/// <summary>The states of a story, in order (spec: «Стан»).</summary>
public static class StoryState
{
    public const string Waiting = "waiting", Ready = "ready", InProgress = "in-progress", Check = "check", Accepted = "accepted";
}

/// <param name="State">One of <see cref="StoryState"/>.</param>
/// <param name="CriteriaDone">Criteria closed: every task that covers them is done.</param>
public sealed record StoryStatus(string State, int CriteriaDone, int Criteria)
{
    [JsonIgnore]
    public bool Accepted => State == StoryState.Accepted;
}

/// <summary>
/// The state of the work, computed from history and never written into the document: which tasks are done or
/// in progress, which criteria and stories are done, which links are suspect, and where git drifts from the plan.
/// </summary>
public sealed partial class ProjectState
{
    public const string FileName = "throughline.state.json";

    public string? Commit { get; init; }
    public required SortedDictionary<string, WorkStatus> Tasks { get; init; }
    public required SortedDictionary<string, CriterionStatus> Criteria { get; init; }
    public required SortedDictionary<string, StoryStatus> Stories { get; init; }
    public required IReadOnlyList<SuspectLink> Suspect { get; init; }
    /// <summary>Tasks not started yet that can start now: their story can start and waits for no open decision.</summary>
    public required IReadOnlyList<string> Ready { get; init; }

    /// <summary>Where git does not follow the plan: merges that finish no task, "Closes:" for a task that does not exist.</summary>
    public required IReadOnlyList<string> Drift { get; init; }

    [JsonIgnore]
    public IEnumerable<string> DoneTasks => Tasks.Where(t => t.Value.State == TaskState.Done).Select(t => t.Key);

    /// <param name="now">The document as it is now.</param>
    /// <param name="history">Steps of the main branch, oldest first.</param>
    /// <param name="branches">Branches that exist now; a branch named after a task that is not done means work in progress.</param>
    /// <param name="storyBranches">
    /// What the branches of stories not merged yet finished: "Closes:" lines and merged task branches of their
    /// commits. A task merged into the branch of its story is done before the story reaches the main branch.
    /// </param>
    public static ProjectState Compute(ThroughlineDocument now, IReadOnlyList<HistoryStep> history, IEnumerable<string> branches,
        IEnumerable<string>? storyBranches = null)
    {
        var chain = new Chain(now);
        var done = new Dictionary<string, string>();            // task → commit that finished it
        var accepted = new Dictionary<string, string>();        // story → commit that merged it
        var suspect = new List<SuspectLink>();
        var drift = new List<string>();
        ThroughlineDocument? current = null;

        foreach (var step in history)
        {
            // The document changes first: a PR that changes a criterion and finishes its task did the task against the new text.
            if (step.Document is { } next)
            {
                if (current is not null) Changed(current, next, step, done, suspect);
                current = next;
            }

            var known = new Chain(current ?? now);
            foreach (var id in step.Closes.Distinct())
            {
                if (known.Stories.ContainsKey(id) || chain.Stories.ContainsKey(id))
                {
                    accepted[id] = step.Commit;
                    continue;
                }
                if (!known.Tasks.ContainsKey(id) && !chain.Tasks.ContainsKey(id))
                {
                    drift.Add($"{Short(step.Commit)}: «Closes: {id}» — такої задачі чи історії немає.");
                    continue;
                }
                done[id] = step.Commit;
                // Finished again — its own doubts are settled, and so are doubts about other work on the same criteria.
                suspect.RemoveAll(s => s.Task == id);
                if (chain.Tasks.TryGetValue(id, out var task))
                    foreach (var c in task.Covers ?? [])
                        suspect.RemoveAll(s => s.Key == $"ac:{c}" && TaskCovers(chain, s.Task, c));
            }
            foreach (var id in step.Reviewed) suspect.RemoveAll(s => s.Task == id);
            if (step.Merged is not null && step.Closes.Count == 0)
                drift.Add($"{Short(step.Commit)}: злито гілку {step.Merged}, але вона не закриває жодної задачі чи історії (немає «Closes:»).");
        }
        // Tasks merged into the branch of a story that is still open.
        foreach (var id in storyBranches ?? [])
            if (chain.Tasks.ContainsKey(id)) done.TryAdd(id, "");
        // An accepted story brought its tasks with it, even when no line names them.
        foreach (var t in chain.Tasks.Values)
            if (t.Story is { } sid && accepted.TryGetValue(sid, out var by)) done.TryAdd(t.Id!, by);

        var tasks = new SortedDictionary<string, WorkStatus>(StringComparer.Ordinal);
        var branchList = branches.ToList();
        foreach (var id in chain.Tasks.Keys)
        {
            if (done.TryGetValue(id, out var commit)) tasks[id] = new(TaskState.Done, commit.Length > 0 ? commit : null);
            else if (branchList.Any(b => BranchOf(b, id))) tasks[id] = new(TaskState.InProgress, null);
            else tasks[id] = new(TaskState.NotStarted, null);
        }

        var criteria = new SortedDictionary<string, CriterionStatus>(StringComparer.Ordinal);
        foreach (var (key, (_, criterion)) in chain.Criteria)
        {
            var by = chain.TasksCovering(key).Select(t => t.Id!).ToList();
            var waiting = by.Where(t => !done.ContainsKey(t)).ToList();
            var doubts = suspect.Any(s => by.Contains(s.Task) &&
                (s.Key == $"ac:{key}" || (criterion.Checks ?? []).Any(r => s.Key == $"req:{r}") || s.Key.StartsWith("dec:", StringComparison.Ordinal)));
            criteria[key] = new(by.Count > 0 && waiting.Count == 0 && !doubts, waiting);
        }

        var stories = new SortedDictionary<string, StoryStatus>(StringComparer.Ordinal);
        var acceptedSet = accepted.Keys.ToHashSet();
        foreach (var s in now.Stories ?? [])
        {
            if (s.Id is null) continue;
            var keys = (s.Acceptance ?? []).Select(a => Chain.Key(s.Id, a.Id)).ToList();
            var n = keys.Count(k => criteria.TryGetValue(k, out var c) && c.Done);
            var own = chain.TasksOf(s).Select(t => tasks[t.Id!].State).ToList();
            var state =
                acceptedSet.Contains(s.Id) ? StoryState.Accepted
                : keys.Count > 0 && n == keys.Count && chain.OpenDecisions(s.Decisions).Count == 0 ? StoryState.Check
                : own.Any(x => x != TaskState.NotStarted) ? StoryState.InProgress
                : chain.Schedule?.CanStart(s.Id, acceptedSet) != false ? StoryState.Ready
                : StoryState.Waiting;
            stories[s.Id] = new(state, n, keys.Count);
        }

        return new ProjectState
        {
            Commit = history.Count > 0 ? history[^1].Commit : null,
            Tasks = tasks,
            Criteria = criteria,
            Stories = stories,
            Suspect = suspect,
            Ready = [.. (chain.Schedule?.Ready(done.Keys.ToHashSet(), acceptedSet) ?? []).Select(t => t.Id!).Where(t => tasks[t].State == TaskState.NotStarted)],
            Drift = drift,
        };
    }

    /// <summary>What changed in the document marks finished work that depends on it as suspect.</summary>
    private static void Changed(ThroughlineDocument before, ThroughlineDocument after, HistoryStep step,
        Dictionary<string, string> done, List<SuspectLink> suspect)
    {
        var old = new Chain(before);
        var now = new Chain(after);
        void Mark(string task, string key)
        {
            if (done.ContainsKey(task) && !suspect.Any(s => s.Task == task && s.Key == key))
                suspect.Add(new(task, key, step.Commit));
        }

        foreach (var c in Impact.Compare(before, after).Intent.Where(c => c.Kind == ChangeKind.Changed))
        {
            var (type, id) = c.Key.IndexOf(':') is var i and > 0 ? (c.Key[..i], c.Key[(i + 1)..]) : (c.Key, "");
            if (step.Editorial.Contains(id)) continue;
            switch (type)
            {
                case "ac":
                    if (old.Criteria.TryGetValue(id, out var was) && now.Criteria.TryGetValue(id, out var isNow) && was.Criterion.Text == isNow.Criterion.Text)
                        continue;   // only the requirements it checks changed: that is not a change of what must be true
                    foreach (var t in old.TasksCovering(id)) Mark(t.Id!, c.Key);
                    break;
                case "req":
                    if (old.Requirements.TryGetValue(id, out var r0) && now.Requirements.TryGetValue(id, out var r1) && r0.Text == r1.Text && r0.Target == r1.Target)
                        continue;   // title, priority, sources: not what the work has to satisfy
                    foreach (var key in old.CriteriaChecking(id))
                        foreach (var t in old.TasksCovering(key)) Mark(t.Id!, c.Key);
                    break;
                case "dec":
                    if (old.Decisions.TryGetValue(id, out var d0) && now.Decisions.TryGetValue(id, out var d1) && !d0.IsOpen && d0.Choice != d1.Choice)
                        Waiting(old, id, c.Key, Mark);
                    break;
            }
        }
        // A replacement arrives as a new decision; the replaced one itself may not change at all.
        foreach (var (oldId, _) in now.SupersededBy)
            if (!old.SupersededBy.ContainsKey(oldId)) Waiting(old, oldId, $"dec:{oldId}", Mark);
    }

    /// <summary>Tasks of the stories that wait for the decision.</summary>
    private static void Waiting(Chain chain, string decision, string key, Action<string, string> mark)
    {
        foreach (var w in chain.WaitingFor(decision))
            if (chain.Stories.TryGetValue(w, out var story))
                foreach (var t in chain.TasksOf(story)) mark(t.Id!, key);
    }

    private static bool TaskCovers(Chain chain, string task, string criterion) =>
        chain.Tasks.TryGetValue(task, out var t) && t.Covers?.Contains(criterion) == true;

    /// <summary>A branch is the task's if it is named by its id, alone or followed by "-": "T-12-overlap-check".</summary>
    public static bool BranchOf(string branch, string task)
    {
        var name = branch[(branch.LastIndexOf('/') + 1)..];
        return name == task || name.StartsWith(task + "-", StringComparison.Ordinal);
    }

    private static string Short(string commit) => commit.Length > 7 ? commit[..7] : commit;

    /// <summary>"Closes: T-12, T-13" and the like in a commit message.</summary>
    public static IReadOnlyList<string> Trailer(string message, string name) =>
        [.. message.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))
            .SelectMany(l => l[(name.Length + 1)..].Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct()];

    /// <summary>The branch a merge commit merged: "Merge pull request #8 from owner/T-12-check" → "T-12-check".</summary>
    public static string? MergedBranch(string message)
    {
        var m = MergePattern().Match(message);
        if (!m.Success) return null;
        var from = m.Groups[1].Value;
        return from.IndexOf('/') is var i and >= 0 ? from[(i + 1)..] : from;
    }

    [GeneratedRegex(@"^Merge (?:pull request #\d+ from|branch '?)\s*([^\s']+)", RegexOptions.Multiline)]
    private static partial Regex MergePattern();

    /// <summary>The state for the summary of a CI step.</summary>
    public string ToMarkdown(Chain chain)
    {
        var sb = new StringBuilder();
        var count = Tasks.Values.GroupBy(t => t.State).ToDictionary(g => g.Key, g => g.Count());
        sb.AppendLine("## Стан робіт");
        sb.AppendLine();
        sb.AppendLine($"Задачі: зроблено {count.GetValueOrDefault(TaskState.Done)}, у роботі {count.GetValueOrDefault(TaskState.InProgress)}, " +
                      $"не почато {count.GetValueOrDefault(TaskState.NotStarted)} з {Tasks.Count}. " +
                      $"Критерії виконано: {Criteria.Values.Count(c => c.Done)} з {Criteria.Count}. " +
                      $"Історії прийнято: {Stories.Values.Count(s => s.Accepted)} з {Stories.Count}, на перевірці {Stories.Values.Count(s => s.State == StoryState.Check)}.");
        var inProgress = Tasks.Where(t => t.Value.State == TaskState.InProgress).Select(t => t.Key).ToList();
        if (inProgress.Count > 0) sb.AppendLine($"\nУ роботі: {string.Join(", ", inProgress)}.");
        if (Ready.Count > 0) sb.AppendLine($"\nМожна починати: {string.Join(", ", Ready.Take(15))}{(Ready.Count > 15 ? "…" : "")}.");
        if (Suspect.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Підозрілі зв'язки** — зроблене могло розійтися з тим, що змінилось; потрібна нова задача або `Reviewed: <задача>` від власника:");
            sb.AppendLine();
            foreach (var s in Suspect)
                sb.AppendLine($"- {s.Task}{(chain.Tasks.TryGetValue(s.Task, out var t) ? $" ({t.Title})" : "")}: змінено {s.Key} у {Short(s.Commit)}");
        }
        if (Drift.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Розходження git із планом**");
            sb.AppendLine();
            foreach (var d in Drift.TakeLast(10)) sb.AppendLine($"- {d}");
            if (Drift.Count > 10) sb.AppendLine($"- … і ще {Drift.Count - 10}.");
        }
        return sb.ToString();
    }
}
