using System.Text;

namespace Throughline.Core;

/// <summary>
/// What a person or a coding agent needs to do one task, in Markdown: why it exists (its story and the criteria it
/// covers, the requirements they check), how to tell it is done, what its story waits for, the decisions the story
/// depends on, whom to ask, the Definition of Done, the rules of the project and the terms it uses. Only what
/// the task touches, so an agent does not have to read the whole document.
/// </summary>
public static class AgentContext
{
    /// <param name="state">The state of the work from git, if known.</param>
    /// <param name="tests">Tests marked with the criteria they check, if known.</param>
    public static string? ForTask(Chain chain, string taskId, ProjectState? state = null, TestCoverage? tests = null)
    {
        if (!chain.Tasks.TryGetValue(taskId, out var task)) return null;
        var doc = chain.Document;
        string Who(string post) => Teams.Who(doc.Team, post);
        // Whom to ask and about what, by post, in the order met.
        var ask = new List<(string Post, string About)>();
        void Ask(string? post, string about)
        {
            if (!string.IsNullOrWhiteSpace(post)) ask.Add((post.Trim(), about));
        }
        var sb = new StringBuilder();
        var texts = new List<string?> { task.Title };
        texts.AddRange((task.Steps ?? []).SelectMany(x => new[] { x.Text, x.Details }));

        sb.AppendLine($"# Задача {task.Id}: {task.Title}");
        if (doc.Vision?.Product is { } product) sb.AppendLine($"Продукт: {product}.");
        if (chain.PriorityOf(task) is { } p) sb.AppendLine($"Пріоритет: {p}.");
        if (state?.Tasks.GetValueOrDefault(taskId) is { } status)
        {
            sb.AppendLine("Стан: " + status.State switch
            {
                TaskState.Done => $"зроблено (коміт {status.Commit?[..Math.Min(7, status.Commit.Length)]}).",
                TaskState.InProgress => "у роботі.",
                _ => state.Ready.Contains(taskId) ? "не почато, можна починати." : "не почато.",
            });
            foreach (var s in state.Suspect.Where(s => s.Task == taskId))
                sb.AppendLine($"Підозра: після завершення змінено {s.Key}. Перевірте, чи зроблене ще відповідає, і попросіть власника написати `Reviewed: {taskId}`, або зробіть нову задачу.");
        }
        sb.AppendLine();

        var covers = task.Covers ?? [];
        if (covers.Count > 0)
        {
            sb.AppendLine("## Що має стати правдою (критерії приймання)");
            foreach (var story in chain.StoryOf(task) is { } own ? [own] : Array.Empty<Story>())
            {
                sb.AppendLine();
                sb.AppendLine($"### Історія {story.Id}: {story.Title}");
                var role = story.As is not null && chain.Roles.TryGetValue(story.As, out var r) ? r.Name : story.As;
                sb.AppendLine($"Як {role}, я хочу {story.Want}{(story.SoThat is { } why ? $", щоб {why}" : "")}.");
                // A story without an owner is the vision owner's, as in the impact analysis.
                if ((story.Owner ?? doc.Vision?.Owner) is { } owner)
                {
                    sb.AppendLine($"Власник: {Who(owner)} — вирішує, що означає історія.");
                    Ask(owner, $"що означає {story.Id} і її критерії");
                }
                texts.AddRange([story.Want, story.SoThat]);
                foreach (var a in story.Acceptance ?? [])
                {
                    var key = Chain.Key(story.Id, a.Id);
                    if (!covers.Contains(key)) continue;
                    sb.AppendLine($"- **{key}** {a.Text}{(a.Checks is { Count: > 0 } c ? $" (перевіряє {string.Join(", ", c)})" : "")}");
                    foreach (var ex in a.Examples ?? []) sb.AppendLine($"  - приклад: {ex}");
                    texts.Add(a.Text);
                    if (tests?.Criteria.GetValueOrDefault(key) is { } marked)
                        sb.AppendLine(marked.Count == 0
                            ? "  Тестів ще немає."
                            : "  Тести: " + string.Join("; ", marked.Select(t => $"{t.Test} ({t.File}:{t.Line}{(t.Outcome is { } o ? $", {o}" : "")})")));
                }
                var others = (story.Acceptance ?? []).Where(a => !covers.Contains(Chain.Key(story.Id, a.Id))).Select(a => Chain.Key(story.Id, a.Id)).ToList();
                if (others.Count > 0) sb.AppendLine($"Інші критерії історії закривають інші задачі: {string.Join(", ", others)}.");
            }
            sb.AppendLine();
            sb.AppendLine("Позначайте тест критерію його ідентифікатором, наприклад `[Trait(\"AC\", \"US-08/AC-2\")]` в xUnit.");
            sb.AppendLine();
        }

        var requirements = covers.SelectMany(c => chain.Criteria.TryGetValue(c, out var x) ? x.Criterion.Checks ?? [] : []).Distinct().ToList();
        if (requirements.Count > 0)
        {
            sb.AppendLine("## Вимоги");
            foreach (var id in requirements)
            {
                if (!chain.Requirements.TryGetValue(id, out var req)) continue;
                sb.AppendLine($"- **{id}** ({req.Kind}) {req.Title}: {req.Text}{(req.Target is { } t ? $" Ціль: {t}." : "")}");
                texts.Add(req.Text);
            }
            sb.AppendLine();
        }

        sb.AppendLine("## Готово, коли");
        if (covers.Count > 0) sb.AppendLine($"- Виконано критерії: {string.Join(", ", covers)}.");
        sb.AppendLine();

        if (task.Steps is { Count: > 0 } steps)
        {
            sb.AppendLine("## Пункти виконання");
            foreach (var (s, i) in steps.Select((s, i) => (s, i)))
            {
                sb.AppendLine($"{i + 1}. {s.Text}");
                if (s.Details is { } details) sb.AppendLine($"   {details}");
            }
            sb.AppendLine();
        }

        var home = chain.StoryOf(task);
        if (home?.After is { Count: > 0 } after)
        {
            sb.AppendLine($"## Історія {home.Id} після історій");
            foreach (var id in after)
                sb.AppendLine($"- {id}{(chain.Stories.TryGetValue(id, out var s) ? $": {s.Title}" : "")}" +
                              (state?.Stories.GetValueOrDefault(id) is { } st ? (st.Accepted ? " — прийнято" : " — ще не прийнято") : ""));
            sb.AppendLine();
        }

        var decisions = (home?.Decisions ?? []).Distinct().ToList();
        if (decisions.Count > 0)
        {
            sb.AppendLine("## Рішення");
            foreach (var id in decisions)
            {
                var current = chain.Current(id);
                if (!chain.Decisions.TryGetValue(current, out var dec)) continue;
                var replaced = current != id ? $" (замінює {id})" : "";
                if (dec.IsOpen)
                {
                    Ask(dec.Owner, $"відкрите рішення {current}");
                    Ask(dec.EscalateTo, $"{current}, якщо власники не згодні");
                }
                sb.AppendLine(dec.IsOpen
                    ? $"- **{current}**{replaced} ВІДКРИТЕ: {dec.Question} Варіанти: {string.Join(" · ", dec.Options ?? [])}. Історію не віддати на перевірку, доки не вирішить {(dec.Owner is { } o ? Who(o) : "власник")}."
                    : $"- **{current}**{replaced} {dec.Question} → **{dec.Choice}**.{(dec.Rationale is { } why ? $" Чому: {Sentence(why)}" : "")}{(dec.Consequences is { } then ? $" Наслідки: {Sentence(then)}" : "")}");
            }
            sb.AppendLine();
        }

        if (ask.Count > 0)
        {
            sb.AppendLine("## Кого питати");
            foreach (var g in ask.GroupBy(a => a.Post))
                sb.AppendLine($"- {Who(g.Key)} — {string.Join("; ", g.Select(a => a.About).Distinct())}.");
            if (doc.Team is not { Count: > 0 }) sb.AppendLine("Команду (team) не описано: названо лише посади.");
            sb.AppendLine();
        }

        if (doc.DefinitionOfDone is { Count: > 0 } dod)
        {
            sb.AppendLine("## Definition of Done (для кожної задачі)");
            foreach (var x in dod) sb.AppendLine($"- {x.Text}");
            sb.AppendLine();
        }

        if (doc.Conventions is { Count: > 0 } rules)
        {
            sb.AppendLine("## Правила проєкту");
            foreach (var x in rules) sb.AppendLine($"- {x.Text}");
            sb.AppendLine();
        }

        var terms = (doc.Glossary ?? []).Where(t => t.Term is not null &&
            texts.Any(x => x?.Contains(t.Term, StringComparison.OrdinalIgnoreCase) == true)).ToList();
        if (terms.Count > 0)
        {
            sb.AppendLine("## Терміни");
            foreach (var t in terms)
                sb.AppendLine($"- **{t.Term}** — {t.Means}{(t.Not is { Count: > 0 } not ? $" Не вживати як синонім: {string.Join(", ", not)}." : "")}");
            sb.AppendLine();
        }

        sb.AppendLine("Одна задача — одна гілка — один PR у гілку історії" + (task.Story is { } sid ? $" `{sid}`" : "") + ": гілка `" + task.Id + "-…`, у PR рядок `Closes: " + task.Id + "`. " +
                      "Змінювати критерії й вимоги — не справа задачі: якщо вони неправильні, запропонуйте зміну їхньому власникові.");
        return sb.ToString();
    }

    /// <summary>Tasks that can start now: their story waits for nothing and for no open decision; with the state from git, not started yet.</summary>
    public static string Ready(Chain chain, ProjectState? state = null)
    {
        var sb = new StringBuilder();
        IReadOnlyList<WorkTask> ready = state is null
            ? chain.Schedule?.Ready(new HashSet<string>(), new HashSet<string>()) ?? []
            : [.. state.Ready.Select(id => chain.Tasks[id])];
        sb.AppendLine(state is null
            ? $"Готові до роботи задачі ({ready.Count}). Стану з git немає, тож це задачі історій першого кроку без відкритих рішень."
            : $"Можна починати ({ready.Count}): не почато, історії, на які чекає історія задачі, прийнято, рішення ухвалено.");
        foreach (var t in ready) sb.AppendLine($"- {t.Id}: {t.Title}{(chain.PriorityOf(t) is { } p ? $" ({p})" : "")}");
        return sb.ToString();
    }

    /// <summary>The problems of the document, one per line.</summary>
    public static string Problems(Diagnostics d)
    {
        if (d.Items.Count == 0) return "Документ узгоджений: жодної помилки чи попередження.";
        var sb = new StringBuilder();
        sb.AppendLine($"Помилок: {d.Errors.Count()}, попереджень: {d.Warnings.Count()}.");
        foreach (var x in d.Items) sb.AppendLine($"- {(x.Severity == Severity.Error ? "помилка" : "попередження")} `{x.Code}` {x}");
        return sb.ToString();
    }

    /// <summary>The text as a sentence: ends with one full stop (or its own "!", "?").</summary>
    private static string Sentence(string text)
    {
        var t = text.Trim();
        return t.Length == 0 || t[^1] is '.' or '!' or '?' or '…' ? t : t + ".";
    }
}
