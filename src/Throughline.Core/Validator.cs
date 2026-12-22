using System.Text.RegularExpressions;

namespace Throughline.Core;

/// <summary>
/// Rules of throughline/1 (spec: "Перевірка"): errors for what is broken, warnings for gaps in the chain —
/// a story without a goal, a criterion no task covers, a requirement nothing checks.
/// </summary>
public static partial class Validator
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex IdPattern();

    /// <summary>A GitHub login: letters, digits and single hyphens between them, at most 39 characters.</summary>
    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}$")]
    private static partial Regex LoginPattern();

    /// <summary>More criteria or goals than this makes a story worth splitting.</summary>
    public const int MaxCriteria = 8, MaxGoals = 2;

    public static void Validate(ThroughlineDocument doc, Diagnostics d)
    {
        if (doc.Format != ThroughlineDocument.CurrentFormat)
            d.Error("format", $"Очікується format: {ThroughlineDocument.CurrentFormat}, отримано: {doc.Format ?? "нічого"}.", "format");

        var vision = doc.Vision;
        if (vision is null) d.Error("required", "Потрібне бачення (vision).", "vision");
        else
        {
            if (string.IsNullOrWhiteSpace(vision.Product)) d.Error("required", "Потрібна назва продукту.", "vision.product");
            if (vision.Roles is not { Count: > 0 }) d.Error("required", "Бачення потребує хоча б однієї ролі (roles).", "vision.roles");
        }

        var roles = Declare(vision?.Roles, "vision.roles", d, r => r.Id, r => r.Name, "назва ролі (name)");
        var goals = Declare(vision?.Goals, "vision.goals", d, g => g.Id, g => g.Text, "текст цілі (text)");
        foreach (var (g, i) in (vision?.Goals ?? []).Select((g, i) => (g, i)))
            CheckPriority(g.Priority, $"vision.goals[{i}].priority", d);
        var requirements = Declare(doc.Requirements, "requirements", d, r => r.Id, r => r.Title, null);
        var decisions = Declare(doc.Decisions, "decisions", d, x => x.Id, x => x.Question, "питання (question)");
        var dod = Declare(doc.DefinitionOfDone, "definition_of_done", d, x => x.Id, x => x.Text, "текст (text)");
        Declare(doc.Conventions, "conventions", d, x => x.Id, x => x.Text, "текст (text)");

        foreach (var (t, i) in (doc.Glossary ?? []).Select((t, i) => (t, i)))
        {
            if (string.IsNullOrWhiteSpace(t.Term)) d.Error("required", "Потрібен термін (term).", $"glossary[{i}].term");
            if (string.IsNullOrWhiteSpace(t.Means)) d.Error("required", "Потрібне значення терміна (means).", $"glossary[{i}].means");
        }
        Refs(doc.Scope?.Later, goals, "scope.later", "unknown-goal", "Ціль {0} не оголошена у vision.goals.", d);

        foreach (var (r, i) in (doc.Requirements ?? []).Select((r, i) => (r, i)))
        {
            var path = $"requirements[{i}]";
            RequirementRules.Check(r, path, d);
            Refs(r.Goals, goals, path + ".goals", "unknown-goal", "Ціль {0} не оголошена у vision.goals.", d);
            if (r.Goals is not { Count: > 0 } && string.IsNullOrWhiteSpace(r.Source))
                d.Warning("no-reason", $"У вимоги {r.Id} немає причини: ні цілі (goals), ні джерела (source).", path);
        }

        // Stories and tasks share one id space.
        var items = new Dictionary<string, string>();
        var criteria = new HashSet<string>();
        foreach (var (s, i) in (doc.Stories ?? []).Select((s, i) => (s, i)))
        {
            var path = $"stories[{i}]";
            Register(s.Id, path, items, d);
            if (string.IsNullOrWhiteSpace(s.Title)) d.Error("required", "Потрібна назва історії (title).", path + ".title");
            if (string.IsNullOrWhiteSpace(s.Want)) d.Error("required", "Потрібно, що роль хоче (want).", path + ".want");
            if (string.IsNullOrWhiteSpace(s.As)) d.Error("required", "Потрібна роль (as).", path + ".as");
            else if (!roles.Contains(s.As)) d.Error("unknown-role", $"Роль {s.As} не оголошена у vision.roles.", path + ".as");
            Refs(s.Goals, goals, path + ".goals", "unknown-goal", "Ціль {0} не оголошена у vision.goals.", d);
            if (s.Goals is not { Count: > 0 }) d.Warning("no-goal", $"Історія {s.Id} не посилається на жодну ціль: незрозуміло, навіщо вона.", path + ".goals");
            Refs(s.Decisions, decisions, path + ".decisions", "unknown-decision", "Рішення {0} немає в decisions.", d);

            if (s.Acceptance is not { Count: > 0 }) d.Error("required", $"Історія {s.Id} потребує хоча б одного критерію приймання.", path + ".acceptance");
            var local = new HashSet<string>();
            foreach (var (a, j) in (s.Acceptance ?? []).Select((a, j) => (a, j)))
            {
                var apath = $"{path}.acceptance[{j}]";
                if (string.IsNullOrWhiteSpace(a.Text)) d.Error("required", "Потрібен текст критерію (text).", apath + ".text");
                Refs(a.Checks, requirements, apath + ".checks", "unknown-requirement", "Вимоги {0} немає в requirements.", d);
                if (!CheckId(a.Id, apath, d)) continue;
                if (!local.Add(a.Id!)) d.Error("duplicate-id", $"Критерій {a.Id} в історії {s.Id} уже є.", apath);
                else if (s.Id is not null) criteria.Add(Chain.Key(s.Id, a.Id));
            }
            if ((s.Acceptance?.Count ?? 0) > MaxCriteria || (s.Goals?.Count ?? 0) > MaxGoals)
                d.Warning("big-story", $"Історія {s.Id} завелика ({s.Acceptance?.Count ?? 0} критеріїв, {s.Goals?.Count ?? 0} цілі): варто поділити.", path);
        }

        foreach (var (t, i) in (doc.Tasks ?? []).Select((t, i) => (t, i)))
        {
            var path = $"tasks[{i}]";
            Register(t.Id, path, items, d);
            if (string.IsNullOrWhiteSpace(t.Title)) d.Error("required", "Потрібна назва задачі (title).", path + ".title");
            CheckDistinct(t.Covers, path + ".covers", d);
            foreach (var c in t.Covers ?? [])
                if (!criteria.Contains(c))
                    d.Error("unknown-acceptance", c.Contains('/')
                        ? $"Критерію {c} немає."
                        : $"Критерій «{c}» потрібно вказати з історією: US-08/AC-2.", path + ".covers");
            Refs(t.Requirements, requirements, path + ".requirements", "unknown-requirement", "Вимоги {0} немає в requirements.", d);
            Refs(t.Dod, dod, path + ".dod", "unknown-dod", "Пункту {0} немає в definition_of_done.", d);
            Refs(t.Decisions, decisions, path + ".decisions", "unknown-decision", "Рішення {0} немає в decisions.", d);
            CheckDistinct(t.After, path + ".after", d);
            if (t.Covers is not { Count: > 0 } && t.Requirements is not { Count: > 0 } && t.Dod is not { Count: > 0 })
                d.Warning("no-reason", $"У задачі {t.Id} немає причини: вона не закриває критерію і не служить ні вимозі, ні пункту DoD.", path);
            if (t.Covers is not { Count: > 0 } && string.IsNullOrWhiteSpace(t.DoneWhen))
                d.Warning("no-done-when", $"Задача {t.Id} не закриває критеріїв, тож потребує умови готовності (done_when).", path + ".done_when");
        }

        Order(doc, d);
        Replacements(doc, decisions, d);
        Team(doc, d);

        if (d.HasErrors) return;
        Gaps(new Chain(doc), d);
        Glossary(doc, d);
    }

    /// <summary>after names tasks only, and tasks never wait for each other in a cycle.</summary>
    private static void Order(ThroughlineDocument doc, Diagnostics d)
    {
        var tasks = new Dictionary<string, (WorkTask Task, int Index)>();
        foreach (var (t, i) in (doc.Tasks ?? []).Select((t, i) => (t, i)))
            if (t.Id is not null) tasks.TryAdd(t.Id, (t, i));
        var stories = (doc.Stories ?? []).Select(s => s.Id).OfType<string>().ToHashSet();
        foreach (var (t, i) in (doc.Tasks ?? []).Select((t, i) => (t, i)))
            foreach (var a in t.After ?? [])
                if (!tasks.ContainsKey(a))
                    d.Error("unknown-task", stories.Contains(a)
                        ? $"У after — історія {a}; порядок задають лише задачі."
                        : $"Задачі {a} немає в tasks.", $"tasks[{i}].after");

        // Depth-first search; a task met again while still on the path closes a cycle.
        var state = new Dictionary<string, int>();   // 1 — on the path, 2 — done
        var path = new List<string>();
        var reported = new HashSet<string>();
        void Visit(string id)
        {
            state[id] = 1;
            path.Add(id);
            foreach (var a in tasks[id].Task.After ?? [])
            {
                if (!tasks.ContainsKey(a)) continue;
                if (state.GetValueOrDefault(a) == 1)
                {
                    var loop = path.Skip(path.IndexOf(a)).Append(a).ToList();
                    if (loop.Take(loop.Count - 1).All(reported.Add))
                        d.Error("cycle", $"Задачі чекають одна на одну по колу: {string.Join(" → ", loop)}.", $"tasks[{tasks[id].Index}].after");
                }
                else if (state.GetValueOrDefault(a) == 0) Visit(a);
            }
            path.RemoveAt(path.Count - 1);
            state[id] = 2;
        }
        foreach (var id in tasks.Keys)
            if (state.GetValueOrDefault(id) == 0) Visit(id);
    }

    /// <summary>supersedes names a decision, each decision is replaced at most once, and never in a cycle.</summary>
    private static void Replacements(ThroughlineDocument doc, HashSet<string> decisions, Diagnostics d)
    {
        var list = doc.Decisions ?? [];
        var by = new Dictionary<string, string>();
        foreach (var (x, i) in list.Select((x, i) => (x, i)))
        {
            if (x.Supersedes is not { } old) continue;
            var path = $"decisions[{i}].supersedes";
            if (!decisions.Contains(old)) d.Error("unknown-decision", $"Рішення {old} немає в decisions.", path);
            else if (old == x.Id) d.Error("cycle", $"Рішення {x.Id} замінює саме себе.", path);
            else if (x.Id is not null && !by.TryAdd(old, x.Id))
                d.Error("superseded-twice", $"Рішення {old} уже замінено рішенням {by[old]}; одне рішення замінюють лише раз.", path);
        }

        // Every decision is replaced at most once, so following the replacements from any decision either ends
        // or comes back to a decision already on the path: that closes a cycle.
        var index = list.Select((x, i) => (x.Id, i)).Where(p => p.Id is not null).GroupBy(p => p.Id!).ToDictionary(g => g.Key, g => g.First().i);
        var visited = new HashSet<string>();
        foreach (var start in by.Keys)
        {
            var path = new List<string>();
            var id = start;
            while (!visited.Contains(id))
            {
                visited.Add(id);
                path.Add(id);
                if (!by.TryGetValue(id, out var next)) break;
                var at = path.IndexOf(next);
                if (at >= 0)
                {
                    var loop = path.Skip(at).Append(next).ToList();
                    d.Error("cycle", $"Рішення замінюють одне одного по колу: {string.Join(" → ", loop)}.", $"decisions[{index[next]}].supersedes");
                    break;
                }
                id = next;
            }
        }
    }

    /// <summary>
    /// The team: every person has a name and a post, logins are GitHub's and belong to one person each, and every
    /// owner names a post someone in the team holds. Without a team, owners stay plain text and nothing is checked.
    /// </summary>
    private static void Team(ThroughlineDocument doc, Diagnostics d)
    {
        if (doc.Team is not { Count: > 0 } team) return;
        var logins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (p, i) in team.Select((p, i) => (p, i)))
        {
            var path = $"team[{i}]";
            if (string.IsNullOrWhiteSpace(p.Name)) d.Error("required", "Потрібне ім'я (name).", path + ".name");
            if (p.Roles is not { Count: > 0 } || p.Roles.Any(string.IsNullOrWhiteSpace))
                d.Error("required", $"У {p.Name ?? "людини"} має бути хоча б одна посада (roles).", path + ".roles");
            CheckDistinct(p.Roles, path + ".roles", d);
            if (p.Github is not { } login) continue;
            if (!LoginPattern().IsMatch(login))
                d.Error("bad-login", $"«{login}» — не логін GitHub: латиниця, цифри й дефіси між ними, до 39 символів, без «@».", path + ".github");
            else if (!logins.TryAdd(login, p.Name ?? login))
                d.Error("duplicate-person", $"Логін {login} уже має {logins[login]}.", path + ".github");
        }

        var posts = team.SelectMany(p => p.Roles ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).ToHashSet(StringComparer.Ordinal);
        void Owner(string? post, string path)
        {
            if (!string.IsNullOrWhiteSpace(post) && !posts.Contains(post))
                d.Warning("unknown-owner", $"Посади «{post}» немає ні в кого в команді (team): незрозуміло, хто погоджує.", path);
        }
        Owner(doc.Vision?.Owner, "vision.owner");
        foreach (var (s, i) in (doc.Stories ?? []).Select((s, i) => (s, i))) Owner(s.Owner, $"stories[{i}].owner");
        foreach (var (x, i) in (doc.Decisions ?? []).Select((x, i) => (x, i)))
        {
            Owner(x.Owner, $"decisions[{i}].owner");
            Owner(x.EscalateTo, $"decisions[{i}].escalate_to");
        }
    }

    /// <summary>Warnings about links missing in the chain.</summary>
    private static void Gaps(Chain chain, Diagnostics d)
    {
        var doc = chain.Document;
        foreach (var (s, i) in (doc.Stories ?? []).Select((s, i) => (s, i)))
        {
            if (chain.IsDeferred(s)) continue;
            foreach (var (a, j) in (s.Acceptance ?? []).Select((a, j) => (a, j)))
                if (chain.TasksCovering(Chain.Key(s.Id, a.Id)).Count == 0)
                    d.Warning("not-planned", $"Критерій {s.Id}/{a.Id} не закриває жодна задача.", $"stories[{i}].acceptance[{j}]");
        }
        foreach (var (r, i) in (doc.Requirements ?? []).Select((r, i) => (r, i)))
        {
            var checkedBy = chain.CriteriaChecking(r.Id!).Count;
            if (r.Kind == Requirement.Functional && checkedBy == 0)
                d.Warning("unchecked-requirement", $"Функціональну вимогу {r.Id} не перевіряє жоден критерій.", $"requirements[{i}]");
            else if (r.Kind != Requirement.Functional && checkedBy == 0 && chain.TasksServing(r.Id!).Count == 0)
                d.Warning("unchecked-requirement", $"Вимогу {r.Id} не перевіряє жоден критерій і їй не служить жодна задача.", $"requirements[{i}]");
        }
        foreach (var (g, i) in (doc.Vision?.Goals ?? []).Select((g, i) => (g, i)))
            if (chain.StoriesOfGoal(g.Id!).Count == 0 && chain.RequirementsOfGoal(g.Id!).Count == 0)
                d.Warning("unused-goal", $"Цілі {g.Id} не служить жодна історія чи вимога.", $"vision.goals[{i}]");
        foreach (var (r, i) in (doc.Vision?.Roles ?? []).Select((r, i) => (r, i)))
            if (chain.StoriesOfRole(r.Id!).Count == 0)
                d.Warning("unused-role", $"Для ролі {r.Id} немає жодної історії.", $"vision.roles[{i}]");
        foreach (var (x, i) in (doc.Decisions ?? []).Select((x, i) => (x, i)))
        {
            var replaced = chain.SupersededBy.ContainsKey(x.Id!);
            if (!replaced && x.Supersedes is null && chain.WaitingFor(x.Id!).Count == 0)
                d.Warning("unused-decision", $"На рішення {x.Id} ніхто не посилається.", $"decisions[{i}]");
            if (!x.IsOpen && string.IsNullOrWhiteSpace(x.Rationale))
                d.Warning("no-rationale", $"Рішення {x.Id} ухвалено без пояснення (rationale): згодом ніхто не згадає, чому саме так.", $"decisions[{i}].rationale");
        }
        void Replaced(List<string>? refs, string path, string? who)
        {
            foreach (var x in refs ?? [])
                if (chain.SupersededBy.ContainsKey(x))
                    d.Warning("superseded-decision", $"{who} посилається на рішення {x}, яке замінено; чинне — {chain.Current(x)}.", path);
        }
        foreach (var (s, i) in (doc.Stories ?? []).Select((s, i) => (s, i))) Replaced(s.Decisions, $"stories[{i}].decisions", $"Історія {s.Id}");
        foreach (var (t, i) in (doc.Tasks ?? []).Select((t, i) => (t, i))) Replaced(t.Decisions, $"tasks[{i}].decisions", $"Задача {t.Id}");
    }

    /// <summary>Words the glossary says not to use as synonyms.</summary>
    private static void Glossary(ThroughlineDocument doc, Diagnostics d)
    {
        var banned = (doc.Glossary ?? []).SelectMany(t => (t.Not ?? []).Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => (Word: w, t.Term))).ToList();
        if (banned.Count == 0) return;

        IEnumerable<(string Path, string? Text)> Texts()
        {
            foreach (var (r, i) in (doc.Requirements ?? []).Select((r, i) => (r, i)))
            {
                yield return ($"requirements[{i}].title", r.Title);
                yield return ($"requirements[{i}].text", r.Text);
            }
            foreach (var (s, i) in (doc.Stories ?? []).Select((s, i) => (s, i)))
            {
                yield return ($"stories[{i}].title", s.Title);
                yield return ($"stories[{i}].want", s.Want);
                yield return ($"stories[{i}].so_that", s.SoThat);
                foreach (var (a, j) in (s.Acceptance ?? []).Select((a, j) => (a, j)))
                    yield return ($"stories[{i}].acceptance[{j}].text", a.Text);
            }
            foreach (var (t, i) in (doc.Tasks ?? []).Select((t, i) => (t, i)))
            {
                yield return ($"tasks[{i}].title", t.Title);
                yield return ($"tasks[{i}].done_when", t.DoneWhen);
                foreach (var (step, j) in (t.Steps ?? []).Select((x, j) => (x, j)))
                    yield return ($"tasks[{i}].steps[{j}]", step);
            }
        }

        foreach (var (path, text) in Texts())
            if (text is not null)
                foreach (var (word, term) in banned)
                    if (text.Contains(word, StringComparison.OrdinalIgnoreCase))
                        d.Warning("glossary-term", $"«{word}» — не синонім терміна «{term}»: вживайте термін.", path);
    }

    private static HashSet<string> Declare<T>(List<T>? list, string path, Diagnostics d, Func<T, string?> id, Func<T, string?> text, string? what)
    {
        var ids = new HashSet<string>();
        foreach (var (x, i) in (list ?? []).Select((x, i) => (x, i)))
        {
            var p = $"{path}[{i}]";
            if (what is not null && string.IsNullOrWhiteSpace(text(x))) d.Error("required", $"Потрібне поле: {what}.", p);
            if (CheckId(id(x), p, d) && !ids.Add(id(x)!)) d.Error("duplicate-id", $"Ідентифікатор {id(x)} уже використано.", p);
        }
        return ids;
    }

    private static void Register(string? id, string path, Dictionary<string, string> items, Diagnostics d)
    {
        if (!CheckId(id, path, d)) return;
        if (!items.TryAdd(id!, path)) d.Error("duplicate-id", $"Ідентифікатор {id} уже використано ({items[id!]}).", path);
    }

    private static bool CheckId(string? id, string path, Diagnostics d)
    {
        if (string.IsNullOrWhiteSpace(id)) { d.Error("required", "Потрібен ідентифікатор (id).", path + ".id"); return false; }
        if (!IdPattern().IsMatch(id)) { d.Error("bad-id", $"Ідентифікатор «{id}»: дозволено латиницю, цифри, «.», «_», «-».", path + ".id"); return false; }
        return true;
    }

    private static void CheckPriority(string? p, string path, Diagnostics d)
    {
        if (p is not null && !Priority.All.Contains(p))
            d.Error("bad-value", $"Пріоритет «{p}» не з переліку: {string.Join(", ", Priority.All)}.", path);
    }

    private static void CheckDistinct(List<string>? list, string path, Diagnostics d)
    {
        if (list is not null && list.Count != list.Distinct().Count()) d.Error("duplicate-ref", "Значення в списку повторюються.", path);
    }

    private static void Refs(List<string>? list, HashSet<string> known, string path, string code, string message, Diagnostics d)
    {
        CheckDistinct(list, path, d);
        foreach (var x in list ?? [])
            if (!known.Contains(x)) d.Error(code, string.Format(System.Globalization.CultureInfo.InvariantCulture, message, x), path);
    }
}
