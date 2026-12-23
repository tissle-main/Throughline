using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>One test per rule of spec/SPEC.md, «Перевірка».</summary>
public class RulesTests
{
    private const string Vision = """
        format: throughline/1
        sources: [{ id: SRC-1, title: Бриф }]
        vision:
          product: Test
          roles: [{ id: user, name: Користувач }]
          goals: [{ id: G-1, text: Ціль, priority: must, sources: [SRC-1] }]
        """;

    private const string Story = """
        stories:
          - id: US-1
            title: Історія
            as: user
            want: щось
            goals: [G-1]
            acceptance: [{ id: AC-1, text: Готово }]
        """;

    private const string Task = """
        tasks:
          - { id: T-1, title: Задача, covers: [US-1/AC-1] }
        """;

    private static LoadResult Load(params string[] parts) => TestData.Load(string.Join("\n", parts));

    private static IEnumerable<string> Errors(LoadResult r) => r.Diagnostics.Errors.Select(e => e.Code);
    private static IEnumerable<string> Warnings(LoadResult r) => r.Diagnostics.Warnings.Select(e => e.Code);

    [Fact]
    public void MinimalChainIsClean()
    {
        var r = Load(Vision, Story, Task);
        Assert.True(r.Success);
        Assert.Empty(r.Diagnostics.Items);
    }

    [Fact]
    public void OldFormatIsRejected()
    {
        var r = Load(Vision.Replace("throughline/1", "taskgraph/2"), Story, Task);
        Assert.Contains("format", Errors(r));
    }

    [Fact]
    public void UnknownFieldsSuchAsStatusAreRejected()
    {
        var r = Load(Vision, Story, Task.Replace("covers:", "status: done, covers:"));
        Assert.Contains("syntax", Errors(r));
    }

    [Fact]
    public void VisionNeedsARole()
    {
        var r = Load("format: throughline/1\nvision: { product: Test, roles: [] }", "stories: []");
        Assert.Contains("required", Errors(r));
    }

    [Fact]
    public void StoryNeedsACriterion()
    {
        var r = Load(Vision, Story.Replace("acceptance: [{ id: AC-1, text: Готово }]", "acceptance: []"));
        Assert.Contains("required", Errors(r));
    }

    [Fact]
    public void StoryRoleMustBeDeclared()
    {
        var r = Load(Vision, Story.Replace("as: user", "as: admin"), Task);
        Assert.Contains("unknown-role", Errors(r));
    }

    [Fact]
    public void GoalsMustBeDeclared()
    {
        Assert.Contains("unknown-goal", Errors(Load(Vision, Story.Replace("[G-1]", "[G-9]"), Task)));
        Assert.Contains("unknown-goal", Errors(Load(Vision, "scope: { later: [G-9] }", Story, Task)));
    }

    [Fact]
    public void BadAndDuplicateIds()
    {
        Assert.Contains("bad-id", Errors(Load(Vision, Story.Replace("id: US-1", "id: US 1"), Task)));
        Assert.Contains("duplicate-id", Errors(Load(Vision, Story, Task.Replace("T-1", "US-1"))));
    }

    [Fact]
    public void RequirementPrefixFollowsKind()
    {
        var r = Load(Vision, """
            requirements:
              - { id: REQ-1, kind: quality, title: Q, text: Q, target: 1 с, sources: [SRC-1] }
            """, Story, Task);
        Assert.Contains("id-prefix", Errors(r));
    }

    [Fact]
    public void TargetBelongsToQualityOnly()
    {
        var r = Load(Vision, """
            requirements:
              - { id: REQ-1, kind: functional, title: F, text: F, target: 1 с, sources: [SRC-1] }
              - { id: NFR-1, kind: quality, title: Q, text: Q, sources: [SRC-1] }
            """, Story, Task);
        Assert.Contains("requirement-field", Errors(r));
        Assert.Contains("required", Errors(r));
    }

    [Fact]
    public void UnknownKindAndPriority()
    {
        var r = Load(Vision, """
            requirements:
              - { id: REQ-1, kind: user, title: F, text: F, sources: [SRC-1] }
              - { id: REQ-2, kind: functional, title: F, text: F, sources: [SRC-1], priority: high }
            """, Story, Task);
        Assert.Contains("bad-kind", Errors(r));
        Assert.Contains("bad-value", Errors(r));
    }

    [Fact]
    public void ReferencesMustExist()
    {
        Assert.Contains("unknown-requirement", Errors(Load(Vision, Story.Replace("text: Готово }", "text: Готово, checks: [REQ-9] }"), Task)));
        Assert.Contains("unknown-acceptance", Errors(Load(Vision, Story, Task.Replace("US-1/AC-1", "US-1/AC-9"))));
        Assert.Contains("unknown-acceptance", Errors(Load(Vision, Story, Task.Replace("US-1/AC-1", "AC-1"))));
        Assert.Contains("unknown-decision", Errors(Load(Vision, Story.Replace("goals: [G-1]", "goals: [G-1]\n    decisions: [DEC-9]"), Task)));
        Assert.Contains("unknown-source", Errors(Load(Vision.Replace("sources: [SRC-1] }", "sources: [SRC-9] }"), Story, Task)));
        Assert.Contains("unknown-source", Errors(Load(Vision, Story, Task, "requirements: [{ id: REQ-1, kind: functional, title: F, text: F, sources: [SRC-1.02] }]")));
    }

    [Fact]
    public void RepeatedReferenceIsAnError()
    {
        var r = Load(Vision, Story, Task.Replace("[US-1/AC-1]", "[US-1/AC-1, US-1/AC-1]"));
        Assert.Contains("duplicate-ref", Errors(r));
    }

    [Fact]
    public void StoryWithoutGoalIsAWarning()
    {
        var r = Load(Vision, Story.Replace("    goals: [G-1]\n", ""), Task);
        Assert.True(r.Success);
        Assert.Contains("no-goal", Warnings(r));
    }

    [Fact]
    public void CriterionWithoutTaskIsNotPlanned()
    {
        var r = Load(Vision, Story);
        Assert.Contains("not-planned", Warnings(r));
    }

    [Fact]
    public void DeferredStoriesAreNotPlanned()
    {
        var r = Load(Vision, "scope: { later: [G-1] }", Story);
        Assert.DoesNotContain("not-planned", Warnings(r));
    }

    [Fact]
    public void TaskCoversCriteriaOfOneStory()
    {
        Assert.Contains("required", Errors(Load(Vision, Story, Task, "  - { id: T-2, title: Інше }")));
        var r = Load(Vision, Story, Story.Replace("stories:\n", "").Replace("US-1", "US-2"), Task.Replace("[US-1/AC-1]", "[US-1/AC-1, US-2/AC-1]"));
        var e = Assert.Single(r.Diagnostics.Errors);
        Assert.Equal("task-story", e.Code);
        Assert.Equal("tasks[0].covers", e.Path);
    }

    [Fact]
    public void TaskStepIsTextOrTextWithDetails()
    {
        var r = Load(Vision, Story, """
            tasks:
              - id: T-1
                title: Задача
                covers: [US-1/AC-1]
                steps:
                  - Простий пункт
                  - { text: Пункт з описом, details: Як саме }
            """);
        Assert.Empty(r.Diagnostics.Items);
        Assert.Equal(["Простий пункт", "Пункт з описом"], r.Document!.Tasks![0].Steps!.Select(x => x.Text));
        Assert.Equal("Як саме", r.Document.Tasks[0].Steps![1].Details);
        Assert.Contains("required", Errors(Load(Vision, Story, Task.Replace("covers: [US-1/AC-1]", "covers: [US-1/AC-1], steps: [{ details: Без тексту }]"))));
    }

    [Fact]
    public void RequirementNeedsASourceAndACheck()
    {
        var r = Load(Vision, Story, Task, """
            requirements:
              - { id: REQ-1, kind: functional, title: F, text: F }
              - { id: CON-1, kind: constraint, title: C, text: C, sources: [SRC-1] }
            """);
        Assert.Equal("requirements[0].sources", Assert.Single(r.Diagnostics.Warnings, w => w.Code == "no-source").Path);
        Assert.Equal(2, Warnings(r).Count(w => w == "unchecked-requirement"));
    }

    [Fact]
    public void GoalNeedsASource()
    {
        var r = Load(Vision.Replace(", sources: [SRC-1] }", " }"), Story, Task);
        Assert.Equal(["no-source", "unused-source"], Warnings(r));
    }

    [Fact]
    public void SourcesAndTheirParts()
    {
        const string sources = """
            sources:
              - id: SRC-1
                title: ТЗ
                parts: [{ id: SRC-1.01, title: Ролі }, { id: SRC-1.02, title: Правила }]
            """;
        var r = Load(Vision.Replace("sources: [{ id: SRC-1, title: Бриф }]\n", "").Replace("sources: [SRC-1] }", "sources: [SRC-1.02] }"), sources, Story, Task);
        Assert.Empty(r.Diagnostics.Items);
        Assert.Equal("SRC-1", r.Chain!.SourceOf("SRC-1.02")!.Id);
        Assert.Equal(["goal:G-1"], r.Chain.ReferencesTo("SRC-1"));
        Assert.Contains("duplicate-id", Errors(Load(Vision.Replace("title: Бриф }", "title: Бриф, parts: [{ id: SRC-1, title: Двійник }] }"), Story, Task)));
    }

    [Fact]
    public void ReplacedSourceIsAWarningOnWhatReferToIt()
    {
        var r = Load(Vision.Replace("sources: [{ id: SRC-1, title: Бриф }]", "sources: [{ id: SRC-1, title: Бриф }, { id: SRC-2, title: Бриф v2, replaces: SRC-1 }]"), Story, Task);
        Assert.Equal(["unused-source", "replaced-source"], Warnings(r));
        var w = Assert.Single(r.Diagnostics.Warnings, x => x.Code == "replaced-source");
        Assert.Equal("vision.goals[0].sources", w.Path);
        Assert.Contains("unknown-source", Errors(Load(Vision.Replace("title: Бриф }", "title: Бриф, replaces: SRC-9 }"), Story, Task)));
        Assert.Contains("cycle", Errors(Load(Vision.Replace("title: Бриф }", "title: Бриф, replaces: SRC-1 }"), Story, Task)));
    }

    [Fact]
    public void UnusedGoalRoleAndDecision()
    {
        var r = Load(Vision.Replace("roles: [{ id: user, name: Користувач }]", "roles: [{ id: user, name: Користувач }, { id: admin, name: Адмін }]")
                           .Replace("goals: [{ id: G-1, text: Ціль, priority: must, sources: [SRC-1] }]", "goals: [{ id: G-1, text: Ціль, sources: [SRC-1] }, { id: G-2, text: Інша, sources: [SRC-1] }]"),
            Story, Task, "decisions: [{ id: DEC-1, question: Як саме }]", "requirements: [{ id: REQ-1, kind: functional, title: F, text: F, sources: [SRC-1] }]");
        Assert.Equal(["unchecked-requirement", "unused-goal", "unused-role", "unused-decision"], Warnings(r));
    }

    [Fact]
    public void GlossaryWordsThatAreNotSynonyms()
    {
        var r = Load(Vision, "glossary: [{ term: Бронювання, means: Закріплений період, not: [резерв] }]", Story.Replace("want: щось", "want: зробити резерв"), Task);
        var w = Assert.Single(r.Diagnostics.Warnings);
        Assert.Equal("glossary-term", w.Code);
        Assert.Equal("stories[0].want", w.Path);
    }

    [Fact]
    public void BigStoryIsAWarning()
    {
        var criteria = string.Join(", ", Enumerable.Range(1, 9).Select(i => $"{{ id: AC-{i}, text: Т{i} }}"));
        var covers = string.Join(", ", Enumerable.Range(1, 9).Select(i => $"US-1/AC-{i}"));
        var r = Load(Vision, Story.Replace("acceptance: [{ id: AC-1, text: Готово }]", $"acceptance: [{criteria}]"), Task.Replace("[US-1/AC-1]", $"[{covers}]"));
        Assert.Equal(["big-story"], Warnings(r));
    }

    private const string Story2 = """
          - id: US-2
            title: Друга
            as: user
            want: інше
            goals: [G-1]
            after: [US-1]
            acceptance: [{ id: AC-1, text: Готово }]
        """;

    private const string Task2 = "  - { id: T-2, title: Друга, covers: [US-2/AC-1] }";

    [Fact]
    public void AfterNamesStoriesOnly()
    {
        Assert.Empty(Load(Vision, Story, Story2, Task, Task2).Diagnostics.Items);
        Assert.Contains("unknown-story", Errors(Load(Vision, Story, Story2.Replace("after: [US-1]", "after: [US-9]"), Task, Task2)));
        Assert.Contains("unknown-story", Errors(Load(Vision, Story, Story2.Replace("after: [US-1]", "after: [T-1]"), Task, Task2)));
    }

    [Fact]
    public void StoriesWaitingForEachOtherInACycle()
    {
        var r = Load(Vision, Story.Replace("goals: [G-1]", "goals: [G-1]\n    after: [US-2]"), Story2, Task, Task2);
        var e = Assert.Single(r.Diagnostics.Errors);
        Assert.Equal("cycle", e.Code);
        Assert.Contains("US-1 → US-2 → US-1", e.Message);
    }

    [Fact]
    public void StoryStepIsOneMoreThanTheLatestStoryItWaitsFor()
    {
        var r = Load(Vision, Story, Story2, Story2.Replace("US-2", "US-3").Replace("after: [US-1]", "after: [US-1, US-2]"),
            Story2.Replace("US-2", "US-4").Replace("    after: [US-1]\n", ""), Task, Task2, Task2.Replace("2", "3"), Task2.Replace("2", "4"));
        Assert.Empty(r.Diagnostics.Items);
        var s = r.Chain!.Schedule!;
        Assert.Equal(3, s.Steps);
        Assert.Equal([1, 2, 3, 1], new[] { "US-1", "US-2", "US-3", "US-4" }.Select(s.StepOf));
        Assert.Equal(2, s.Width(1));
        Assert.Equal(["T-1", "T-4"], s.Ready(new HashSet<string>(), new HashSet<string>()).Select(t => t.Id));
        Assert.Equal(["T-2", "T-4"], s.Ready(new HashSet<string> { "T-1" }, new HashSet<string> { "US-1" }).Select(t => t.Id));
    }

    [Fact]
    public void OpenDecisionKeepsTheStorysTasksFromBeingReady()
    {
        var r = Load(Vision, Story.Replace("goals: [G-1]", "goals: [G-1]\n    decisions: [DEC-1]"), "decisions: [{ id: DEC-1, question: Як саме }]", Task);
        Assert.Empty(r.Chain!.Schedule!.Ready(new HashSet<string>(), new HashSet<string>()));
    }

    private static readonly string StoryWaitingForDec1 = Story.Replace("goals: [G-1]", "goals: [G-1]\n    decisions: [DEC-1]");

    [Fact]
    public void DecisionWithoutRationale()
    {
        var r = Load(Vision, StoryWaitingForDec1, Task, "decisions: [{ id: DEC-1, question: Як саме, decision: Так, sources: [SRC-1] }]");
        var w = Assert.Single(r.Diagnostics.Warnings);
        Assert.Equal("no-rationale", w.Code);
        Assert.Equal("decisions[0].rationale", w.Path);
        Assert.Empty(Load(Vision, StoryWaitingForDec1, Task, "decisions: [{ id: DEC-1, question: Як саме, decision: Так, rationale: Простіше, sources: [SRC-1] }]").Diagnostics.Items);
        Assert.Equal(["no-source"], Warnings(Load(Vision, StoryWaitingForDec1, Task, "decisions: [{ id: DEC-1, question: Як саме, decision: Так, rationale: Простіше }]")));
    }

    [Fact]
    public void SupersededDecisionIsHistoryNotAWait()
    {
        var r = Load(Vision, StoryWaitingForDec1, Task, """
            decisions:
              - { id: DEC-1, question: Як саме }
              - { id: DEC-2, question: Як саме тепер, supersedes: DEC-1 }
            """);
        Assert.True(r.Success);
        var w = Assert.Single(r.Diagnostics.Warnings);
        Assert.Equal("superseded-decision", w.Code);
        Assert.Contains("DEC-2", w.Message);
        Assert.Equal("DEC-2", r.Chain!.SupersededBy["DEC-1"]);
        Assert.Empty(r.Chain.OpenDecisions(["DEC-1"]));
        Assert.Equal(["T-1"], r.Chain.Schedule!.Ready(new HashSet<string>(), new HashSet<string>()).Select(t => t.Id));
    }

    [Fact]
    public void SupersedesNamesADecisionOnceAndNeverInACycle()
    {
        Assert.Contains("unknown-decision", Errors(Load(Vision, Story, Task, "decisions: [{ id: DEC-1, question: Як, supersedes: DEC-9 }]")));
        Assert.Contains("cycle", Errors(Load(Vision, Story, Task, "decisions: [{ id: DEC-1, question: Як, supersedes: DEC-1 }]")));
        Assert.Contains("superseded-twice", Errors(Load(Vision, Story, Task, """
            decisions:
              - { id: DEC-1, question: Як }
              - { id: DEC-2, question: Як, supersedes: DEC-1 }
              - { id: DEC-3, question: Як, supersedes: DEC-1 }
            """)));
        var r = Load(Vision, Story, Task, """
            decisions:
              - { id: DEC-1, question: Як, supersedes: DEC-3 }
              - { id: DEC-2, question: Як, supersedes: DEC-1 }
              - { id: DEC-3, question: Як, supersedes: DEC-2 }
            """);
        var e = Assert.Single(r.Diagnostics.Errors);
        Assert.Equal("cycle", e.Code);
        Assert.Contains("→", e.Message);
    }

    [Fact]
    public void ConventionsNeedIdAndText()
    {
        Assert.Empty(Load(Vision, Story, Task, "conventions: [{ id: RULE-1, text: Час у UTC }]").Diagnostics.Items);
        Assert.Contains("required", Errors(Load(Vision, Story, Task, "conventions: [{ id: RULE-1 }]")));
        Assert.Contains("duplicate-id", Errors(Load(Vision, Story, Task, "conventions: [{ id: RULE-1, text: А }, { id: RULE-1, text: Б }]")));
    }

    private const string Owned = """
        decisions:
          - { id: DEC-1, question: Питання, owner: Власник продукту, escalate_to: Замовник }
        """;

    [Fact]
    public void WithoutATeamOwnersArePlainText()
    {
        var r = Load(Vision, Story.Replace("goals: [G-1]", "goals: [G-1]\n    decisions: [DEC-1]"), Task, Owned);
        Assert.DoesNotContain("unknown-owner", Warnings(r));
    }

    [Fact]
    public void OwnersNamePostsSomeoneInTheTeamHolds()
    {
        const string team = """
            team:
              - { name: Олена, github: olena-k, roles: [Власник продукту] }
            """;
        var r = Load(Vision, Story.Replace("goals: [G-1]", "goals: [G-1]\n    decisions: [DEC-1]"), Task, Owned, team);
        var w = Assert.Single(r.Diagnostics.Warnings, x => x.Code == "unknown-owner");
        Assert.Equal("decisions[0].escalate_to", w.Path);
        Assert.Contains("Замовник", w.Message);
    }

    [Fact]
    public void TeamNeedsNamesPostsAndRealLogins()
    {
        const string team = """
            team:
              - { github: "@olena", roles: [Власник продукту] }
              - { name: Андрій, github: andrii-m }
              - { name: Андрій 2, github: Andrii-M, roles: [Розробник] }
              - { name: Ірина, roles: [Замовник] }
            """;
        var errors = Errors(Load(Vision, Story, Task, team)).ToList();
        Assert.Equal(2, errors.Count(c => c == "required"));
        Assert.Contains("bad-login", errors);
        Assert.Contains("duplicate-person", errors);
    }
}
