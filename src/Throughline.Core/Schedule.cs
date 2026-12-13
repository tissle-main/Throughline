namespace Throughline.Core;

/// <summary>
/// The order of tasks (spec: "Порядок виконання"): a task's step is one more than the latest step among the tasks
/// it waits for (<see cref="WorkTask.After"/>). Tasks of one step can be done in parallel.
/// </summary>
public sealed class Schedule
{
    private readonly Dictionary<string, int> step;
    private readonly ILookup<string, string> waitingFor;   // task → tasks in its after
    private readonly ILookup<string, string> waitedBy;     // task → tasks whose after names it
    private readonly Chain chain;

    private Schedule(Chain chain, Dictionary<string, int> step)
    {
        this.chain = chain;
        this.step = step;
        var edges = chain.Tasks.Values.SelectMany(t => (t.After ?? []).Where(chain.Tasks.ContainsKey).Distinct().Select(a => (Task: t.Id!, Before: a))).ToList();
        waitingFor = edges.ToLookup(e => e.Task, e => e.Before);
        waitedBy = edges.ToLookup(e => e.Before, e => e.Task);
        Steps = step.Count == 0 ? 0 : step.Values.Max();
    }

    /// <summary>The schedule of the chain's tasks, or null when tasks wait for each other in a cycle.</summary>
    public static Schedule? Build(Chain chain)
    {
        var step = new Dictionary<string, int>();
        var visiting = new HashSet<string>();
        bool Visit(string id)
        {
            if (step.ContainsKey(id)) return true;
            if (!visiting.Add(id)) return false;
            var s = 1;
            foreach (var a in chain.Tasks[id].After ?? [])
            {
                if (!chain.Tasks.ContainsKey(a)) continue;
                if (!Visit(a)) return false;
                s = Math.Max(s, step[a] + 1);
            }
            visiting.Remove(id);
            step[id] = s;
            return true;
        }
        foreach (var id in chain.Tasks.Keys)
            if (!Visit(id)) return null;
        return new Schedule(chain, step);
    }

    /// <summary>Number of steps: the latest step.</summary>
    public int Steps { get; }

    public int StepOf(string task) => step.GetValueOrDefault(task);

    /// <summary>Tasks at the step, in file order.</summary>
    public IReadOnlyList<WorkTask> At(int s) => [.. (chain.Document.Tasks ?? []).Where(t => t.Id is not null && StepOf(t.Id) == s)];

    public int Width(int s) => step.Values.Count(v => v == s);

    /// <summary>Tasks this one waits for directly.</summary>
    public IReadOnlyList<string> Before(string task) => [.. waitingFor[task]];

    /// <summary>Tasks that wait for this one directly.</summary>
    public IReadOnlyList<string> Waiting(string task) => [.. waitedBy[task]];

    /// <summary>Everything that must be done before the task, however far back.</summary>
    public IReadOnlySet<string> Upstream(string task) => Walk(task, waitingFor);

    /// <summary>Everything that cannot start until the task is done, however far ahead.</summary>
    public IReadOnlySet<string> Downstream(string task) => Walk(task, waitedBy);

    private static HashSet<string> Walk(string start, ILookup<string, string> next)
    {
        var seen = new HashSet<string>();
        var queue = new Queue<string>([start]);
        while (queue.TryDequeue(out var id))
            foreach (var n in next[id])
                if (seen.Add(n)) queue.Enqueue(n);
        return seen;
    }

    /// <summary>Tasks that can start now: not done, everything in their after done, no open decision.</summary>
    public IReadOnlyList<WorkTask> Ready(IReadOnlySet<string> done) =>
        [.. (chain.Document.Tasks ?? []).Where(t => t.Id is not null && !done.Contains(t.Id)
            && waitingFor[t.Id].All(done.Contains) && chain.OpenDecisions(t.Decisions).Count == 0)];
}
