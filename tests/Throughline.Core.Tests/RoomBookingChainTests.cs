using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>The reference sample: clean, and its chain as SPEC.md describes it.</summary>
public class RoomBookingChainTests
{
    private static Chain Chain()
    {
        var r = TestData.RoomBooking();
        Assert.True(r.Success, string.Join("\n", r.Diagnostics.Items));
        return r.Chain!;
    }

    [Fact]
    public void SampleHasNoErrorsAndNoWarnings()
    {
        var r = TestData.RoomBooking();
        Assert.Empty(r.Diagnostics.Items);
    }

    [Fact]
    public void SampleSize()
    {
        var c = Chain();
        Assert.Equal(5, c.Roles.Count);
        Assert.Equal(4, c.Goals.Count);
        Assert.Equal(19, c.Stories.Count);
        Assert.Equal(56, c.Criteria.Count);
        Assert.Equal(41, c.Tasks.Count);
        Assert.Equal(25, c.Requirements.Count);
        Assert.Equal([14, 9, 1, 1], RequirementRules.Kinds.Select(k => c.Requirements.Values.Count(r => r.Kind == k.Kind)));
    }

    [Fact]
    public void EveryCriterionIsCoveredAndEveryRequirementIsChecked()
    {
        var c = Chain();
        Assert.All(c.Criteria.Keys, k => Assert.NotEmpty(c.TasksCovering(k)));
        Assert.All(c.Requirements.Values, r => Assert.True(c.CriteriaChecking(r.Id!).Count + c.TasksServing(r.Id!).Count > 0, r.Id));
    }

    [Fact]
    public void StoryRequirementsAreWhatItsCriteriaCheck()
    {
        var c = Chain();
        Assert.Equal(["REQ-009", "REQ-016", "NFR-001", "REQ-013", "REQ-011", "REQ-023", "NFR-007"], c.RequirementsOf(c.Stories["US-08"]));
        Assert.Equal(["US-08/AC-3", "US-08/AC-4"], c.CriteriaChecking("REQ-016"));
    }

    [Fact]
    public void TasksCoverCriteriaOfSeveralStories()
    {
        var c = Chain();
        Assert.Equal(["US-09.1", "US-13.1", "US-14.1"], c.TasksCovering("US-14/AC-1").Select(t => t.Id));
        Assert.Equal(["US-09", "US-14"], c.StoriesOf(c.Tasks["US-09.1"]).Select(s => s.Id));
        Assert.Equal(["US-08.1", "US-08.2", "F-1.1", "F-1.2"], c.TasksOf(c.Stories["US-08"]).Select(t => t.Id));
    }

    [Fact]
    public void PriorityComesFromGoals()
    {
        var c = Chain();
        Assert.Equal(Priority.Must, c.PriorityOf(c.Stories["US-08"]));
        Assert.Equal(Priority.Should, c.PriorityOf(c.Stories["US-17"]));
        Assert.Equal(Priority.Must, c.PriorityOf(c.Tasks["D-3.1"]));
        Assert.Equal(Priority.Should, c.PriorityOf(c.Tasks["E-2.1"]));
    }

    [Fact]
    public void OpenDecisionsBlockTheirWork()
    {
        var c = Chain();
        Assert.All(c.Decisions.Values, d => Assert.True(d.IsOpen));
        Assert.Equal(["US-08.2", "D-1.3"], c.WaitingFor("DEC-02"));
        Assert.Equal(["DEC-01"], c.OpenDecisions(c.Stories["US-04"].Decisions));
    }
}
