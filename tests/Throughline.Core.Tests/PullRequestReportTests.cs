using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>The comment on a pull request (spec: «Зміни», «Коментар у PR»).</summary>
public class PullRequestReportTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;
    private static Chain Chain() => new(Doc());

    private static HistoryStep Plan(string commit) => new(commit, Doc(), [], [], []);
    private static HistoryStep Merge(string commit, params string[] closes) => new(commit, null, closes, [], []);

    /// <summary>States before and after the merge: the base history, then the merge with what it closes.</summary>
    private static (ProjectState Before, ProjectState After) States(string[] doneBefore, params string[] closes)
    {
        List<HistoryStep> history = [Plan("a"), .. doneBefore.Select((t, i) => Merge($"d{i}", t))];
        return (ProjectState.Compute(Doc(), history, []), ProjectState.Compute(Doc(), [.. history, Merge("m", closes)], []));
    }

    private static PullRequestReport Analyze(PullRequest pr, string[] doneBefore, string[] closes, TestCoverage? tests = null, bool documentChanged = false)
    {
        var (before, after) = States(doneBefore, closes);
        return PullRequestReport.Analyze(Chain(), pr, before, after, tests, documentChanged);
    }

    [Fact]
    public void BranchNamedAfterTaskClosesIt()
    {
        var r = Analyze(new PullRequest("T-01.1-setup", []), [], []);
        Assert.Equal(["T-01.1"], r.Closes);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void ClosesLineInAnyCommitClosesTheTask()
    {
        var r = Analyze(new PullRequest("feature", ["Перший", "Другий\n\nCloses: T-01.1"]), [], ["T-01.1"]);
        Assert.Equal(["T-01.1"], r.Closes);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void UnknownTaskIsWarned()
    {
        var r = Analyze(new PullRequest("feature", ["Closes: T-99"]), [], []);
        Assert.Empty(r.Closes);
        Assert.Contains(r.Warnings, w => w.Contains("T-99") && w.Contains("немає"));
    }

    [Fact]
    public void TaskAlreadyDoneIsWarned()
    {
        var r = Analyze(new PullRequest("T-01.1-again", []), ["T-01.1"], []);
        Assert.Contains(r.Warnings, w => w.StartsWith("T-01.1 уже зроблено", StringComparison.Ordinal));
    }

    [Fact]
    public void TaskWhosePrerequisitesAreNotDoneIsWarned()
    {
        var r = Analyze(new PullRequest("US-10.1", []), ["T-01.1"], []);
        Assert.Contains(r.Warnings, w => w.StartsWith("US-10.1 чекає на T-02.2, T-03.1", StringComparison.Ordinal));
    }

    [Fact]
    public void PrerequisiteClosedByTheSamePullRequestIsNotWaitedFor()
    {
        var r = Analyze(new PullRequest("T-01.2", ["Closes: T-01.1"]), [], ["T-01.1"]);
        Assert.Equal(["T-01.1", "T-01.2"], r.Closes);
        Assert.DoesNotContain(r.Warnings, w => w.Contains("чекає"));
    }

    [Fact]
    public void TaskWithOpenDecisionCannotBeFinished()
    {
        var r = Analyze(new PullRequest("US-04.1", []), [], []);
        Assert.Contains(r.Warnings, w => w.Contains("US-04.1 не можна завершити") && w.Contains("DEC-01"));
    }

    [Fact]
    public void PullRequestThatClosesNothingAndKeepsThePlanIsWorkPastThePlan()
    {
        Assert.Contains(Analyze(new PullRequest("refactor", []), [], []).Warnings, w => w.Contains("повз план"));
        Assert.Empty(Analyze(new PullRequest("plan-change", []), [], [], documentChanged: true).Warnings);
    }

    [Fact]
    public void ChangeToCriterionOfDoneTaskMakesItSuspect()
    {
        var changed = Doc();
        changed.Stories!.Single(s => s.Id == "US-10").Acceptance!.Single(a => a.Id == "AC-1").Text += " Змінено.";
        List<HistoryStep> history = [Plan("a"), Merge("d", "US-10.1")];
        var before = ProjectState.Compute(changed, history, []);
        var after = ProjectState.Compute(changed, [.. history, new HistoryStep("m", changed, [], [], [])], []);

        var r = PullRequestReport.Analyze(new Chain(changed), new PullRequest("change", []), before, after, null, documentChanged: true);

        Assert.Contains(r.Warnings, w => w.StartsWith("Зроблена задача US-10.1 стає підозрілою: змінено US-10/AC-1", StringComparison.Ordinal));
    }

    [Fact]
    public void CriteriaWithoutTestsAreWarned()
    {
        var tests = TestCoverage.Compute(Chain(), []);
        var r = Analyze(new PullRequest("US-10.1", []), ["T-01.1", "T-01.2", "T-02.1", "T-02.2", "T-03.1"], [], tests);
        Assert.Equal(["US-10.1 закриває критерії без тестів: US-10/AC-1."], r.Warnings);
    }

    [Fact]
    public void CommentStartsWithTheMarkerAndShowsWhatThePullRequestDoes()
    {
        var head = TestData.RoomBooking();
        var (before, after) = States([], "T-01.1");
        var impact = Impact.Compare(Doc(), Doc());
        var work = PullRequestReport.Analyze(head.Chain!, new PullRequest("T-01.1", []), before, after, null, false);

        var md = PullRequestReport.ToMarkdown(head, impact, work, after, null);

        Assert.StartsWith(PullRequestReport.Marker + "\n", md.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("| Задачі PR | T-01.1 (", md);
        Assert.Contains("| Намір | документ не змінено |", md);
        Assert.Contains("<summary>Стан робіт після злиття</summary>", md);
        Assert.DoesNotContain("## Стан робіт", md);
    }

    [Fact]
    public void BrokenDocumentShowsOnlyItsErrors()
    {
        var broken = TestData.Load("format: throughline/1\nvision: { product: X, roles: [] }\nstories: []\n");
        var md = PullRequestReport.ToMarkdown(broken, null, null, null, null);
        Assert.Contains("Документ зламано", md);
        Assert.DoesNotContain("<details>", md);
    }

    [Fact]
    public void LongCommentIsCutBelowTheLimit()
    {
        var head = TestData.RoomBooking();
        var huge = Doc();
        foreach (var a in huge.Stories!.SelectMany(s => s.Acceptance!)) a.Text += new string('ж', 3000);
        var impact = Impact.Compare(Doc(), huge);
        var md = PullRequestReport.ToMarkdown(head, impact, null, null, null);
        Assert.True(md.Length <= PullRequestReport.MaxLength, $"{md.Length}");
        Assert.Contains("звіт обрізано", md);
    }
}
