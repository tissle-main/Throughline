namespace Throughline.Core;

/// <summary>How far a goal is, in words a client reads.</summary>
public static class GoalStage
{
    public const string Done = "done", InProgress = "in-progress", Waiting = "waiting", NotStarted = "not-started";
}

/// <summary>An open decision someone has to answer.</summary>
/// <param name="People">Who is asked: the owner, then whoever decides when owners disagree.</param>
/// <param name="Held">Unfinished tasks it holds back, those that wait for them included.</param>
public sealed record ClientQuestion(string Decision, IReadOnlyList<string> People, int Held);

/// <summary>A goal and how far it is.</summary>
/// <param name="Waiting">Open decisions of the goal's stories and tasks.</param>
public sealed record ClientGoal(string Goal, string Stage, int Tasks, int Done, IReadOnlyList<string> Waiting);

/// <summary>
/// The project for the client: the questions waiting for someone's answer, the goals and how far each is,
/// what is already agreed and what the product does not do. Computed from the chain and, when there is one, the state from git.
/// </summary>
public sealed class ClientBrief
{
    /// <summary>Open decisions, most held work first.</summary>
    public required IReadOnlyList<ClientQuestion> Questions { get; init; }

    /// <summary>Everyone who is asked something: whoever decides escalations, then the product owner, then the rest.</summary>
    public required IReadOnlyList<string> People { get; init; }

    /// <summary>Whom to show first: whoever decides escalations, else the product owner, else the first person asked.</summary>
    public required string? Person { get; init; }

    /// <summary>Goals in the order of the document.</summary>
    public required IReadOnlyList<ClientGoal> Goals { get; init; }

    /// <summary>Decisions made and not superseded, in the order of the document.</summary>
    public required IReadOnlyList<string> Agreed { get; init; }

    public IEnumerable<ClientQuestion> For(string? person) => Questions.Where(q => person is null || q.People.Contains(person));

    public static ClientBrief Compute(Chain chain, ProjectState? state = null)
    {
        var overview = Overview.Compute(chain, state);
        var held = overview.Blockers.ToDictionary(b => b.Decision, b => b.Held);

        static string? Name(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var ids = (chain.Document.Decisions ?? []).Select(d => d.Id).OfType<string>().Distinct().Where(chain.Decisions.ContainsKey).ToList();
        var open = ids.Where(d => chain.OpenDecisions([d]).Count > 0).ToList();
        var questions = open.Select(d =>
        {
            var dec = chain.Decisions[d];
            return new ClientQuestion(d, [.. new[] { Name(dec.Owner), Name(dec.EscalateTo) }.OfType<string>().Distinct()], held.GetValueOrDefault(d));
        }).OrderByDescending(q => q.Held).ThenBy(q => open.IndexOf(q.Decision)).ToList();

        var escalation = open.Select(d => Name(chain.Decisions[d].EscalateTo)).OfType<string>().Distinct().ToList();
        var asked = questions.SelectMany(q => q.People).ToList();
        var owner = Name(chain.Document.Vision?.Owner);
        var people = escalation.Concat(owner is not null && asked.Contains(owner) ? [owner] : []).Concat(asked).Distinct().ToList();
        var person = people.FirstOrDefault();

        var goals = overview.Goals.Where(g => g.Goal is not null).Select(g => new ClientGoal(g.Goal!,
            g.Tasks > 0 && g.Done == g.Tasks ? GoalStage.Done
            : g.Done > 0 || g.InProgress > 0 ? GoalStage.InProgress
            : g.Waiting.Count > 0 ? GoalStage.Waiting
            : GoalStage.NotStarted, g.Tasks, g.Done, g.Waiting)).ToList();

        return new ClientBrief
        {
            Questions = questions,
            People = people,
            Person = person,
            Goals = goals,
            Agreed = [.. ids.Where(d => !chain.Decisions[d].IsOpen && !chain.SupersededBy.ContainsKey(d))],
        };
    }
}
