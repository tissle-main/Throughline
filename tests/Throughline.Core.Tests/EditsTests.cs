using Throughline.Core;

namespace Throughline.Core.Tests;

public class EditsTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private static void Clean(ThroughlineDocument doc)
    {
        var r = DocumentLoader.FromJson(DocumentJson.Write(doc));
        Assert.Empty(r.Diagnostics.Items);
    }

    private static Story Story(ThroughlineDocument doc, string id) => doc.Stories!.Single(s => s.Id == id);
    private static WorkTask Task(ThroughlineDocument doc, string id) => doc.Tasks!.Single(t => t.Id == id);

    [Fact]
    public void RenamingARequirementRenamesChecksAndServingTasks()
    {
        var doc = Doc();
        DocumentEdits.RenameRequirement(doc, "NFR-001", "NFR-100");
        Clean(doc);
        Assert.Contains("NFR-100", Story(doc, "US-08").Acceptance!.Single(a => a.Id == "AC-4").Checks!);
        Assert.Contains("NFR-100", Task(doc, "D-3.1").Requirements!);
    }

    [Fact]
    public void RenamingAGoalRenamesStoriesAndRequirements()
    {
        var doc = Doc();
        DocumentEdits.RenameGoal(doc, "G-2", "G-20");
        Clean(doc);
        Assert.Equal(["G-20"], Story(doc, "US-08").Goals);
        Assert.Contains("G-20", doc.Requirements!.Single(r => r.Id == "REQ-016").Goals!);
    }

    [Fact]
    public void RenamingARoleRenamesStories()
    {
        var doc = Doc();
        DocumentEdits.RenameRole(doc, "user", "employee");
        Clean(doc);
        Assert.Equal("employee", Story(doc, "US-08").As);
    }

    [Fact]
    public void RenamingADecisionRenamesStoriesAndTasks()
    {
        var doc = Doc();
        DocumentEdits.RenameDecision(doc, "DEC-02", "DEC-20");
        Clean(doc);
        Assert.Equal(["DEC-20"], Task(doc, "US-08.2").Decisions);
        Assert.Equal(["DEC-20"], Task(doc, "D-1.3").Decisions);
    }

    [Fact]
    public void RenamingADecisionRenamesTheDecisionThatReplacesIt()
    {
        var doc = Doc();
        doc.Decisions!.Add(new Decision { Id = "DEC-09", Question = "Нове питання", Supersedes = "DEC-02" });
        DocumentEdits.RenameDecision(doc, "DEC-02", "DEC-20");
        Assert.Equal("DEC-20", doc.Decisions.Single(x => x.Id == "DEC-09").Supersedes);
    }

    [Fact]
    public void RenamingADodItemRenamesTasks()
    {
        var doc = Doc();
        DocumentEdits.RenameDod(doc, "DOD-2", "DOD-CI");
        Clean(doc);
        Assert.Equal(["DOD-CI"], Task(doc, "T-01.2").Dod);
    }

    [Fact]
    public void RenamingAStoryRenamesCoversOfItsCriteria()
    {
        var doc = Doc();
        DocumentEdits.RenameStory(doc, "US-14", "US-40");
        Clean(doc);
        Assert.Contains("US-40/AC-1", Task(doc, "US-09.1").Covers!);
        Assert.DoesNotContain(doc.Tasks!.SelectMany(t => t.Covers ?? []), c => c.StartsWith("US-14/", StringComparison.Ordinal));
    }

    [Fact]
    public void RenamingACriterionRenamesItsCovers()
    {
        var doc = Doc();
        DocumentEdits.RenameCriterion(doc, Story(doc, "US-08"), "AC-3", "AC-30");
        Clean(doc);
        Assert.Contains("US-08/AC-30", Task(doc, "US-08.1").Covers!);
    }

    [Fact]
    public void RenamingATaskRenamesWhoWaitsForIt()
    {
        var doc = Doc();
        DocumentEdits.RenameTask(doc, "US-08.1", "T-80");
        Clean(doc);
        Assert.Equal(["T-80"], Task(doc, "US-08.2").After);
    }

    [Fact]
    public void NextIdSkipsTakenIds()
    {
        Assert.Equal("REQ-002", DocumentEdits.NextId(["REQ-001", "REQ-003"], "REQ-"));
        Assert.Equal("G-1", DocumentEdits.NextId([], "G-", 1));
    }

    [Fact]
    public void DecidingAnOpenDecisionRecordsChoiceAndWhy()
    {
        var doc = Doc();
        Assert.True(DocumentEdits.Decide(doc, "DEC-02", " Так ", "Бо так простіше. ", ""));
        Clean(doc);
        var d = doc.Decisions!.Single(x => x.Id == "DEC-02");
        Assert.Equal("Так", d.Choice);
        Assert.Equal("Бо так простіше.", d.Rationale);
        Assert.Null(d.Consequences);
    }

    [Fact]
    public void DecidedDecisionIsNotChangedAgain()
    {
        var doc = Doc();
        DocumentEdits.Decide(doc, "DEC-02", "Так", null, null);
        Assert.False(DocumentEdits.Decide(doc, "DEC-02", "Ні", null, null));
        Assert.False(DocumentEdits.Decide(doc, "DEC-404", "Так", null, null));
        Assert.Equal("Так", doc.Decisions!.Single(x => x.Id == "DEC-02").Choice);
    }

    [Fact]
    public void DecidingOnACopyLeavesTheDocumentAndShowsWhoIsTouched()
    {
        var doc = Doc();
        var copy = DocumentJson.Copy(doc);
        DocumentEdits.Decide(copy, "DEC-02", "Так", null, null);
        Assert.True(doc.Decisions!.Single(x => x.Id == "DEC-02").IsOpen);
        var impact = Impact.Compare(doc, copy);
        Assert.Contains(impact.Intent, c => c.Key == "dec:DEC-02");
        Assert.Contains("US-08.2", impact.Tasks);
        Assert.Contains(doc.Decisions!.Single(x => x.Id == "DEC-02").Owner!, impact.Approvers);
    }
}
