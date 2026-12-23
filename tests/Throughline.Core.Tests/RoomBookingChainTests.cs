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
        Assert.Equal(2, c.Sources.Count);
        Assert.Equal(6, c.SourceParts.Count);
        Assert.Equal(6, c.Roles.Count);
        Assert.Equal(5, c.Goals.Count);
        Assert.Equal(24, c.Stories.Count);
        Assert.Equal(70, c.Criteria.Count);
        Assert.Equal(37, c.Tasks.Count);
        Assert.Equal(25, c.Requirements.Count);
        Assert.Equal([14, 9, 1, 1], RequirementRules.Kinds.Select(k => c.Requirements.Values.Count(r => r.Kind == k.Kind)));
    }

    [Fact]
    public void EveryCriterionIsCoveredAndEveryRequirementIsChecked()
    {
        var c = Chain();
        Assert.All(c.Criteria.Keys, k => Assert.NotEmpty(c.TasksCovering(k)));
        Assert.All(c.Requirements.Values, r => Assert.NotEmpty(c.CriteriaChecking(r.Id!)));
    }

    [Fact]
    public void GoalsAndRequirementsComeFromSources()
    {
        var c = Chain();
        Assert.All(c.Goals.Values, g => Assert.NotEmpty(g.Sources!));
        Assert.All(c.Requirements.Values, r => Assert.NotNull(c.SourceOf(r.Sources!.Single())));
        Assert.Equal(["goal:G-2", "req:REQ-003", "req:REQ-005", "req:REQ-009", "req:REQ-016", "req:REQ-008"], c.ReferencesTo("SRC-01.02"));
        Assert.Equal(["req:CON-001"], c.ReferencesTo("SRC-02"));
        Assert.Equal("Оплата", c.SourceTitle("SRC-01.03"));
    }

    [Fact]
    public void StoryRequirementsAreWhatItsCriteriaCheck()
    {
        var c = Chain();
        Assert.Equal(["REQ-009", "REQ-016", "NFR-001", "REQ-013", "REQ-011", "REQ-023", "NFR-007"], c.RequirementsOf(c.Stories["US-08"]));
        Assert.Equal(["US-08/AC-3", "US-08/AC-4"], c.CriteriaChecking("REQ-016"));
    }

    [Fact]
    public void EveryTaskBelongsToOneStory()
    {
        var c = Chain();
        Assert.All(c.Tasks.Values, t => Assert.All(t.Covers!, k => Assert.StartsWith(t.Story + "/", k)));
        Assert.Equal(["T-09", "T-10"], c.TasksOf(c.Stories["US-08"]).Select(t => t.Id));
        Assert.Equal("US-11", c.StoryOf(c.Tasks["T-23"])!.Id);
    }

    [Fact]
    public void PriorityComesFromGoals()
    {
        var c = Chain();
        Assert.Equal(Priority.Must, c.PriorityOf(c.Stories["US-08"]));
        Assert.Equal(Priority.Should, c.PriorityOf(c.Stories["US-17"]));
        Assert.Equal(Priority.Must, c.PriorityOf(c.Tasks["T-28"]));
        Assert.Equal(Priority.Should, c.PriorityOf(c.Tasks["T-17"]));
    }

    [Fact]
    public void OpenDecisionsBlockTheirStories()
    {
        var c = Chain();
        Assert.All(c.Decisions.Values, d => Assert.True(d.IsOpen));
        Assert.Equal(["US-22"], c.WaitingFor("DEC-02"));
        Assert.Equal(["US-11"], c.WaitingFor("DEC-03"));
        Assert.Equal(["DEC-01"], c.OpenDecisions(c.DecisionsOf(c.Stories["US-04"])));
    }

    [Fact]
    public void StoriesTakeSixSteps()
    {
        var s = Chain().Schedule!;
        Assert.Equal(6, s.Steps);
        Assert.Equal([1, 1, 8, 7, 6, 1], Enumerable.Range(1, s.Steps).Select(s.Width));
    }

    [Theory]
    [InlineData("US-20", 1)]
    [InlineData("US-21", 2)]
    [InlineData("US-01", 3)]
    [InlineData("US-08", 3)]
    [InlineData("US-11", 4)]
    [InlineData("US-24", 4)]
    [InlineData("US-13", 6)]
    public void StoryStep(string story, int step) => Assert.Equal(step, Chain().Schedule!.StepOf(story));

    [Fact]
    public void ChainsOfWaiting()
    {
        var s = Chain().Schedule!;
        Assert.Equal(["US-11"], s.Before("US-12"));
        Assert.Contains("US-20", s.Upstream("US-13"));
        Assert.Contains("US-13", s.Downstream("US-08"));
        Assert.Equal(["T-01", "T-02", "T-03"], s.Ready(new HashSet<string>(), new HashSet<string>()).Select(t => t.Id));
        Assert.Equal(["T-04", "T-05"], s.Ready(new HashSet<string>(), new HashSet<string> { "US-20" }).Select(t => t.Id));
    }
}
