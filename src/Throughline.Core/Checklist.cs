namespace Throughline.Core;

/// <summary>How the tests of a criterion ended.</summary>
public static class CheckStatus
{
    /// <summary>A test of the criterion failed.</summary>
    public const string Failed = "failed";
    /// <summary>No test marks the criterion.</summary>
    public const string Untested = "untested";
    /// <summary>Tests exist, but there are no results for them (or they were skipped).</summary>
    public const string NotRun = "not-run";
    /// <summary>Every test of the criterion passed.</summary>
    public const string Passed = "passed";
}

/// <summary>How far the work on a criterion is: the tasks that cover it, by their state from git.</summary>
public static class WorkStage
{
    public const string Done = "done", InProgress = "in-progress", NotStarted = "not-started";
}

/// <param name="Status">One of <see cref="CheckStatus"/>; null when there are no test results to judge by.</param>
/// <param name="Work">One of <see cref="WorkStage"/>.</param>
/// <param name="Tasks">Tasks that cover the criterion.</param>
/// <param name="Decisions">Open decisions of the criterion's story.</param>
/// <param name="Deferred">The story serves only goals set for later.</param>
public sealed record CheckItem(string Criterion, string? Status, string Work, IReadOnlyList<CriterionTest> Tests,
    IReadOnlyList<string> Tasks, IReadOnlyList<string> Decisions, bool Deferred)
{
    /// <summary>What QA looks at first: a failing test, or work that is merged but not proven by passing tests.</summary>
    public bool NeedsAttention => Status == CheckStatus.Failed || (Work == WorkStage.Done && Status is not null && Status != CheckStatus.Passed);
}

/// <summary>
/// The criteria as QA checks them: for each, its tests and how they ended, and how far the work on it is.
/// Failing tests come first, then other criteria that need attention, then work in progress, then the rest in the order of the document.
/// </summary>
public sealed class Checklist
{
    public required IReadOnlyList<CheckItem> Items { get; init; }

    /// <summary>Test markers that name a criterion the document does not have.</summary>
    public required IReadOnlyList<TestMarker> Unknown { get; init; }

    public static Checklist Compute(Chain chain, ProjectState? state = null, TestCoverage? tests = null)
    {
        string StateOf(string id) => state?.Tasks.GetValueOrDefault(id)?.State ?? TaskState.NotStarted;
        var items = chain.Criteria.Select((c, index) =>
        {
            var (story, _) = c.Value;
            var tasks = chain.TasksCovering(c.Key).Select(t => t.Id!).ToList();
            var states = tasks.Select(StateOf).ToList();
            var work = states.Count > 0 && states.All(s => s == TaskState.Done) ? WorkStage.Done
                : states.Any(s => s != TaskState.NotStarted) ? WorkStage.InProgress : WorkStage.NotStarted;
            var list = tests?.Criteria.GetValueOrDefault(c.Key) ?? [];
            string? status = tests is null ? null
                : list.Count == 0 ? CheckStatus.Untested
                : list.Any(t => t.Outcome == TestOutcome.Failed) ? CheckStatus.Failed
                : list.All(t => t.Outcome == TestOutcome.Passed) ? CheckStatus.Passed
                : CheckStatus.NotRun;
            return (index, item: new CheckItem(c.Key, status, work, list, tasks, chain.OpenDecisions(story.Decisions), chain.IsDeferred(story)));
        });
        return new Checklist
        {
            Items = [.. items.OrderBy(x => x.item.Status == CheckStatus.Failed ? 0 : x.item.NeedsAttention ? 1 : x.item.Work == WorkStage.InProgress ? 2 : 3).ThenBy(x => x.index).Select(x => x.item)],
            Unknown = tests?.Unknown ?? [],
        };
    }
}
