using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>Context of one task for a person or a coding agent (served by the MCP server).</summary>
public class AgentContextTests
{
    private static Chain Chain() => TestData.RoomBooking().Chain!;

    [Fact]
    public void TaskContextHasWhyDoneAndRules()
    {
        var chain = Chain();
        var task = chain.Tasks["T-15"];
        var text = AgentContext.ForTask(chain, "T-15")!;

        foreach (var c in task.Covers!) Assert.Contains(c, text);
        foreach (var x in chain.Document.Conventions!) Assert.Contains(x.Text!, text);
        foreach (var x in chain.Document.DefinitionOfDone!) Assert.Contains(x.Text!, text);
        Assert.Contains("DEC-02", text);
        Assert.Contains("ВІДКРИТЕ", text);
        Assert.Contains("Closes: T-15", text);
    }

    [Fact]
    public void ReplacedDecisionShowsTheOneInForce()
    {
        var doc = TestData.RoomBooking().Document!;
        doc.Decisions!.Add(new Decision { Id = "DEC-20", Question = "Дублі листів?", Choice = "Ні", Rationale = "Плутає учасників", Supersedes = "DEC-02" });
        var text = AgentContext.ForTask(new Chain(doc), "T-15")!;
        Assert.Contains("DEC-20", text);
        Assert.Contains("замінює DEC-02", text);
        Assert.Contains("Плутає учасників", text);
    }

    [Fact]
    public void UnknownTaskHasNoContext() => Assert.Null(AgentContext.ForTask(Chain(), "T-404"));

    [Fact]
    public void ReadyTasksAreThoseOfTheFirstStepWithoutOpenDecisions()
    {
        var chain = Chain();
        var text = AgentContext.Ready(chain);
        foreach (var t in chain.Schedule!.Ready(new HashSet<string>(), new HashSet<string>())) Assert.Contains(t.Id!, text);
    }

    [Fact]
    public void CleanDocumentHasNoProblems() =>
        Assert.Contains("жодної помилки", AgentContext.Problems(TestData.RoomBooking().Diagnostics));

    [Fact]
    public void TaskContextNamesWhomToAsk()
    {
        var doc = TestData.RoomBooking().Document!;
        doc.Team!.Single(p => p.Name == "Марія Савчук").Github = "maria-po";
        var text = AgentContext.ForTask(new Chain(doc), "T-15")!;
        Assert.Contains("## Кого питати", text);
        Assert.Contains("- Власник продукту (@maria-po) — що означає US-22 і її критерії; відкрите рішення DEC-02.", text);
        Assert.Contains("- Замовник (Оксана Литвин) — DEC-02, якщо власники не згодні.", text);
        Assert.Contains("доки не вирішить Власник продукту (@maria-po)", text);

        doc.Team = null;
        var bare = AgentContext.ForTask(new Chain(doc), "T-15")!;
        Assert.Contains("- Власник продукту — що означає US-22", bare);
        Assert.Contains("Команду (team) не описано", bare);
    }
}
