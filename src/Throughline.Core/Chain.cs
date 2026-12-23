namespace Throughline.Core;

/// <summary>
/// The links of a document in both directions: what each element points up to and what points down to it.
/// Built from any document, valid or not: links to missing elements are simply absent (the validator reports them).
/// </summary>
public sealed class Chain
{
    public ThroughlineDocument Document { get; }
    public IReadOnlyDictionary<string, Source> Sources { get; }

    /// <summary>Parts of sources by their id, with the source each belongs to.</summary>
    public IReadOnlyDictionary<string, (Source Source, SourcePart Part)> SourceParts { get; }

    /// <summary>Source id → the source that replaced it.</summary>
    public IReadOnlyDictionary<string, string> ReplacedBy { get; }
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
    private readonly ILookup<string, Story> storiesOfGoal;
    private readonly ILookup<string, Story> storiesOfRole;
    private readonly HashSet<string> later;

    public static string Key(string? story, string? criterion) => $"{story}/{criterion}";

    private Schedule? schedule;
    private bool scheduled;

    /// <summary>The order of stories by their after lists; null while stories wait for each other in a cycle.</summary>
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
        Sources = Index(doc.Sources, x => x.Id);
        var parts = new Dictionary<string, (Source, SourcePart)>();
        foreach (var x in doc.Sources ?? [])
            foreach (var p in x.Parts ?? [])
                if (p.Id is not null) parts.TryAdd(p.Id, (x, p));
        SourceParts = parts;
        var replacedBy = new Dictionary<string, string>();
        foreach (var x in doc.Sources ?? [])
            if (x.Id is not null && x.Replaces is not null && x.Replaces != x.Id) replacedBy.TryAdd(x.Replaces, x.Id);
        ReplacedBy = replacedBy;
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
        checkedBy = criteria.SelectMany(kv => (kv.Value.Item2.Checks ?? []).Distinct().Select(r => (r, kv.Key))).ToLookup(p => p.r, p => p.Key);
        storiesOfGoal = (doc.Stories ?? []).SelectMany(s => (s.Goals ?? []).Distinct().Select(g => (g, s))).ToLookup(p => p.g, p => p.s);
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

    public IReadOnlyList<Story> StoriesOfGoal(string goal) => [.. storiesOfGoal[goal]];

    /// <summary>The source a reference names: a source itself or the source of a part; null when it names neither.</summary>
    public Source? SourceOf(string reference) =>
        Sources.TryGetValue(reference, out var s) ? s : SourceParts.TryGetValue(reference, out var p) ? p.Source : null;

    /// <summary>The title of a source or of a part of one.</summary>
    public string? SourceTitle(string reference) =>
        Sources.TryGetValue(reference, out var s) ? s.Title : SourceParts.TryGetValue(reference, out var p) ? p.Part.Title : null;

    /// <summary>Goals, requirements and decisions that refer to the source or to a part of it, as "goal:G-1", "req:REQ-016", "dec:DEC-02".</summary>
    public IReadOnlyList<string> ReferencesTo(string source)
    {
        bool Hits(List<string>? refs) => (refs ?? []).Any(r => r == source || (SourceParts.TryGetValue(r, out var p) && p.Source.Id == source));
        return [.. (Document.Vision?.Goals ?? []).Where(g => Hits(g.Sources)).Select(g => "goal:" + g.Id)
            .Concat((Document.Requirements ?? []).Where(r => Hits(r.Sources)).Select(r => "req:" + r.Id))
            .Concat((Document.Decisions ?? []).Where(x => Hits(x.Sources)).Select(x => "dec:" + x.Id))];
    }
    public IReadOnlyList<Story> StoriesOfRole(string role) => [.. storiesOfRole[role]];

    /// <summary>Requirements a story implements: the union of what its criteria check.</summary>
    public IReadOnlyList<string> RequirementsOf(Story story) =>
        [.. (story.Acceptance ?? []).SelectMany(a => a.Checks ?? []).Distinct()];

    /// <summary>The story of the task: the story whose criteria it covers.</summary>
    public Story? StoryOf(WorkTask task) => task.Story is { } id && Stories.TryGetValue(id, out var s) ? s : null;

    /// <summary>The tasks of the story.</summary>
    public IReadOnlyList<WorkTask> TasksOf(Story story) => [.. (Document.Tasks ?? []).Where(t => t.Story == story.Id)];

    /// <summary>A story inherits the highest priority of its goals.</summary>
    public string? PriorityOf(Story story) =>
        (story.Goals ?? []).Select(g => Goals.TryGetValue(g, out var x) ? x.Priority : null).MaxBy(Priority.Rank) is { } p && Priority.Rank(p) > 0 ? p : null;

    /// <summary>A task has the priority of its story.</summary>
    public string? PriorityOf(WorkTask task) => StoryOf(task) is { } s ? PriorityOf(s) : null;

    /// <summary>The story serves only goals put off for later, so it is not planned now.</summary>
    public bool IsDeferred(Story story) => story.Goals is { Count: > 0 } g && g.All(later.Contains);

    public bool IsLater(string goal) => later.Contains(goal);

    /// <summary>Open decisions the story waits for. A replaced decision is history, not a wait.</summary>
    public IReadOnlyList<string> OpenDecisions(IEnumerable<string>? refs) =>
        [.. (refs ?? []).Where(x => Decisions.TryGetValue(x, out var d) && d.IsOpen && !SupersededBy.ContainsKey(x))];

    /// <summary>The decision in force at the end of the chain of replacements that starts at <paramref name="decision"/>.</summary>
    public string Current(string decision)
    {
        var seen = new HashSet<string> { decision };
        while (SupersededBy.TryGetValue(decision, out var next) && seen.Add(next)) decision = next;
        return decision;
    }

    /// <summary>Decisions the criteria of the story depend on, in the order met.</summary>
    public IReadOnlyList<string> DecisionsOf(Story story) =>
        [.. (story.Acceptance ?? []).SelectMany(a => a.Decisions ?? []).Distinct()];

    /// <summary>Decisions the criteria the task covers depend on, in the order met.</summary>
    public IReadOnlyList<string> DecisionsOf(WorkTask task) =>
        [.. (task.Covers ?? []).SelectMany(k => Criteria.TryGetValue(k, out var c) ? c.Criterion.Decisions ?? [] : []).Distinct()];

    /// <summary>Criteria that depend on the decision, by their full key.</summary>
    public IReadOnlyList<string> CriteriaOf(string decision) =>
        [.. Criteria.Where(c => c.Value.Criterion.Decisions?.Contains(decision) == true).Select(c => c.Key)];

    /// <summary>Stories whose criteria depend on the decision.</summary>
    public IReadOnlyList<string> WaitingFor(string decision) =>
        [.. (Document.Stories ?? []).Where(s => DecisionsOf(s).Contains(decision)).Select(s => s.Id!)];
}
