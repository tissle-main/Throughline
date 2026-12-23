namespace Throughline.Core;

/// <summary>The computed states of requirements (spec: «Стан»), in order.</summary>
public static class RequirementState
{
    /// <summary>No criterion checks it.</summary>
    public const string Uncovered = "uncovered";

    /// <summary>Criteria check it; none of their stories is accepted.</summary>
    public const string Planned = "planned";

    /// <summary>Some of its criteria belong to accepted stories.</summary>
    public const string Partial = "partial";

    /// <summary>Every criterion that checks it belongs to an accepted story.</summary>
    public const string Done = "done";
}

/// <param name="State">One of <see cref="RequirementState"/>.</param>
/// <param name="Accepted">Criteria that check it and belong to accepted stories.</param>
/// <param name="Criteria">Criteria that check it.</param>
public sealed record RequirementProgress(string State, int Accepted, int Criteria);

/// <param name="Accepted">Stories of the goal that are accepted.</param>
/// <param name="Stories">Stories that serve the goal.</param>
public sealed record GoalProgress(int Accepted, int Stories);

/// <summary>
/// The states the site shows for every level of the chain, computed upward from the state of the work: a task from
/// git, a story from its tasks and merges, a requirement from the stories of its criteria, a goal from its stories.
/// Upper levels never list what refers to them; they only count it.
/// </summary>
public sealed class Progress(Chain chain, ProjectState state)
{
    public Chain Chain { get; } = chain;
    public ProjectState State { get; } = state;

    /// <summary>The state of the work without any history: nothing started, the first stories can start.</summary>
    public static Progress Of(Chain chain, ProjectState? state) =>
        new(chain, state ?? ProjectState.Compute(chain.Document, [], []));

    /// <summary>One of <see cref="TaskState"/>.</summary>
    public string Task(string id) => State.Tasks.GetValueOrDefault(id)?.State ?? TaskState.NotStarted;

    /// <summary>One of <see cref="StoryState"/>.</summary>
    public string Story(string id) => State.Stories.GetValueOrDefault(id)?.State ?? StoryState.Waiting;

    public bool Accepted(string story) => Story(story) == StoryState.Accepted;

    /// <summary>A criterion is accepted with its story: QA checks the story whole.</summary>
    public bool CriterionAccepted(string key) => key.IndexOf('/') is var i and > 0 && Accepted(key[..i]);

    public RequirementProgress Requirement(string id)
    {
        var criteria = Chain.CriteriaChecking(id);
        var accepted = criteria.Count(CriterionAccepted);
        var s = criteria.Count == 0 ? RequirementState.Uncovered
            : accepted == criteria.Count ? RequirementState.Done
            : accepted > 0 ? RequirementState.Partial
            : RequirementState.Planned;
        return new(s, accepted, criteria.Count);
    }

    public GoalProgress Goal(string id)
    {
        var stories = Chain.StoriesOfGoal(id);
        return new(stories.Count(s => Accepted(s.Id!)), stories.Count);
    }

    /// <summary>Stories this one waits for that are not accepted yet.</summary>
    public IReadOnlyList<string> WaitingFor(string story) =>
        [.. (Chain.Stories.GetValueOrDefault(story)?.After ?? []).Where(a => Chain.Stories.ContainsKey(a) && !Accepted(a))];

    /// <summary>Criteria of the story closed by tasks, of all its criteria.</summary>
    public (int Closed, int All) Criteria(string story) =>
        State.Stories.GetValueOrDefault(story) is { } s ? (s.CriteriaDone, s.Criteria) : (0, Chain.Stories.GetValueOrDefault(story)?.Acceptance?.Count ?? 0);
}
