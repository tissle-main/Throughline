using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>The project at a glance for the PM screen.</summary>
public class OverviewTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private static ProjectState State(ThroughlineDocument doc, string[] done, params string[] branches) =>
        ProjectState.Compute(doc, [new HistoryStep("a", doc, [], [], []), .. done.Select((t, i) => new HistoryStep($"m{i}", null, [t], [], [], t))], branches);

    [Fact]
    public void WithoutStateNothingIsDoneAndTheFirstStepIsReady()
    {
        var chain = new Chain(Doc());
        var o = Overview.Compute(chain);
        Assert.Equal(chain.Tasks.Count, o.Tasks);
        Assert.Equal(0, o.Done);
        Assert.Equal(0, o.InProgress);
        Assert.Equal(chain.Schedule!.Ready(new HashSet<string>()).Select(t => t.Id), o.Ready);
    }

    [Fact]
    public void GoalsFollowTheDocumentAndCountTheirTasks()
    {
        var chain = new Chain(Doc());
        var o = Overview.Compute(chain);
        Assert.Equal(chain.Document.Vision!.Goals!.Select(g => g.Id), o.Goals.Where(g => g.Goal is not null).Select(g => g.Goal));
        foreach (var g in o.Goals.Where(g => g.Goal is not null))
        {
            var stories = chain.StoriesOfGoal(g.Goal!);
            Assert.Equal(chain.Tasks.Values.Count(t => chain.StoriesOf(t).Any(stories.Contains)), g.Tasks);
        }
        var loose = chain.Tasks.Values.Count(t => chain.StoriesOf(t).Count == 0);
        Assert.Equal(loose > 0, o.Goals[^1].Goal is null);
    }

    [Fact]
    public void DoneAndStartedTasksAreCountedInTheirGoal()
    {
        var doc = Doc();
        var chain = new Chain(doc);
        var first = chain.Tasks.Values.First(t => chain.StoriesOf(t).Count > 0).Id!;
        var started = chain.Tasks.Keys.First(t => t != first);
        var o = Overview.Compute(chain, State(doc, [first], $"origin/{started}"));
        Assert.Equal(1, o.Done);
        Assert.Equal(1, o.InProgress);
        var goal = chain.StoriesOf(chain.Tasks[first]).SelectMany(s => s.Goals ?? []).First();
        Assert.Equal(1, o.Goals.Single(g => g.Goal == goal).Done);
    }

    [Fact]
    public void OpenDecisionHoldsItsTasksAndEverythingAfterThem()
    {
        var chain = new Chain(Doc());
        var o = Overview.Compute(chain);
        var b = o.Blockers.Single(x => x.Decision == "DEC-02");
        Assert.Contains("US-08.2", b.Tasks);
        foreach (var t in chain.Schedule!.Downstream("US-08.2")) Assert.Contains(t, b.Downstream.Concat(b.Tasks));
        Assert.Equal(o.Blockers.OrderByDescending(x => x.Held).Select(x => x.Held), o.Blockers.Select(x => x.Held));
    }

    [Fact]
    public void DecidedDecisionHoldsNothing()
    {
        var doc = Doc();
        doc.Decisions!.Single(d => d.Id == "DEC-02").Choice = "Так";
        Assert.DoesNotContain(Overview.Compute(new Chain(doc)).Blockers, b => b.Decision == "DEC-02");
    }

    [Fact]
    public void FinishedTaskIsNotHeld()
    {
        var doc = Doc();
        var o = Overview.Compute(new Chain(doc), State(doc, ["US-08.2"]));
        Assert.DoesNotContain(o.Blockers, b => b.Tasks.Contains("US-08.2"));
    }

    [Fact]
    public void OwnersCountTheirOpenDecisions()
    {
        var chain = new Chain(Doc());
        var o = Overview.Compute(chain);
        Assert.Equal(chain.Decisions.Values.Count(d => d.IsOpen && !chain.SupersededBy.ContainsKey(d.Id!)), o.Owners.Sum(x => x.Open.Count));
        Assert.Equal(o.Owners.OrderByDescending(x => x.Open.Count).Select(x => x.Open.Count), o.Owners.Select(x => x.Open.Count));
    }
}
