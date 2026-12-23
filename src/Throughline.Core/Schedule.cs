namespace Throughline.Core;

/// <summary>
/// The order of stories (spec: "Порядок виконання"): a story's step is one more than the latest step among the
/// stories it waits for (<see cref="Story.After"/>). Stories of one step can be done in parallel, and so can the
/// tasks of one story.
/// </summary>
public sealed class Schedule
{
    private readonly Dictionary<string, int> step;
    private readonly ILookup<string, string> waitingFor;   // story → stories in its after
    private readonly ILookup<string, string> waitedBy;     // story → stories whose after names it
    private readonly Chain chain;

    private Schedule(Chain chain, Dictionary<string, int> step)
    {
        this.chain = chain;
        this.step = step;
        var edges = chain.Stories.Values.SelectMany(s => (s.After ?? []).Where(chain.Stories.ContainsKey).Distinct().Select(a => (Story: s.Id!, Before: a))).ToList();
        waitingFor = edges.ToLookup(e => e.Story, e => e.Before);
        waitedBy = edges.ToLookup(e => e.Before, e => e.Story);
        Steps = step.Count == 0 ? 0 : step.Values.Max();
    }

    /// <summary>The schedule of the chain's stories, or null when stories wait for each other in a cycle.</summary>
    public static Schedule? Build(Chain chain)
    {
        var step = new Dictionary<string, int>();
        var visiting = new HashSet<string>();
        bool Visit(string id)
        {
            if (step.ContainsKey(id)) return true;
            if (!visiting.Add(id)) return false;
            var s = 1;
            foreach (var a in chain.Stories[id].After ?? [])
            {
                if (!chain.Stories.ContainsKey(a)) continue;
                if (!Visit(a)) return false;
                s = Math.Max(s, step[a] + 1);
            }
            visiting.Remove(id);
            step[id] = s;
            return true;
        }
        foreach (var id in chain.Stories.Keys)
            if (!Visit(id)) return null;
        return new Schedule(chain, step);
    }

    /// <summary>Number of steps: the latest step.</summary>
    public int Steps { get; }

    public int StepOf(string story) => step.GetValueOrDefault(story);

    /// <summary>Stories at the step, in file order.</summary>
    public IReadOnlyList<Story> At(int s) => [.. (chain.Document.Stories ?? []).Where(x => x.Id is not null && StepOf(x.Id) == s)];

    public int Width(int s) => step.Values.Count(v => v == s);

    /// <summary>Stories this one waits for directly.</summary>
    public IReadOnlyList<string> Before(string story) => [.. waitingFor[story]];

    /// <summary>Stories that wait for this one directly.</summary>
    public IReadOnlyList<string> Waiting(string story) => [.. waitedBy[story]];

    /// <summary>Everything that must be accepted before the story, however far back.</summary>
    public IReadOnlySet<string> Upstream(string story) => Walk(story, waitingFor);

    /// <summary>Everything that cannot start until the story is accepted, however far ahead.</summary>
    public IReadOnlySet<string> Downstream(string story) => Walk(story, waitedBy);

    private static HashSet<string> Walk(string start, ILookup<string, string> next)
    {
        var seen = new HashSet<string>();
        var queue = new Queue<string>([start]);
        while (queue.TryDequeue(out var id))
            foreach (var n in next[id])
                if (seen.Add(n)) queue.Enqueue(n);
        return seen;
    }

    /// <summary>The story can start: everything in its after is accepted.</summary>
    public bool CanStart(string story, IReadOnlySet<string> accepted) => waitingFor[story].All(accepted.Contains);

    /// <summary>
    /// Tasks that can start now: not done, their story can start and is not accepted, and no criterion the task covers
    /// depends on an open decision (the other tasks of the story go ahead).
    /// </summary>
    public IReadOnlyList<WorkTask> Ready(IReadOnlySet<string> done, IReadOnlySet<string> accepted) =>
        [.. (chain.Document.Tasks ?? []).Where(t => t.Id is not null && !done.Contains(t.Id) && chain.StoryOf(t) is { } s
            && !accepted.Contains(s.Id!) && CanStart(s.Id!, accepted) && chain.OpenDecisions(chain.DecisionsOf(t)).Count == 0)];
}
