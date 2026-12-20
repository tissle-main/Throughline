namespace Throughline.Core;

/// <summary>
/// The unfinished tasks as whoever does the work sees them: what is being done, what can start now, what only an
/// open decision holds back, and what opens once the work in progress is merged. Each list follows the plan's steps.
/// </summary>
public sealed class TaskBoard
{
    /// <summary>Tasks whose branch exists and that are not merged yet.</summary>
    public required IReadOnlyList<string> InProgress { get; init; }

    /// <summary>Tasks that can start now: everything before them is done, no open decision.</summary>
    public required IReadOnlyList<string> Ready { get; init; }

    /// <summary>Tasks whose prerequisites are done but that name an open decision.</summary>
    public required IReadOnlyList<string> Held { get; init; }

    /// <summary>Tasks that wait only for work in progress: they open when it is merged.</summary>
    public required IReadOnlyList<string> Next { get; init; }

    public static TaskBoard Compute(Chain chain, ProjectState? state = null)
    {
        var schedule = chain.Schedule;
        string StateOf(string id) => state?.Tasks.GetValueOrDefault(id)?.State ?? TaskState.NotStarted;
        var ordered = (chain.Document.Tasks ?? []).Where(t => t.Id is not null)
            .OrderBy(t => schedule?.StepOf(t.Id!) ?? 0).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
        var done = ordered.Where(t => StateOf(t.Id!) == TaskState.Done).Select(t => t.Id!).ToHashSet();
        var doing = ordered.Where(t => StateOf(t.Id!) == TaskState.InProgress).Select(t => t.Id!).ToHashSet();
        var waiting = ordered.Where(t => !done.Contains(t.Id!) && !doing.Contains(t.Id!)).ToList();
        IReadOnlyList<string> Before(WorkTask t) => schedule?.Before(t.Id!) ?? t.After ?? [];
        bool Open(WorkTask t) => chain.OpenDecisions(t.Decisions).Count > 0;

        return new TaskBoard
        {
            InProgress = [.. ordered.Where(t => doing.Contains(t.Id!)).Select(t => t.Id!)],
            Ready = [.. waiting.Where(t => Before(t).All(done.Contains) && !Open(t)).Select(t => t.Id!)],
            Held = [.. waiting.Where(t => Before(t).All(done.Contains) && Open(t)).Select(t => t.Id!)],
            Next = [.. waiting.Where(t => Before(t).Any(doing.Contains) && Before(t).All(x => done.Contains(x) || doing.Contains(x))).Select(t => t.Id!)],
        };
    }
}
