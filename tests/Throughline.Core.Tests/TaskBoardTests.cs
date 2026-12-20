using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>The unfinished tasks for the developer screen.</summary>
public class TaskBoardTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private static ProjectState State(ThroughlineDocument doc, string[] done, params string[] branches) =>
        ProjectState.Compute(doc, [new HistoryStep("a", doc, [], [], []), .. done.Select((t, i) => new HistoryStep($"m{i}", null, [t], [], [], t))], branches);

    [Fact]
    public void WithoutStateReadyIsTheFirstStepWithoutOpenDecisions()
    {
        var chain = new Chain(Doc());
        var b = TaskBoard.Compute(chain);
        Assert.Empty(b.InProgress);
        Assert.Empty(b.Next);
        Assert.Equal(chain.Schedule!.Ready(new HashSet<string>()).Select(t => t.Id).Order(), b.Ready.Order());
    }

    [Fact]
    public void TaskInProgressOpensWhatWaitsOnlyForIt()
    {
        var doc = Doc();
        var chain = new Chain(doc);
        var first = chain.Schedule!.Ready(new HashSet<string>()).First(t => chain.Schedule.Waiting(t.Id!).Count > 0).Id!;
        var b = TaskBoard.Compute(chain, State(doc, [], $"origin/{first}"));
        Assert.Equal([first], b.InProgress);
        Assert.DoesNotContain(first, b.Ready);
        foreach (var t in chain.Schedule.Waiting(first).Where(t => chain.Schedule.Before(t).All(x => x == first)))
            Assert.Contains(t, b.Next);
    }

    [Fact]
    public void OpenDecisionHoldsATaskWhoseWorkBeforeIsDone()
    {
        var doc = Doc();
        var chain = new Chain(doc);
        var before = chain.Schedule!.Upstream("US-08.2");
        var b = TaskBoard.Compute(chain, State(doc, [.. before]));
        Assert.Contains("US-08.2", b.Held);
        Assert.DoesNotContain("US-08.2", b.Ready);
    }

    [Fact]
    public void ListsDoNotOverlap()
    {
        var doc = Doc();
        var chain = new Chain(doc);
        var b = TaskBoard.Compute(chain, State(doc, [.. chain.Schedule!.At(1).Select(t => t.Id!)], $"origin/{chain.Schedule.At(2)[0].Id}"));
        var all = b.InProgress.Concat(b.Ready).Concat(b.Held).Concat(b.Next).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }
}
