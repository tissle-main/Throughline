using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>States the site shows, computed upward from the state of the work (spec: «Стан»).</summary>
public class ProgressTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private static Progress With(params string[] closes)
    {
        var doc = Doc();
        var state = ProjectState.Compute(doc, [new("a", doc, [], [], []), .. closes.Select((c, i) => new HistoryStep($"m{i}", null, [c], [], []))], []);
        return new Progress(new Chain(doc), state);
    }

    [Fact]
    public void WithoutHistoryNothingIsStartedAndTheFirstStoryCanStart()
    {
        var p = Progress.Of(new Chain(Doc()), null);
        Assert.Equal(TaskState.NotStarted, p.Task("T-01"));
        Assert.Equal(StoryState.Ready, p.Story("US-20"));
        Assert.Equal(StoryState.Waiting, p.Story("US-08"));
        Assert.Equal(["US-21"], p.WaitingFor("US-08"));
        Assert.Equal(new GoalProgress(0, 5), p.Goal("G-1"));
    }

    [Fact]
    public void RequirementIsDoneWhenTheStoriesOfAllItsCriteriaAreAccepted()
    {
        Assert.Equal(new RequirementProgress(RequirementState.Planned, 0, 3), With().Requirement("REQ-001"));
        Assert.Equal(new RequirementProgress(RequirementState.Partial, 1, 3), With("US-01").Requirement("REQ-001"));
        Assert.Equal(new RequirementProgress(RequirementState.Done, 3, 3), With("US-01", "US-04", "US-05").Requirement("REQ-001"));
    }

    [Fact]
    public void RequirementNoCriterionChecksIsUncovered()
    {
        var doc = Doc();
        doc.Requirements!.Add(new Requirement { Id = "REQ-099", Kind = Requirement.Functional, Title = "Нова", Text = "Нова" });
        Assert.Equal(RequirementState.Uncovered, Progress.Of(new Chain(doc), null).Requirement("REQ-099").State);
    }

    [Fact]
    public void GoalCountsItsAcceptedStories()
    {
        var p = With("US-20", "US-21");
        Assert.Equal(new GoalProgress(1, 7), p.Goal("G-2"));
        Assert.Equal(StoryState.Ready, p.Story("US-08"));
        Assert.True(p.CriterionAccepted("US-21/AC-1"));
    }
}
