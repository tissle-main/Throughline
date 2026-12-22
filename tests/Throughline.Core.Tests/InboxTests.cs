using Throughline.Core;

namespace Throughline.Core.Tests;

public class InboxTests
{
    private static Chain Sample() => TestData.RoomBooking().Chain!;

    private static Person Of(Chain chain, string name) => chain.Document.Team!.Single(p => p.Name == name);

    [Fact]
    public void OwnerAnswersTheirDecisionsMostHeldFirst()
    {
        var chain = Sample();
        var box = Inbox.For(chain, Of(chain, "Марія Савчук"));
        Assert.True(box.Owns);
        Assert.False(box.OnlyEscalations);
        Assert.Equal(["DEC-01", "DEC-02", "DEC-04", "DEC-05"], box.Decisions.Select(d => d.Decision).Order(StringComparer.Ordinal));
        Assert.All(box.Decisions, d => Assert.False(d.Escalated));
        Assert.Equal(box.Decisions.OrderByDescending(d => d.Held).Select(d => d.Held), box.Decisions.Select(d => d.Held));

        var lead = Inbox.For(chain, Of(chain, "Тарас Гнатюк"));
        Assert.Equal(["DEC-03"], lead.Decisions.Select(d => d.Decision));
    }

    [Fact]
    public void ClientDecidesOnlyEscalations()
    {
        var chain = Sample();
        var box = Inbox.For(chain, Of(chain, "Оксана Литвин"));
        Assert.False(box.Owns);
        Assert.True(box.OnlyEscalations);
        Assert.Equal(["DEC-01", "DEC-02"], box.Decisions.Select(d => d.Decision).Order(StringComparer.Ordinal));
        Assert.All(box.Decisions, d => Assert.True(d.Escalated));
    }

    [Fact]
    public void AnsweredDecisionsAndOtherPostsAreNotAsked()
    {
        var chain = Sample();
        var doc = chain.Document;
        doc.Decisions!.Single(d => d.Id == "DEC-01").Choice = "Посилання в листі";
        var box = Inbox.For(new Chain(doc), Of(chain, "Марія Савчук"));
        Assert.DoesNotContain(box.Decisions, d => d.Decision == "DEC-01");

        var dev = Inbox.For(new Chain(doc), new Person { Name = "Розробниця", Roles = ["Розробник"] });
        Assert.Equal(0, dev.Count);
        Assert.False(dev.Owns);
        Assert.False(dev.OnlyEscalations);
    }

    [Fact]
    public void SuspectLinksGoToTheOwnerOfTheStory()
    {
        var chain = Sample();
        var task = chain.Document.Tasks!.First(t => t.Covers is { Count: > 0 });
        var story = chain.StoriesOf(task).First();
        var state = new ProjectState
        {
            Tasks = [], Criteria = [], Stories = [], Ready = [], Drift = [],
            Suspect = [new(task.Id!, $"ac:{task.Covers![0]}", "abc1234")],
        };
        var owner = story.Owner ?? chain.Document.Vision!.Owner!;
        var person = chain.Document.Team!.First(p => p.Roles!.Contains(owner));
        var box = Inbox.For(chain, person, state);
        Assert.Equal(new InboxSuspect(story.Id!, task.Id!, $"ac:{task.Covers[0]}"), Assert.Single(box.Suspect));
        Assert.Empty(Inbox.For(chain, new Person { Name = "Х", Roles = ["Розробник"] }, state).Suspect);
    }

    [Fact]
    public void PersonIsFoundByTheirGitHubLogin()
    {
        var doc = new ThroughlineDocument { Team = [new() { Name = "Марія", Github = "Maria-PO", Roles = ["Власник продукту"] }] };
        Assert.Equal("Марія", Inbox.Find(doc, "maria-po")?.Name);
        Assert.Null(Inbox.Find(doc, "someone"));
        Assert.Null(Inbox.Find(doc, null));
    }
}
