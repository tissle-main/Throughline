using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>One test per rule of spec/SPEC.md, «Перевірка».</summary>
public class RulesTests
{
    private const string Vision = """
        format: throughline/1
        vision:
          product: Test
          roles: [{ id: user, name: Користувач }]
          goals: [{ id: G-1, text: Ціль, priority: must }]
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
              - { id: REQ-1, kind: quality, title: Q, text: Q, target: 1 с, goals: [G-1] }
            """, Story, Task);
        Assert.Contains("id-prefix", Errors(r));
    }

    [Fact]
    public void TargetBelongsToQualityOnly()
    {
        var r = Load(Vision, """
            requirements:
              - { id: REQ-1, kind: functional, title: F, text: F, target: 1 с, goals: [G-1] }
              - { id: NFR-1, kind: quality, title: Q, text: Q, goals: [G-1] }
            """, Story, Task);
        Assert.Contains("requirement-field", Errors(r));
        Assert.Contains("required", Errors(r));
    }

    [Fact]
    public void UnknownKindAndPriority()
    {
        var r = Load(Vision, """
            requirements:
              - { id: REQ-1, kind: user, title: F, text: F, goals: [G-1] }
              - { id: REQ-2, kind: functional, title: F, text: F, goals: [G-1], priority: high }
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
        Assert.Contains("unknown-decision", Errors(Load(Vision, Story, Task.Replace("covers:", "decisions: [DEC-9], covers:"))));
        Assert.Contains("unknown-dod", Errors(Load(Vision, Story, Task.Replace("covers:", "dod: [DOD-9], covers:"))));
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
        var r = Load(Vision, Story.Replace("    goals: [G-1]\n", ""), Task, "requirements: [{ id: REQ-1, kind: functional, title: F, text: F, goals: [G-1] }]");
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
    public void TaskNeedsAReason()
    {
        var r = Load(Vision, Story, Task, "  - { id: T-2, title: Інше, done_when: Готово }");
        Assert.Contains("no-reason", Warnings(r));
        Assert.Single(r.Diagnostics.Warnings);
    }

    [Fact]
    public void TaskWithoutCriteriaNeedsDoneWhen()
    {
        var r = Load(Vision, Story, "definition_of_done: [{ id: DOD-1, text: CI }]", Task, "  - { id: T-2, title: CI, dod: [DOD-1] }");
        Assert.Equal(["no-done-when"], Warnings(r));
    }

    [Fact]
    public void RequirementNeedsAReasonAndACheck()
    {
        var r = Load(Vision, Story, Task, """
            requirements:
              - { id: REQ-1, kind: functional, title: F, text: F }
              - { id: CON-1, kind: constraint, title: C, text: C, source: Замовник }
            """);
        Assert.Contains("no-reason", Warnings(r));
        Assert.Equal(2, Warnings(r).Count(w => w == "unchecked-requirement"));
    }

    [Fact]
    public void ConstraintServedByATaskIsChecked()
    {
        var r = Load(Vision, Story, """
            requirements:
              - { id: CON-1, kind: constraint, title: C, text: C, source: Замовник }
            """, Task, "  - { id: T-2, title: Сервер, requirements: [CON-1], done_when: Стартує }");
        Assert.Empty(r.Diagnostics.Items);
    }

    [Fact]
    public void UnusedGoalRoleAndDecision()
    {
        var r = Load(Vision.Replace("roles: [{ id: user, name: Користувач }]", "roles: [{ id: user, name: Користувач }, { id: admin, name: Адмін }]")
                           .Replace("goals: [{ id: G-1, text: Ціль, priority: must }]", "goals: [{ id: G-1, text: Ціль }, { id: G-2, text: Інша }]"),
            Story, Task, "decisions: [{ id: DEC-1, question: Як саме }]");
        Assert.Equal(["unused-goal", "unused-role", "unused-decision"], Warnings(r));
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

    [Fact]
    public void AfterNamesTasksOnly()
    {
        Assert.Contains("unknown-task", Errors(Load(Vision, Story, Task.Replace("covers:", "after: [T-9], covers:"))));
        Assert.Contains("unknown-task", Errors(Load(Vision, Story, Task.Replace("covers:", "after: [US-1], covers:"))));
    }

    [Fact]
    public void TasksWaitingForEachOtherInACycle()
    {
        var r = Load(Vision, Story, Task.Replace("covers:", "after: [T-3], covers:"),
            "  - { id: T-2, title: Друга, covers: [US-1/AC-1], after: [T-1] }",
            "  - { id: T-3, title: Третя, covers: [US-1/AC-1], after: [T-2] }");
        var e = Assert.Single(r.Diagnostics.Errors);
        Assert.Equal("cycle", e.Code);
        Assert.Contains("T-1 → T-3 → T-2 → T-1", e.Message);
        Assert.Contains("cycle", Errors(Load(Vision, Story, Task.Replace("covers:", "after: [T-1], covers:"))));
    }

    [Fact]
    public void StepIsOneMoreThanTheLatestTaskItWaitsFor()
    {
        var r = Load(Vision, Story, Task,
            "  - { id: T-2, title: Друга, covers: [US-1/AC-1], after: [T-1] }",
            "  - { id: T-3, title: Третя, covers: [US-1/AC-1], after: [T-1, T-2] }",
            "  - { id: T-4, title: Четверта, covers: [US-1/AC-1] }");
        var s = r.Chain!.Schedule!;
        Assert.Equal(3, s.Steps);
        Assert.Equal([1, 2, 3, 1], new[] { "T-1", "T-2", "T-3", "T-4" }.Select(s.StepOf));
        Assert.Equal(2, s.Width(1));
        Assert.Equal(["T-1", "T-4"], s.Ready(new HashSet<string>()).Select(t => t.Id));
        Assert.Equal(["T-2", "T-4"], s.Ready(new HashSet<string> { "T-1" }).Select(t => t.Id));
    }

    [Fact]
    public void OpenDecisionKeepsATaskFromBeingReady()
    {
        var r = Load(Vision, Story, "decisions: [{ id: DEC-1, question: Як саме }]", Task.Replace("covers:", "decisions: [DEC-1], covers:"));
        Assert.Empty(r.Chain!.Schedule!.Ready(new HashSet<string>()));
    }

    private const string TaskWaitingForDec1 = """
        tasks:
          - { id: T-1, title: Задача, covers: [US-1/AC-1], decisions: [DEC-1] }
        """;

    [Fact]
    public void DecisionWithoutRationale()
    {
        var r = Load(Vision, Story, TaskWaitingForDec1, "decisions: [{ id: DEC-1, question: Як саме, decision: Так }]");
        var w = Assert.Single(r.Diagnostics.Warnings);
        Assert.Equal("no-rationale", w.Code);
        Assert.Equal("decisions[0].rationale", w.Path);
        Assert.Empty(Load(Vision, Story, TaskWaitingForDec1, "decisions: [{ id: DEC-1, question: Як саме, decision: Так, rationale: Простіше }]").Diagnostics.Items);
    }

    [Fact]
    public void SupersededDecisionIsHistoryNotAWait()
    {
        var r = Load(Vision, Story, TaskWaitingForDec1, """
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
        Assert.Equal(["T-1"], r.Chain.Schedule!.Ready(new HashSet<string>()).Select(t => t.Id));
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
