using System.Text;

namespace Throughline.Core;

/// <summary>A pull request as git shows it: the branch it comes from and the messages of its commits.</summary>
public sealed record PullRequest(string? Branch, IReadOnlyList<string> Messages);

/// <summary>
/// One comment on a pull request (spec: «Зміни», «Коментар у PR»): what the change does to intent and who approves it,
/// which tasks the pull request closes and what is wrong with that, the state after the merge and the tests.
/// CI updates the same comment on every push; <see cref="Marker"/> finds it.
/// </summary>
public sealed class PullRequestReport
{
    /// <summary>The first line of the comment: CI finds the comment to update by it.</summary>
    public const string Marker = "<!-- throughline -->";

    /// <summary>GitHub refuses a comment longer than 65536 characters; the details are cut to stay below it.</summary>
    public const int MaxLength = 60000;

    /// <summary>Tasks the pull request closes: "Closes:" in its commits, or its branch named after the task.</summary>
    public required IReadOnlyList<string> Closes { get; init; }

    /// <summary>What needs a look before the merge.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <param name="chain">The document as the pull request leaves it.</param>
    /// <param name="before">State of the work on the base branch, if any.</param>
    /// <param name="after">State of the work on the merge of the pull request (what CI checks out), if any.</param>
    /// <param name="tests">Tests of the criteria in the code of the pull request, if any.</param>
    /// <param name="documentChanged">Whether the pull request changes the document.</param>
    public static PullRequestReport Analyze(Chain chain, PullRequest pr, ProjectState? before, ProjectState? after, TestCoverage? tests,
        bool documentChanged)
    {
        var warnings = new List<string>();
        var named = pr.Messages.SelectMany(m => ProjectState.Trailer(m, "Closes")).Distinct().ToList();
        var byBranch = pr.Branch is { } branch ? chain.Tasks.Keys.Where(t => ProjectState.BranchOf(branch, t)).ToList() : [];
        var closes = named.Concat(byBranch).Distinct().ToList();
        // A story's PR brings the tasks already merged into its branch: it closes the story, not them again.
        var story = named.Any(chain.Stories.ContainsKey) || (pr.Branch is { } b && chain.Stories.Keys.Any(st => ProjectState.BranchOf(b, st)));

        foreach (var id in closes.Where(id => !chain.Tasks.ContainsKey(id) && !chain.Stories.ContainsKey(id)))
            warnings.Add($"«Closes: {id}» — такої задачі чи історії немає.");
        closes = [.. closes.Where(chain.Tasks.ContainsKey).Order(StringComparer.Ordinal)];

        foreach (var id in closes)
        {
            var task = chain.Tasks[id];
            if (before is not null)
            {
                if (before.Tasks.GetValueOrDefault(id) is { State: TaskState.Done, Commit: { } commit })
                    warnings.Add($"{id} уже зроблено ({Short(commit)}): переробка — нова задача, готову роботу не відкривають знову.");
                var waiting = (chain.StoryOf(task)?.After ?? []).Where(a => before.Stories.GetValueOrDefault(a)?.Accepted != true).ToList();
                if (waiting.Count > 0) warnings.Add($"{id}: історія {task.Story} чекає на {string.Join(", ", waiting)}, а їх ще не прийнято.");
            }
            var open = chain.OpenDecisions(chain.DecisionsOf(task));
            if (open.Count > 0) warnings.Add($"{id}: критерії задачі залежать від відкритого рішення {string.Join(", ", open)} — відповідь може їх змінити, а історію {task.Story} не віддати на перевірку.");
            if (tests is not null)
            {
                var untested = (task.Covers ?? []).Where(c => tests.Untested.Contains(c)).ToList();
                if (untested.Count > 0) warnings.Add($"{id} закриває критерії без тестів: {string.Join(", ", untested)}.");
            }
        }

        if (closes.Count == 0 && named.Count == 0 && !documentChanged && !story)
            warnings.Add("PR не закриває жодної задачі: робота йде повз план. Назвіть гілку ідентифікатором задачі або додайте «Closes: <задача>».");

        // Doubts the merge raises: the state's last step is the merge itself.
        if (after is not null)
            foreach (var s in after.Suspect.Where(s => s.Commit == after.Commit))
                warnings.Add($"Зроблена задача {s.Task} стає підозрілою: змінено {Key(s.Key)}. Потрібна нова задача або «Reviewed: {s.Task}» від власника.");

        if (tests is not null)
            foreach (var t in tests.Failed) warnings.Add($"Тест {t.Test} не пройшов ({t.File}:{t.Line}).");

        return new PullRequestReport { Closes = closes, Warnings = warnings };
    }

    /// <summary>The comment. Without a chain (the document has errors) only the errors are shown.</summary>
    public static string ToMarkdown(LoadResult head, ImpactReport? impact, PullRequestReport? work, ProjectState? state, TestCoverage? tests)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Marker);
        sb.AppendLine("## Throughline");
        sb.AppendLine();

        var errors = head.Diagnostics.Errors.ToList();
        var warnings = head.Diagnostics.Warnings.ToList();
        if (head.Chain is null || errors.Count > 0)
        {
            sb.AppendLine($"**Документ зламано: {Count(errors.Count, "помилка", "помилки", "помилок")}.** Аналіз впливу, стан і тести з'являться, коли помилки виправлять.");
            sb.AppendLine();
            foreach (var d in errors.Take(30)) sb.AppendLine($"- `{d.Code}` {d}");
            if (errors.Count > 30) sb.AppendLine($"- … і ще {errors.Count - 30}.");
            return sb.ToString();
        }
        var chain = head.Chain;

        sb.AppendLine("| | |");
        sb.AppendLine("| --- | --- |");
        sb.AppendLine($"| Документ | без помилок{(warnings.Count > 0 ? $", {Count(warnings.Count, "попередження", "попередження", "попереджень")}" : "")} |");
        sb.AppendLine($"| Намір | {Intent(impact)} |");
        if (work is not null)
            sb.AppendLine($"| Задачі PR | {(work.Closes.Count == 0 ? "не закриває жодної" : string.Join(", ", work.Closes.Select(t => $"{t} ({Title(chain, t)})")))} |");
        if (state is not null)
        {
            var done = state.Tasks.Values.Count(t => t.State == TaskState.Done);
            sb.AppendLine($"| Після злиття | задач зроблено {done} з {state.Tasks.Count}, критеріїв виконано {state.Criteria.Values.Count(c => c.Done)} з {state.Criteria.Count} |");
        }
        if (tests is not null)
        {
            var failed = tests.Failed.Count();
            sb.AppendLine($"| Тести | критерії з тестами: {tests.Criteria.Count(c => c.Value.Count > 0)} з {tests.Criteria.Count}{(failed > 0 ? $"; не пройшли: {failed}" : "")} |");
        }

        if (work is { Warnings.Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("**Зверніть увагу**");
            sb.AppendLine();
            foreach (var w in work.Warnings) sb.AppendLine($"- {w}");
        }

        var details = new List<(string Title, string Body)>();
        if (impact is not null && !impact.IsEmpty) details.Add(("Аналіз впливу", Body(Impact.ToMarkdown(impact))));
        if (warnings.Count > 0)
            details.Add(($"Попередження перевірки ({warnings.Count})", string.Join('\n', warnings.Select(d => $"- `{d.Code}` {d}")) + "\n"));
        if (state is not null) details.Add(("Стан робіт після злиття", Body(state.ToMarkdown(chain))));
        if (tests is not null) details.Add(("Тести критеріїв", Body(tests.ToMarkdown(chain, state))));

        foreach (var (title, body) in details)
        {
            var room = MaxLength - sb.Length - 200;
            if (room <= 0) break;
            sb.AppendLine();
            sb.AppendLine($"<details><summary>{title}</summary>");
            sb.AppendLine();
            sb.Append(body.Length > room ? body[..room] + "\n\n… звіт обрізано; повний — у підсумку кроку CI.\n" : body);
            sb.AppendLine();
            sb.AppendLine("</details>");
        }
        return sb.ToString();
    }

    private static string Intent(ImpactReport? impact)
    {
        if (impact is null) return "не порівнювали";
        if (impact.IsEmpty) return "документ не змінено";
        if (impact.Intent.Count == 0) return "не змінено (лише виконання чи контекст)";
        var approvers = impact.Approvers.Count == 0 ? "" : $"; погоджують: {string.Join(", ", impact.Approvers)}";
        return $"змінено {Count(impact.Intent.Count, "елемент", "елементи", "елементів")}, зачеплено {Count(impact.Stories.Count, "історію", "історії", "історій")} і {Count(impact.Tasks.Count, "задачу", "задачі", "задач")}{approvers}";
    }

    // The section's own "## …" heading goes: the summary of <details> names it.
    private static string Body(string markdown)
    {
        var lines = markdown.Split('\n').ToList();
        if (lines.Count > 0 && lines[0].StartsWith("## ", StringComparison.Ordinal)) lines.RemoveAt(0);
        return string.Join('\n', lines).TrimStart('\n');
    }

    private static string Title(Chain chain, string task) => chain.Tasks[task].Title ?? task;

    private static string Key(string key) => key.IndexOf(':') is var i and > 0 ? key[(i + 1)..] : key;

    private static string Short(string commit) => commit.Length > 7 ? commit[..7] : commit;

    private static string Count(int n, string one, string few, string many)
    {
        var word = (n % 10, n % 100) switch
        {
            (1, not 11) => one,
            ( >= 2 and <= 4, < 12 or > 14) => few,
            _ => many,
        };
        return $"{n} {word}";
    }
}
