using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>The criteria as QA checks them.</summary>
public class ChecklistTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private static ProjectState State(ThroughlineDocument doc, string[] done, params string[] branches) =>
        ProjectState.Compute(doc, [new HistoryStep("a", doc, [], [], []), .. done.Select((t, i) => new HistoryStep($"m{i}", null, [t], [], [], t))], branches);

    private static TestCoverage Tests(Chain chain, Dictionary<string, string>? results, params (string Test, string Criterion)[] marks) =>
        TestCoverage.Compute(chain, marks.Select(m => new TestMarker(m.Test, m.Criterion, "T.cs", 1)), results);

    /// <summary>A criterion covered by exactly one task, and that task.</summary>
    private static (string Criterion, string Task) OneTask(Chain chain) =>
        chain.Criteria.Keys.Select(k => (k, chain.TasksCovering(k))).Where(x => x.Item2.Count == 1).Select(x => (x.k, x.Item2[0].Id!)).First();

    [Fact]
    public void WithoutTestsThereIsNoStatusAndEveryCriterionIsListed()
    {
        var chain = new Chain(Doc());
        var list = Checklist.Compute(chain);
        Assert.Equal(chain.Criteria.Count, list.Items.Count);
        Assert.All(list.Items, i => Assert.Null(i.Status));
        Assert.All(list.Items, i => Assert.Equal(WorkStage.NotStarted, i.Work));
        Assert.Equal(chain.Criteria.Keys, list.Items.Select(i => i.Criterion));
    }

    [Fact]
    public void StatusFollowsTheTests()
    {
        var chain = new Chain(Doc());
        var keys = chain.Criteria.Keys.Take(4).ToList();
        var results = new Dictionary<string, string> { ["N.C.Pass"] = TestOutcome.Passed, ["N.C.Fail"] = TestOutcome.Failed };
        var list = Checklist.Compute(chain, null, Tests(chain, results, ("N.C.Pass", keys[0]), ("N.C.Fail", keys[1]), ("N.C.Pass", keys[1]), ("N.C.Other", keys[2])));
        string StatusOf(string k) => list.Items.Single(i => i.Criterion == k).Status!;
        Assert.Equal(CheckStatus.Passed, StatusOf(keys[0]));
        Assert.Equal(CheckStatus.Failed, StatusOf(keys[1]));
        Assert.Equal(CheckStatus.NotRun, StatusOf(keys[2]));
        Assert.Equal(CheckStatus.Untested, StatusOf(keys[3]));
        Assert.Equal(keys[1], list.Items[0].Criterion);
    }

    [Fact]
    public void MergedWorkWithoutPassingTestsNeedsAttention()
    {
        var doc = Doc();
        var chain = new Chain(doc);
        var (key, task) = OneTask(chain);
        var list = Checklist.Compute(chain, State(doc, [task]), Tests(chain, null));
        var item = list.Items.Single(i => i.Criterion == key);
        Assert.Equal(WorkStage.Done, item.Work);
        Assert.True(item.NeedsAttention);
        Assert.Equal(key, list.Items[0].Criterion);
    }

    [Fact]
    public void BranchPutsTheCriterionInProgressBeforeTheRest()
    {
        var doc = Doc();
        var chain = new Chain(doc);
        var (key, task) = OneTask(chain);
        var list = Checklist.Compute(chain, State(doc, [], $"origin/{task}"), Tests(chain, null));
        var item = list.Items.Single(i => i.Criterion == key);
        Assert.Equal(WorkStage.InProgress, item.Work);
        Assert.False(item.NeedsAttention);
        Assert.Equal(WorkStage.InProgress, list.Items[0].Work);
    }

    [Fact]
    public void OpenDecisionOfTheStoryIsShown()
    {
        var chain = new Chain(Doc());
        var story = chain.Stories.Values.First(s => chain.OpenDecisions(s.Decisions).Count > 0);
        var item = Checklist.Compute(chain).Items.First(i => i.Criterion.StartsWith(story.Id + "/", StringComparison.Ordinal));
        Assert.Equal(chain.OpenDecisions(story.Decisions), item.Decisions);
    }

    [Fact]
    public void UnknownMarkersComeFromTheTests()
    {
        var chain = new Chain(Doc());
        var list = Checklist.Compute(chain, null, Tests(chain, null, ("N.C.X", "US-99/AC-1")));
        Assert.Equal("US-99/AC-1", Assert.Single(list.Unknown).Criterion);
    }
}
