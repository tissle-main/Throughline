using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>The project as the client sees it.</summary>
public class ClientBriefTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private static ProjectState State(ThroughlineDocument doc, string[] done, params string[] branches) =>
        ProjectState.Compute(doc, [new HistoryStep("a", doc, [], [], []), .. done.Select((t, i) => new HistoryStep($"m{i}", null, [t], [], [], t))], branches);

    [Fact]
    public void EveryOpenDecisionIsAQuestionMostHeldFirst()
    {
        var chain = new Chain(Doc());
        var brief = ClientBrief.Compute(chain);
        Assert.Equal(chain.Decisions.Values.Count(d => d.IsOpen), brief.Questions.Count);
        Assert.Equal(brief.Questions.Select(q => q.Held).OrderDescending(), brief.Questions.Select(q => q.Held));
        var held = Overview.Compute(chain).Blockers.Single(b => b.Decision == "DEC-02").Held;
        Assert.Equal(held, brief.Questions.Single(q => q.Decision == "DEC-02").Held);
        Assert.Empty(brief.Agreed);
    }

    [Fact]
    public void WithoutEscalationTheProductOwnerIsAskedFirst()
    {
        var doc = Doc();
        foreach (var d in doc.Decisions!) d.EscalateTo = null;
        var chain = new Chain(doc);
        var brief = ClientBrief.Compute(chain);
        Assert.Equal(chain.Document.Vision!.Owner, brief.Person);
        Assert.Equal(brief.Person, brief.People[0]);
        Assert.Contains("Технічний лідер", brief.People);
        Assert.All(brief.For(brief.Person), q => Assert.Equal(brief.Person, chain.Decisions[q.Decision].Owner));
    }

    [Fact]
    public void WhoeverDecidesEscalationsIsAskedFirstAndSeesThoseQuestions()
    {
        var doc = Doc();
        foreach (var d in doc.Decisions!) d.EscalateTo = null;
        doc.Decisions!.Single(d => d.Id == "DEC-03").EscalateTo = "Замовник";
        var brief = ClientBrief.Compute(new Chain(doc));
        Assert.Equal("Замовник", brief.Person);
        Assert.Equal("Замовник", brief.People[0]);
        Assert.Equal(["DEC-03"], brief.For("Замовник").Select(q => q.Decision));
        Assert.Equal(["Технічний лідер", "Замовник"], brief.Questions.Single(q => q.Decision == "DEC-03").People);
    }

    [Fact]
    public void MadeDecisionsAreAgreedUnlessSuperseded()
    {
        var doc = Doc();
        Assert.True(DocumentEdits.Decide(doc, "DEC-01", "Так", null, null));
        Assert.True(DocumentEdits.Decide(doc, "DEC-04", "Так", null, null));
        doc.Decisions!.Add(new Decision { Id = "DEC-99", Question = "Інакше?", Supersedes = "DEC-04" });
        var brief = ClientBrief.Compute(new Chain(doc));
        Assert.Equal(["DEC-01"], brief.Agreed);
        Assert.DoesNotContain(brief.Questions, q => q.Decision is "DEC-01" or "DEC-04");
        Assert.Contains(brief.Questions, q => q.Decision == "DEC-99");
    }

    [Fact]
    public void GoalStageFollowsTheWork()
    {
        var doc = Doc();
        var chain = new Chain(doc);
        var before = ClientBrief.Compute(chain);
        Assert.Equal(chain.Document.Vision!.Goals!.Select(g => g.Id), before.Goals.Select(g => g.Goal));
        Assert.All(before.Goals, g => Assert.Equal(g.Waiting.Count > 0 ? GoalStage.Waiting : GoalStage.NotStarted, g.Stage));

        var goal = before.Goals.First(g => g.Tasks > 0);
        var stories = chain.StoriesOfGoal(goal.Goal);
        var tasks = chain.Tasks.Values.Where(t => chain.StoriesOf(t).Any(stories.Contains)).Select(t => t.Id!).ToArray();
        Assert.Equal(GoalStage.InProgress, ClientBrief.Compute(chain, State(doc, [tasks[0]])).Goals.Single(g => g.Goal == goal.Goal).Stage);
        Assert.Equal(GoalStage.Done, ClientBrief.Compute(chain, State(doc, tasks)).Goals.Single(g => g.Goal == goal.Goal).Stage);
    }
}
