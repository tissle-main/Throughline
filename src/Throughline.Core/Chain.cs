namespace Throughline.Core;

/// <summary>
/// The links of a document in both directions: what each element points up to and what points down to it.
/// Built from any document, valid or not: links to missing elements are simply absent (the validator reports them).
/// </summary>
public sealed class Chain
{
    public ThroughlineDocument Document { get; }
    public IReadOnlyDictionary<string, Role> Roles { get; }
    public IReadOnlyDictionary<string, Goal> Goals { get; }
    public IReadOnlyDictionary<string, Requirement> Requirements { get; }
    public IReadOnlyDictionary<string, Story> Stories { get; }
    public IReadOnlyDictionary<string, WorkTask> Tasks { get; }
    public IReadOnlyDictionary<string, Decision> Decisions { get; }

    /// <summary>Decision id → the decision that replaced it.</summary>
    public IReadOnlyDictionary<string, string> SupersededBy { get; }
    public IReadOnlyDictionary<string, DodItem> Dod { get; }

    /// <summary>Acceptance criteria by their full key, "US-08/AC-2".</summary>
    public IReadOnlyDictionary<string, (Story Story, AcceptanceCriterion Criterion)> Criteria { get; }

    private readonly ILookup<string, WorkTask> coveredBy;
    private readonly ILookup<string, string> checkedBy;
    private readonly ILookup<string, WorkTask> servedBy;
    private readonly ILookup<string, WorkTask> dodBy;
    private readonly ILookup<string, Story> storiesOfGoal;
    private readonly ILookup<string, Requirement> requirementsOfGoal;
    private readonly ILookup<string, Story> storiesOfRole;
    private readonly HashSet<string> later;

    public static string Key(string? story, string? criterion) => $"{story}/{criterion}";

    private Schedule? schedule;
    private bool scheduled;

    /// <summary>The order of tasks by their after lists; null while tasks wait for each other in a cycle.</summary>
    public Schedule? Schedule
    {
        get
        {
            if (!scheduled) { schedule = Throughline.Core.Schedule.Build(this); scheduled = true; }
            return schedule;
        }
    }

    public Chain(ThroughlineDocument doc)
    {
        Document = doc;
        Roles = Index(doc.Vision?.Roles, r => r.Id);
        Goals = Index(doc.Vision?.Goals, g => g.Id);
        Requirements = Index(doc.Requirements, r => r.Id);
        Stories = Index(doc.Stories, s => s.Id);
        Tasks = Index(doc.Tasks, t => t.Id);
        Decisions = Index(doc.Decisions, x => x.Id);
        var supersededBy = new Dictionary<string, string>();
        foreach (var x in doc.Decisions ?? [])
            if (x.Id is not null && x.Supersedes is not null && x.Supersedes != x.Id) supersededBy.TryAdd(x.Supersedes, x.Id);
        SupersededBy = supersededBy;
        Dod = Index(doc.DefinitionOfDone, x => x.Id);

        var criteria = new Dictionary<string, (Story, AcceptanceCriterion)>();
        foreach (var s in doc.Stories ?? [])
            foreach (var a in s.Acceptance ?? [])
                if (s.Id is not null && a.Id is not null) criteria.TryAdd(Key(s.Id, a.Id), (s, a));
        Criteria = criteria;

        var tasks = doc.Tasks ?? [];
        coveredBy = tasks.SelectMany(t => (t.Covers ?? []).Distinct().Select(c => (c, t))).ToLookup(p => p.c, p => p.t);
        servedBy = tasks.SelectMany(t => (t.Requirements ?? []).Distinct().Select(r => (r, t))).ToLookup(p => p.r, p => p.t);
        dodBy = tasks.SelectMany(t => (t.Dod ?? []).Distinct().Select(x => (x, t))).ToLookup(p => p.x, p => p.t);
        checkedBy = criteria.SelectMany(kv => (kv.Value.Item2.Checks ?? []).Distinct().Select(r => (r, kv.Key))).ToLookup(p => p.r, p => p.Key);
        storiesOfGoal = (doc.Stories ?? []).SelectMany(s => (s.Goals ?? []).Distinct().Select(g => (g, s))).ToLookup(p => p.g, p => p.s);
        requirementsOfGoal = (doc.Requirements ?? []).SelectMany(r => (r.Goals ?? []).Distinct().Select(g => (g, r))).ToLookup(p => p.g, p => p.r);
        storiesOfRole = (doc.Stories ?? []).Where(s => s.As is not null).ToLookup(s => s.As!);
        later = [.. doc.Scope?.Later ?? []];
    }

    private static Dictionary<string, T> Index<T>(List<T>? list, Func<T, string?> id)
    {
        var map = new Dictionary<string, T>();
        foreach (var x in list ?? [])
            if (id(x) is { } k) map.TryAdd(k, x);
        return map;
    }

    /// <summary>Tasks that make the criterion true.</summary>
    public IReadOnlyList<WorkTask> TasksCovering(string criterion) => [.. coveredBy[criterion]];

    /// <summary>Criteria (full keys) that verify the requirement.</summary>
    public IReadOnlyList<string> CriteriaChecking(string requirement) => [.. checkedBy[requirement]];

    /// <summary>Technical tasks that serve the requirement.</summary>
    public IReadOnlyList<WorkTask> TasksServing(string requirement) => [.. servedBy[requirement]];

    /// <summary>Tasks that provide a Definition of Done item.</summary>
    public IReadOnlyList<WorkTask> TasksProviding(string dod) => [.. dodBy[dod]];

    public IReadOnlyList<Story> StoriesOfGoal(string goal) => [.. storiesOfGoal[goal]];
    public IReadOnlyList<Requirement> RequirementsOfGoal(string goal) => [.. requirementsOfGoal[goal]];
    public IReadOnlyList<Story> StoriesOfRole(string role) => [.. storiesOfRole[role]];

    /// <summary>Requirements a story implements: the union of what its criteria check.</summary>
    public IReadOnlyList<string> RequirementsOf(Story story) =>
        [.. (story.Acceptance ?? []).SelectMany(a => a.Checks ?? []).Distinct()];

    /// <summary>Stories whose criteria the task covers.</summary>
    public IReadOnlyList<Story> StoriesOf(WorkTask task) =>
        [.. (task.Covers ?? []).Select(c => Criteria.TryGetValue(c, out var x) ? x.Story : null).OfType<Story>().Distinct()];

    /// <summary>Tasks that cover at least one criterion of the story.</summary>
    public IReadOnlyList<WorkTask> TasksOf(Story story) =>
        [.. (Document.Tasks ?? []).Where(t => (t.Covers ?? []).Any(c => Criteria.TryGetValue(c, out var x) && x.Story == story))];

    /// <summary>A story inherits the highest priority of its goals.</summary>
    public string? PriorityOf(Story story) =>
        (story.Goals ?? []).Select(g => Goals.TryGetValue(g, out var x) ? x.Priority : null).MaxBy(Priority.Rank) is { } p && Priority.Rank(p) > 0 ? p : null;

    /// <summary>A task inherits the highest priority of the stories it covers and the requirements it serves.</summary>
    public string? PriorityOf(WorkTask task) =>
        StoriesOf(task).Select(PriorityOf)
            .Concat((task.Requirements ?? []).Select(r => Requirements.TryGetValue(r, out var x) ? x.Priority ?? GoalPriority(x.Goals) : null))
            .MaxBy(Priority.Rank) is { } p && Priority.Rank(p) > 0 ? p : null;

    private string? GoalPriority(List<string>? goals) =>
        (goals ?? []).Select(g => Goals.TryGetValue(g, out var x) ? x.Priority : null).MaxBy(Priority.Rank);

    /// <summary>The story serves only goals put off for later, so it is not planned now.</summary>
    public bool IsDeferred(Story story) => story.Goals is { Count: > 0 } g && g.All(later.Contains);

    public bool IsLater(string goal) => later.Contains(goal);

    /// <summary>Open decisions the story or task waits for. A replaced decision is history, not a wait.</summary>
    public IReadOnlyList<string> OpenDecisions(IEnumerable<string>? refs) =>
        [.. (refs ?? []).Where(x => Decisions.TryGetValue(x, out var d) && d.IsOpen && !SupersededBy.ContainsKey(x))];

    /// <summary>The decision in force at the end of the chain of replacements that starts at <paramref name="decision"/>.</summary>
    public string Current(string decision)
    {
        var seen = new HashSet<string> { decision };
        while (SupersededBy.TryGetValue(decision, out var next) && seen.Add(next)) decision = next;
        return decision;
    }

    /// <summary>Stories and tasks that refer to the decision.</summary>
    public IReadOnlyList<string> WaitingFor(string decision) =>
        [.. (Document.Stories ?? []).Where(s => s.Decisions?.Contains(decision) == true).Select(s => s.Id!)
            .Concat((Document.Tasks ?? []).Where(t => t.Decisions?.Contains(decision) == true).Select(t => t.Id!))];
}
