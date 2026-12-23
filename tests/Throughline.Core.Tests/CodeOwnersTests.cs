using Throughline.Core;

namespace Throughline.Core.Tests;

public class CodeOwnersTests
{
    private static ThroughlineDocument Doc(params Person[] team)
    {
        var doc = TestData.RoomBooking().Document!;
        doc.Team = [.. team];
        return doc;
    }

    private static readonly Person Po = new() { Name = "Марія", Github = "maria-po", Roles = ["Власник продукту"] };
    private static readonly Person Lead = new() { Name = "Тарас", Github = "taras-tl", Roles = ["Технічний лідер"] };

    [Fact]
    public void VisionOwnerKeepsTheFolderDecisionOwnersTheDecisionsAndTasksNeedNobody()
    {
        var r = CodeOwners.Build(Doc(Po, Lead), ".throughline", folder: true);
        Assert.Empty(r.Gaps);
        Assert.Equal(
        [
            "/.throughline/ @maria-po",
            "/.throughline/decisions.thrln @maria-po @taras-tl",
            "/.throughline/stories/US-20.thrln @taras-tl",
            "/.throughline/stories/US-21.thrln @taras-tl",
            "/.throughline/stories/US-24.thrln @taras-tl",
            "/.throughline/tasks/",
        ], r.Rules.Select(x => string.Join(' ', [x.Pattern, .. x.Owners])));
    }

    [Fact]
    public void StoryWithItsOwnOwnerGetsItsOwnLine()
    {
        var doc = Doc(Po, Lead, new Person { Name = "Ігор", Github = "ihor-ba", Roles = ["Аналітик"] });
        doc.Stories!.Single(s => s.Id == "US-08").Owner = "Аналітик";
        var r = CodeOwners.Build(doc, "docs/plan", folder: true);
        Assert.Contains(r.Rules, x => x.Pattern == "/docs/plan/stories/US-08.thrln" && x.Owners.SequenceEqual(["@ihor-ba"]));
    }

    [Fact]
    public void PostWithoutLoginsKeepsTheFolderOwnerAndIsReported()
    {
        var r = CodeOwners.Build(Doc(Po, new Person { Name = "Тарас", Roles = ["Технічний лідер"] }), ".throughline", folder: true);
        Assert.Equal(["/.throughline/", "/.throughline/tasks/"], r.Rules.Select(x => x.Pattern));
        Assert.Contains(r.Gaps, g => g.Contains("Технічний лідер"));

        var none = CodeOwners.Build(Doc(), ".throughline", folder: true);
        Assert.Empty(none.Rules);
        Assert.Single(none.Gaps);
    }

    [Fact]
    public void OneFileDocumentBelongsToTheVisionOwner()
    {
        var r = CodeOwners.Build(Doc(Po), "plan.thrln", folder: false);
        Assert.Equal("/plan.thrln", Assert.Single(r.Rules).Pattern);
    }

    [Fact]
    public void BlockReplacesItselfAndKeepsTheTeamsOwnLines()
    {
        var block = CodeOwners.Block(CodeOwners.Build(Doc(Po), ".throughline", folder: true), ".throughline");
        var first = CodeOwners.Merge("* @lead\n", block);
        Assert.StartsWith("* @lead\n\n# >>> throughline", first);
        Assert.EndsWith("# <<< throughline\n", first);
        Assert.Equal(first, CodeOwners.Merge(first, block));

        var changed = CodeOwners.Block(CodeOwners.Build(Doc(Po, Lead), ".throughline", folder: true), ".throughline");
        var second = CodeOwners.Merge(first + "/docs/ @writer\n", changed);
        Assert.Contains("@taras-tl", second);
        Assert.EndsWith("/docs/ @writer\n", second);
        Assert.Equal(1, second.Split('\n').Count(l => l.StartsWith(CodeOwners.Begin, StringComparison.Ordinal)));
    }
}
