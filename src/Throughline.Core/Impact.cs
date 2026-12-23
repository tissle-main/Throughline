using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Throughline.Core;

public enum ChangeKind { Added, Removed, Changed }

/// <summary>One element that differs between two versions of a document. <see cref="Key"/> is a view key: "ac:US-08/AC-2".</summary>
public sealed record Change(string Key, ChangeKind Kind, string? Text);

/// <summary>
/// What a change to the document touches (spec: «Зміни»). Intent — sources, the vision, goals, requirements, stories,
/// criteria and decisions — is kept by owners: its changes go down the chain to the work they touch and name who
/// approves. Tasks are kept by whoever does the work, so their changes are listed but need no owner's approval.
/// </summary>
public sealed class ImpactReport
{
    /// <summary>Changes to intent, in the order of the chain.</summary>
    public required IReadOnlyList<Change> Intent { get; init; }

    /// <summary>Changes to tasks: how the work is done.</summary>
    public required IReadOnlyList<Change> Work { get; init; }

    /// <summary>Changes to context nothing refers to: glossary, rules of the project, Definition of Done.</summary>
    public required IReadOnlyList<Change> Context { get; init; }

    /// <summary>Stories whose meaning the change touches, in either version.</summary>
    public required IReadOnlyList<string> Stories { get; init; }

    /// <summary>Tasks whose reason the change touches, in either version.</summary>
    public required IReadOnlyList<string> Tasks { get; init; }

    /// <summary>Who approves: owners of the stories and decisions touched, and the vision owner for the strictest changes.</summary>
    public required IReadOnlyList<string> Approvers { get; init; }

    /// <summary>The vision, a goal, a quality requirement or a promise to someone outside changed.</summary>
    public required bool Strict { get; init; }

    /// <summary>
    /// Decisions answered by the change while none of the criteria that depend on them changed with it: the answer
    /// may only shape how the work is done, or the criteria still say what was open.
    /// </summary>
    public IReadOnlyList<string> AnsweredAlone { get; init; } = [];

    public bool IsEmpty => Intent.Count == 0 && Work.Count == 0 && Context.Count == 0;
}

public static class Impact
{
    /// <summary>What changed from <paramref name="before"/> to <paramref name="after"/> and what that touches.</summary>
    public static ImpactReport Compare(ThroughlineDocument before, ThroughlineDocument after)
    {
        var old = new Chain(before);
        var now = new Chain(after);
        var intent = new List<Change>();
        var work = new List<Change>();
        var context = new List<Change>();

        // Vision fields other than roles and goals, which are compared one by one.
        var visionBefore = Strip(before.Vision, "roles", "goals");
        var visionAfter = Strip(after.Vision, "roles", "goals");
        if (visionBefore != visionAfter)
            intent.Add(new("vision", before.Vision is null ? ChangeKind.Added : after.Vision is null ? ChangeKind.Removed : ChangeKind.Changed, after.Vision?.Product));

        Diff(before.Sources, after.Sources, x => x.Id, x => x.Title, "src", intent);
        Diff(before.Vision?.Roles, after.Vision?.Roles, r => r.Id, r => r.Name, "role", intent);
        Diff(before.Vision?.Goals, after.Vision?.Goals, g => g.Id, g => g.Text, "goal", intent);
        if (Json(before.Scope) != Json(after.Scope)) intent.Add(new("scope", ChangeKind.Changed, null));
        Diff(before.Requirements, after.Requirements, r => r.Id, r => r.Text, "req", intent);
        Diff(before.Stories, after.Stories, s => s.Id, s => s.Want, "story", intent, s => Strip(s, "acceptance"));
        Diff(Criteria(before), Criteria(after), c => c.Key, c => c.Text, "ac", intent, c => Json(c.Criterion));
        Diff(before.Decisions, after.Decisions, x => x.Id, x => x.Question, "dec", intent);
        Diff(before.Tasks, after.Tasks, t => t.Id, t => t.Title, "task", work);
        Diff(before.Glossary, after.Glossary, t => t.Term, t => t.Means, "term", context);
        Diff(before.DefinitionOfDone, after.DefinitionOfDone, x => x.Id, x => x.Text, "dod", context);
        Diff(before.Conventions, after.Conventions, x => x.Id, x => x.Text, "rule", context);

        var stories = new SortedSet<string>(StringComparer.Ordinal);
        var tasks = new SortedSet<string>(StringComparer.Ordinal);
        var decisionOwners = new List<string?>();
        var strict = false;

        foreach (var c in intent)
        {
            var (type, id) = Split(c.Key);
            foreach (var chain in new[] { old, now })
            {
                switch (type)
                {
                    case "vision" or "scope":
                        strict = true;
                        break;
                    case "src":
                        strict = true;
                        foreach (var r in chain.ReferencesTo(id))
                        {
                            var (kind, rid) = Split(r);
                            if (kind == "goal") foreach (var s in chain.StoriesOfGoal(rid)) AddStory(chain, s, stories, tasks);
                            else if (kind == "req") AddRequirement(chain, rid, stories, tasks);
                            else if (kind == "dec")
                                foreach (var k in chain.CriteriaOf(rid)) AddCriterion(chain, k, stories, tasks);
                        }
                        break;
                    case "role":
                        foreach (var s in chain.StoriesOfRole(id)) AddStory(chain, s, stories, tasks);
                        break;
                    case "goal":
                        strict = true;
                        foreach (var s in chain.StoriesOfGoal(id)) AddStory(chain, s, stories, tasks);
                        break;
                    case "req":
                        if (chain.Requirements.TryGetValue(id, out var req) && (req.Kind == Requirement.Quality || req.Sources is { Count: > 0 }))
                            strict = true;
                        AddRequirement(chain, id, stories, tasks);
                        break;
                    case "story":
                        if (chain.Stories.TryGetValue(id, out var story)) AddStory(chain, story, stories, tasks);
                        break;
                    case "ac":
                        AddCriterion(chain, id, stories, tasks);
                        break;
                    case "dec":
                        if (chain.Decisions.TryGetValue(id, out var dec)) decisionOwners.Add(dec.Owner);
                        // Only the criteria that depend on the decision, and the tasks that make them true.
                        foreach (var k in chain.CriteriaOf(id)) AddCriterion(chain, k, stories, tasks);
                        break;
                }
            }
        }

        var approvers = new List<string?>();
        foreach (var id in stories)
            approvers.Add((now.Stories.TryGetValue(id, out var s) ? s : old.Stories.GetValueOrDefault(id))?.Owner
                ?? after.Vision?.Owner ?? before.Vision?.Owner);
        approvers.AddRange(decisionOwners);
        if (strict) approvers.Add(after.Vision?.Owner ?? before.Vision?.Owner ?? "Власник бачення");

        var posts = approvers.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!).Distinct().ToList();
        var changedCriteria = intent.Where(c => c.Key.StartsWith("ac:", StringComparison.Ordinal)).Select(c => c.Key[3..]).ToHashSet(StringComparer.Ordinal);
        var answeredAlone = now.Decisions.Values
            .Where(d => d.Id is not null && !d.IsOpen && old.Decisions.TryGetValue(d.Id, out var o) && o.IsOpen)
            .Where(d => now.CriteriaOf(d.Id!) is { Count: > 0 } keys && !keys.Any(changedCriteria.Contains))
            .Select(d => d.Id!).ToList();
        return new ImpactReport
        {
            Intent = intent,
            Work = work,
            Context = context,
            Stories = [.. stories],
            Tasks = [.. tasks],
            Approvers = posts,
            Strict = strict,
            AnsweredAlone = answeredAlone,
        };
    }

    /// <summary>The report as Markdown, for the summary of a CI step or a PR comment.</summary>
    public static string ToMarkdown(ImpactReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Аналіз впливу");
        sb.AppendLine();
        if (r.IsEmpty)
        {
            sb.AppendLine("Документ не змінено.");
            return sb.ToString();
        }

        if (r.Intent.Count == 0) sb.AppendLine("Намір не змінено: змінилось лише виконання чи контекст, погодження власників не потрібне.");
        else
        {
            sb.AppendLine("**Змінено намір**");
            sb.AppendLine();
            foreach (var c in r.Intent) sb.AppendLine(Line(c));
            sb.AppendLine();
            sb.AppendLine($"**Зачеплено:** {Count(r.Stories.Count, "історія", "історії", "історій")} ({List(r.Stories)}), " +
                          $"{Count(r.Tasks.Count, "задача", "задачі", "задач")} ({List(r.Tasks)}).");
            sb.AppendLine();
            sb.AppendLine($"**Погоджують:** {List([.. r.Approvers])}.");
            if (r.Strict) sb.AppendLine("Зміна зачіпає бачення, ціль, вимогу якості чи обіцянку назовні — потрібне й погодження власника бачення.");
            foreach (var d in r.AnsweredAlone)
                sb.AppendLine($"Рішення {d} ухвалено, а жоден критерій, що від нього залежить, не змінено: перевірте, чи критерії досі кажуть те, що вирішено.");
            sb.AppendLine();
            sb.AppendLine("Зміна, що зачіпає лише ще не почату роботу, вноситься одразу; редакційну правку (`Editorial:`) погоджує лише власник зміненого елемента.");
        }

        if (r.Work.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Змінено виконання** (веде виконавець, погодження власника не потрібне)");
            sb.AppendLine();
            foreach (var c in r.Work) sb.AppendLine(Line(c));
        }
        if (r.Context.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Змінено контекст** (словник, Definition of Done, правила проєкту)");
            sb.AppendLine();
            foreach (var c in r.Context) sb.AppendLine(Line(c));
        }
        return sb.ToString();
    }

    private static string Line(Change c)
    {
        var (type, id) = Split(c.Key);
        var what = type switch
        {
            "vision" => "бачення",
            "scope" => "обсяг (scope)",
            "role" => $"роль {id}",
            "goal" => $"ціль {id}",
            "req" => $"вимогу {id}",
            "story" => $"історію {id}",
            "ac" => $"критерій {id}",
            "dec" => $"рішення {id}",
            "task" => $"задачу {id}",
            "term" => $"термін «{id}»",
            "dod" => $"пункт DoD {id}",
            "rule" => $"правило {id}",
            _ => c.Key,
        };
        var verb = c.Kind switch { ChangeKind.Added => "додано", ChangeKind.Removed => "вилучено", _ => "змінено" };
        return string.IsNullOrWhiteSpace(c.Text) || type is "vision" or "scope" || type == "term"
            ? $"- {verb} {what}"
            : $"- {verb} {what}: {c.Text}";
    }

    private static string List(IReadOnlyList<string> items) => items.Count == 0 ? "немає" : string.Join(", ", items);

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

    private static void AddStory(Chain chain, Story s, ISet<string> stories, ISet<string> tasks)
    {
        if (s.Id is null) return;
        stories.Add(s.Id);
        foreach (var t in chain.TasksOf(s)) tasks.Add(t.Id!);
    }

    private static void AddCriterion(Chain chain, string key, ISet<string> stories, ISet<string> tasks)
    {
        if (chain.Criteria.TryGetValue(key, out var x) && x.Story.Id is not null) stories.Add(x.Story.Id);
        foreach (var t in chain.TasksCovering(key)) tasks.Add(t.Id!);
    }

    private static void AddRequirement(Chain chain, string id, ISet<string> stories, ISet<string> tasks)
    {
        foreach (var c in chain.CriteriaChecking(id)) AddCriterion(chain, c, stories, tasks);
    }

    private sealed record CriterionAt(string Key, string? Text, AcceptanceCriterion Criterion);

    private static List<CriterionAt> Criteria(ThroughlineDocument doc) =>
        [.. (doc.Stories ?? []).SelectMany(s => (s.Acceptance ?? []).Select(a => new CriterionAt(Chain.Key(s.Id, a.Id), a.Text, a)))];

    private static void Diff<T>(List<T>? before, List<T>? after, Func<T, string?> id, Func<T, string?> text, string type,
        List<Change> changes, Func<T, string>? compare = null)
    {
        compare ??= x => Json(x);
        var old = Index(before, id);
        var now = Index(after, id);
        foreach (var (key, x) in now)
        {
            if (!old.TryGetValue(key, out var was)) changes.Add(new($"{type}:{key}", ChangeKind.Added, text(x)));
            else if (compare(was) != compare(x)) changes.Add(new($"{type}:{key}", ChangeKind.Changed, text(x)));
        }
        foreach (var (key, x) in old)
            if (!now.ContainsKey(key)) changes.Add(new($"{type}:{key}", ChangeKind.Removed, text(x)));
    }

    private static List<(string Key, T Item)> IndexList<T>(List<T>? list, Func<T, string?> id) =>
        [.. (list ?? []).Select(x => (Key: id(x), Item: x)).Where(p => p.Key is not null).Select(p => (p.Key!, p.Item))];

    // Keeps the order of the list; the first of duplicate ids wins (duplicates are a validation error anyway).
    private static OrderedIndex<T> Index<T>(List<T>? list, Func<T, string?> id)
    {
        var index = new OrderedIndex<T>();
        foreach (var (key, item) in IndexList(list, id)) index.TryAdd(key, item);
        return index;
    }

    private sealed class OrderedIndex<T> : IEnumerable<KeyValuePair<string, T>>
    {
        private readonly List<string> order = [];
        private readonly Dictionary<string, T> items = new(StringComparer.Ordinal);

        public void TryAdd(string key, T item)
        {
            if (items.TryAdd(key, item)) order.Add(key);
        }

        public bool TryGetValue(string key, out T value) => items.TryGetValue(key, out value!);
        public bool ContainsKey(string key) => items.ContainsKey(key);

        public IEnumerator<KeyValuePair<string, T>> GetEnumerator() =>
            order.Select(k => new KeyValuePair<string, T>(k, items[k])).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static (string Type, string Id) Split(string key) =>
        key.IndexOf(':') is var i and > 0 ? (key[..i], key[(i + 1)..]) : (key, "");

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, DocumentJson.WriteOptions);

    private static string Strip<T>(T? value, params string[] keys) where T : class
    {
        if (value is null) return "null";
        var node = JsonSerializer.SerializeToNode(value, DocumentJson.WriteOptions) as JsonObject;
        if (node is null) return "null";
        foreach (var k in keys) node.Remove(k);
        return node.ToJsonString();
    }
}
