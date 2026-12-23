using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>Impact of a change between two versions of a document (spec: «Зміни»).</summary>
public class ImpactTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    [Fact]
    public void SameDocumentChangesNothing()
    {
        var r = Impact.Compare(Doc(), Doc());
        Assert.True(r.IsEmpty);
        Assert.Contains("не змінено", Impact.ToMarkdown(r));
    }

    [Fact]
    public void ChangedCriterionTouchesItsStoryAndTheTasksThatCoverIt()
    {
        var after = Doc();
        var story = after.Stories!.Single(s => s.Id == "US-08");
        story.Acceptance!.Single(a => a.Id == "AC-2").Text += " Уточнено.";

        var r = Impact.Compare(Doc(), after);
        var c = Assert.Single(r.Intent);
        Assert.Equal("ac:US-08/AC-2", c.Key);
        Assert.Equal(ChangeKind.Changed, c.Kind);
        Assert.Equal(["US-08"], r.Stories);
        Assert.Equal(new Chain(after).TasksCovering("US-08/AC-2").Select(t => t.Id!).Order(StringComparer.Ordinal), r.Tasks);
        Assert.Equal([story.Owner ?? after.Vision!.Owner!], r.Approvers);
        Assert.False(r.Strict);
    }

    [Fact]
    public void ChangedRequirementTouchesTheCriteriaThatCheckItAndTheTasksThatServeIt()
    {
        var before = Doc();
        var after = Doc();
        after.Requirements!.Single(r => r.Id == "REQ-016").Text += " Уточнено.";

        var r = Impact.Compare(before, after);
        Assert.Equal(["req:REQ-016"], r.Intent.Select(c => c.Key));
        var chain = new Chain(before);
        var stories = chain.CriteriaChecking("REQ-016").Select(c => c[..c.IndexOf('/')]).Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(stories, r.Stories);
        foreach (var c in chain.CriteriaChecking("REQ-016"))
            foreach (var t in chain.TasksCovering(c)) Assert.Contains(t.Id!, r.Tasks);
    }

    [Fact]
    public void QualityRequirementNeedsTheVisionOwner()
    {
        var after = Doc();
        after.Requirements!.Single(r => r.Id == "NFR-001").Target = "інша ціль";
        var r = Impact.Compare(Doc(), after);
        Assert.True(r.Strict);
        Assert.Contains(after.Vision!.Owner ?? "Власник бачення", r.Approvers);
    }

    [Fact]
    public void TaskChangesNeedNoOwner()
    {
        var after = Doc();
        after.Tasks![0].Steps = ["Інший план"];
        var r = Impact.Compare(Doc(), after);
        Assert.Empty(r.Intent);
        Assert.Single(r.Work);
        Assert.Empty(r.Approvers);
        Assert.Contains("Намір не змінено", Impact.ToMarkdown(r));
    }

    [Fact]
    public void AddedAndRemovedStories()
    {
        var after = Doc();
        var removed = after.Stories![0];
        after.Stories.RemoveAt(0);
        after.Stories.Add(new Story { Id = "US-99", Title = "Нова", As = removed.As, Want = "щось нове", Acceptance = [new() { Id = "AC-1", Text = "Готово" }] });

        var r = Impact.Compare(Doc(), after);
        Assert.Contains(r.Intent, c => c is { Key: "story:US-99", Kind: ChangeKind.Added });
        Assert.Contains(r.Intent, c => c is { Key: "ac:US-99/AC-1", Kind: ChangeKind.Added });
        Assert.Contains(r.Intent, c => c.Key == $"story:{removed.Id}" && c.Kind == ChangeKind.Removed);
        Assert.Contains(removed.Id!, r.Stories);
    }

    [Fact]
    public void ChangedDecisionTouchesOnlyTheWorkOfItsCriteria()
    {
        var before = Doc();
        var after = Doc();
        var dec = after.Decisions!.Single(x => x.Id == "DEC-02");
        dec.Choice = "Ні: кожен лист рівно один раз";
        dec.Rationale = "Так простіше";

        var r = Impact.Compare(before, after);
        Assert.Equal(["dec:DEC-02"], r.Intent.Select(c => c.Key));
        // Only the criterion that depends on the decision and the task that makes it true, not the whole story.
        Assert.Equal(["US-22"], r.Stories);
        Assert.Equal(["T-15"], r.Tasks);
        Assert.Contains(dec.Owner!, r.Approvers);
        Assert.Equal(["DEC-02"], r.AnsweredAlone);
        Assert.Contains("Рішення DEC-02 ухвалено, а жоден критерій", Impact.ToMarkdown(r));

        // The answer comes with the criterion it decides: no warning.
        after.Stories!.Single(x => x.Id == "US-22").Acceptance!.Single(a => a.Id == "AC-3").Text = "Кожен лист надсилається рівно один раз, навіть на кількох екземплярах сервера.";
        Assert.Empty(Impact.Compare(before, after).AnsweredAlone);
    }
}
