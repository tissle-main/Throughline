namespace Throughline.Core;

/// <summary>Progress of the tasks that serve a goal; <see cref="Goal"/> is null for tasks that serve no story.</summary>
/// <param name="Waiting">Open decisions of the goal's stories and tasks.</param>
public sealed record GoalProgress(string? Goal, int Tasks, int Done, int InProgress, IReadOnlyList<string> Waiting);

/// <summary>An open decision that holds work back.</summary>
/// <param name="Tasks">Unfinished tasks that name the decision.</param>
/// <param name="Downstream">Unfinished tasks that wait for those tasks, however far ahead.</param>
public sealed record Blocker(string Decision, IReadOnlyList<string> Tasks, IReadOnlyList<string> Downstream)
{
    public int Held => Tasks.Count + Downstream.Count;
}

/// <summary>Open decisions of one owner; <see cref="Owner"/> is null for decisions with no owner.</summary>
public sealed record OwnerLoad(string? Owner, IReadOnlyList<string> Open);

/// <summary>
/// The project at a glance for whoever plans the work: tasks by goal, the open decisions that hold work back,
/// and who has to decide. Computed from the chain and, when there is one, the state from git.
/// </summary>
public sealed class Overview
{
    public required int Tasks { get; init; }
    public required int Done { get; init; }
    public required int InProgress { get; init; }

    /// <summary>Tasks that can start now (from the state, or from the plan alone when there is no state).</summary>
    public required IReadOnlyList<string> Ready { get; init; }

    /// <summary>Goals in the order of the document, then tasks that serve no story, if any.</summary>
    public required IReadOnlyList<GoalProgress> Goals { get; init; }

    /// <summary>Open decisions that hold back at least one task, most held first.</summary>
    public required IReadOnlyList<Blocker> Blockers { get; init; }

    /// <summary>Owners by the number of open decisions, most first.</summary>
    public required IReadOnlyList<OwnerLoad> Owners { get; init; }

    public static Overview Compute(Chain chain, ProjectState? state = null)
    {
        var tasks = (chain.Document.Tasks ?? []).Where(t => t.Id is not null).ToList();
        string StateOf(string id) => state?.Tasks.GetValueOrDefault(id)?.State ?? TaskState.NotStarted;
        bool Finished(string id) => StateOf(id) == TaskState.Done;

        GoalProgress Progress(string? goal, IReadOnlyList<WorkTask> of, IEnumerable<string>? decisions) => new(goal, of.Count,
            of.Count(t => Finished(t.Id!)), of.Count(t => StateOf(t.Id!) == TaskState.InProgress),
            [.. chain.OpenDecisions((decisions ?? []).Concat(of.SelectMany(t => t.Decisions ?? [])).Distinct().Order(StringComparer.Ordinal))]);

        var goals = (chain.Document.Vision?.Goals ?? []).Where(g => g.Id is not null).Select(g =>
        {
            var stories = chain.StoriesOfGoal(g.Id!);
            var of = tasks.Where(t => chain.StoriesOf(t).Any(stories.Contains)).ToList();
            return Progress(g.Id, of, stories.SelectMany(s => s.Decisions ?? []));
        }).ToList();
        var loose = tasks.Where(t => chain.StoriesOf(t).Count == 0).ToList();
        if (loose.Count > 0) goals.Add(Progress(null, loose, null));

        var schedule = chain.Schedule;
        var blockers = chain.Decisions.Keys.Select(d =>
        {
            var held = tasks.Where(t => !Finished(t.Id!) && chain.OpenDecisions(t.Decisions).Contains(d)).Select(t => t.Id!).ToList();
            var after = schedule is null ? [] : held.SelectMany(schedule.Downstream).Distinct().Where(t => !held.Contains(t) && !Finished(t)).Order(StringComparer.Ordinal).ToList();
            return new Blocker(d, held, after);
        }).Where(b => b.Tasks.Count > 0).OrderByDescending(b => b.Held).ThenBy(b => b.Decision, StringComparer.Ordinal).ToList();

        var owners = chain.Decisions.Keys.Where(d => chain.OpenDecisions([d]).Count > 0)
            .GroupBy(d => string.IsNullOrWhiteSpace(chain.Decisions[d].Owner) ? null : chain.Decisions[d].Owner)
            .Select(g => new OwnerLoad(g.Key, [.. g.Order(StringComparer.Ordinal)]))
            .OrderByDescending(o => o.Open.Count).ThenBy(o => o.Owner is null).ThenBy(o => o.Owner, StringComparer.Ordinal).ToList();

        var ready = state?.Ready ?? (IReadOnlyList<string>?)schedule?.Ready(new HashSet<string>()).Select(t => t.Id!).ToList() ?? [];
        return new Overview
        {
            Tasks = tasks.Count,
            Done = tasks.Count(t => Finished(t.Id!)),
            InProgress = tasks.Count(t => StateOf(t.Id!) == TaskState.InProgress),
            Ready = ready,
            Goals = goals,
            Blockers = blockers,
            Owners = owners,
        };
    }
}
