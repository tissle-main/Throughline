using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>State of the work from the history of git (spec: «Стан»).</summary>
public class ProjectStateTests
{
    private static ThroughlineDocument Doc() => TestData.RoomBooking().Document!;

    private static HistoryStep Change(string commit, ThroughlineDocument doc, params string[] editorial) => new(commit, doc, [], [], editorial);
    private static HistoryStep Merge(string commit, string branch, params string[] closes) => new(commit, null, closes, [], [], branch);
    private static HistoryStep Review(string commit, string task) => new(commit, null, [], [task], []);

    private static ThroughlineDocument WithCriterionChanged(string key, string suffix = " Змінено.")
    {
        var doc = Doc();
        var (story, id) = (key[..key.IndexOf('/')], key[(key.IndexOf('/') + 1)..]);
        doc.Stories!.Single(s => s.Id == story).Acceptance!.Single(a => a.Id == id).Text += suffix;
        return doc;
    }

    [Fact]
    public void MergedTaskIsDoneBranchIsInProgress()
    {
        var s = ProjectState.Compute(Doc(), [Change("a", Doc()), Merge("b", "T-01.1-setup", "T-01.1")], ["origin/T-01.2-config"]);
        Assert.Equal(TaskState.Done, s.Tasks["T-01.1"].State);
        Assert.Equal("b", s.Tasks["T-01.1"].Commit);
        Assert.Equal(TaskState.InProgress, s.Tasks["T-01.2"].State);
        Assert.Equal(TaskState.NotStarted, s.Tasks["US-08.1"].State);
        Assert.DoesNotContain("T-01.1", s.Ready);
        Assert.DoesNotContain("T-01.2", s.Ready);
    }

    [Fact]
    public void CriterionIsDoneWhenEveryTaskThatCoversItIsDone()
    {
        var chain = new Chain(Doc());
        var (key, tasks) = chain.Criteria.Keys.Select(k => (k, chain.TasksCovering(k).Select(t => t.Id!).ToList())).First(x => x.Item2.Count == 1);
        var s = ProjectState.Compute(Doc(), [Change("a", Doc()), Merge("b", $"{tasks[0]}-x", tasks[0])], []);
        Assert.True(s.Criteria[key].Done);
        Assert.Empty(s.Criteria[key].Waiting);
    }

    [Fact]
    public void ChangedCriterionMakesFinishedWorkSuspectUntilReviewed()
    {
        var after = WithCriterionChanged("US-08/AC-1");
        List<HistoryStep> history = [Change("a", Doc()), Merge("b", "US-08.1-create", "US-08.1"), Change("c", after)];

        var s = ProjectState.Compute(after, history, []);
        var link = Assert.Single(s.Suspect);
        Assert.Equal(new SuspectLink("US-08.1", "ac:US-08/AC-1", "c"), link);
        Assert.False(s.Criteria["US-08/AC-1"].Done);
        Assert.Contains("Підозрілі", s.ToMarkdown(new Chain(after)));

        history.Add(Review("d", "US-08.1"));
        Assert.Empty(ProjectState.Compute(after, history, []).Suspect);
    }

    [Fact]
    public void ReworkSettlesTheDoubt()
    {
        var after = WithCriterionChanged("US-08/AC-1");
        after.Tasks!.Add(new WorkTask { Id = "US-08.9", Title = "Переробка", Covers = ["US-08/AC-1"] });
        var s = ProjectState.Compute(after, [Change("a", Doc()), Merge("b", "US-08.1-create", "US-08.1"), Change("c", after), Merge("d", "US-08.9-rework", "US-08.9")], []);
        Assert.Empty(s.Suspect);
    }

    [Fact]
    public void EditorialChangeAndChangeBeforeTheWorkAreNotSuspect()
    {
        var after = WithCriterionChanged("US-08/AC-1", " (кома)");
        Assert.Empty(ProjectState.Compute(after, [Change("a", Doc()), Merge("b", "US-08.1-create", "US-08.1"), Change("c", after, "US-08/AC-1")], []).Suspect);
        Assert.Empty(ProjectState.Compute(after, [Change("a", Doc()), Change("c", after), Merge("b", "US-08.1-create", "US-08.1")], []).Suspect);
    }

    [Fact]
    public void ReplacedDecisionMakesTheWorkThatWaitedForItSuspect()
    {
        var after = Doc();
        after.Decisions!.Add(new Decision { Id = "DEC-20", Question = "Дублі?", Supersedes = "DEC-02" });
        var waiting = new Chain(Doc()).WaitingFor("DEC-02").First(w => new Chain(Doc()).Tasks.ContainsKey(w));
        var s = ProjectState.Compute(after, [Change("a", Doc()), Merge("b", $"{waiting}-x", waiting), Change("c", after)], []);
        Assert.Contains(new SuspectLink(waiting, "dec:DEC-02", "c"), s.Suspect);
    }

    [Fact]
    public void DriftIsAMergeWithoutTaskOrAnUnknownTask()
    {
        var s = ProjectState.Compute(Doc(), [Change("a", Doc()), Merge("b", "docs"), new("c", null, ["T-999"], [], [])], []);
        Assert.Equal(2, s.Drift.Count);
        Assert.Contains(s.Drift, d => d.Contains("docs"));
        Assert.Contains(s.Drift, d => d.Contains("T-999"));
    }

    [Theory]
    [InlineData("T-12-overlap", "T-12", true)]
    [InlineData("origin/T-12", "T-12", true)]
    [InlineData("T-120-x", "T-12", false)]
    [InlineData("US-08.1-create", "US-08.1", true)]
    public void BranchIsNamedByTheTask(string branch, string task, bool expected) => Assert.Equal(expected, ProjectState.BranchOf(branch, task));

    [Fact]
    public void LinesOfACommitMessage()
    {
        Assert.Equal(["T-1", "T-2"], ProjectState.Trailer("Заголовок\n\nCloses: T-1, T-2\nReviewed: T-3", "Closes"));
        Assert.Equal("US-08.1-create", ProjectState.MergedBranch("Merge pull request #8 from owner/US-08.1-create\n\nНазва"));
        Assert.Null(ProjectState.MergedBranch("Звичайний коміт"));
    }

    [Fact]
    public void StateFileReadsBack()
    {
        var after = WithCriterionChanged("US-08/AC-1");
        var s = ProjectState.Compute(after, [Change("a", Doc()), Merge("b", "US-08.1-create", "US-08.1"), Change("c", after)], ["T-01.1-x"]);
        var json = System.Text.Json.JsonSerializer.Serialize(s, DocumentJson.WriteOptions);
        var back = System.Text.Json.JsonSerializer.Deserialize<ProjectState>(json, DocumentJson.Options)!;
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(back, DocumentJson.WriteOptions), json);
        Assert.Equal(TaskState.Done, back.Tasks["US-08.1"].State);
        Assert.Single(back.Suspect);
    }

    [Fact]
    public void AgentContextShowsStateAndDoubts()
    {
        var after = WithCriterionChanged("US-08/AC-1");
        var s = ProjectState.Compute(after, [Change("a", Doc()), Merge("b", "US-08.1-create", "US-08.1"), Change("c", after)], []);
        var text = AgentContext.ForTask(new Chain(after), "US-08.1", s)!;
        Assert.Contains("Стан: зроблено", text);
        Assert.Contains("Reviewed: US-08.1", text);
        Assert.Contains("Можна починати", AgentContext.Ready(new Chain(after), s));
    }
}
