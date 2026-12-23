using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Throughline.Core;

namespace Throughline.Yaml;

/// <summary>
/// Writes a document as readable YAML in the style of the samples: block mappings, short lists and
/// small records on one line. Every string that a YAML reader could take for something else
/// (a number, true/false, null, a key) is quoted, so reading the text back gives the same document.
/// </summary>
public static partial class DocumentYamlWriter
{
    // Tasks and requirements: the order a person reads them in. Other objects keep the order of the model.
    private static readonly string[] TaskOrder = ["id", "title", "covers", "steps"];

    private static readonly string[] RequirementOrder =
        ["id", "kind", "title", "text", "target", "priority", "sources"];

    private const int FlowLimit = 110;

    public static string Write(ThroughlineDocument doc) =>
        WriteRoot(JsonSerializer.SerializeToNode(doc, DocumentJson.WriteOptions)!.AsObject(), null, sections: true);

    /// <summary>
    /// The document as a folder (spec: "Зберігання"): file path → text. A story or a task is a file of its own,
    /// named by its id; the folder is read back by DocumentYaml.LoadFiles.
    /// </summary>
    public static SortedDictionary<string, string> WriteFolder(ThroughlineDocument doc)
    {
        var root = JsonSerializer.SerializeToNode(doc, DocumentJson.WriteOptions)!.AsObject();
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        JsonNode? Take(string key)
        {
            var value = root[key];
            root.Remove(key);
            return value;
        }
        var sources = Take("sources");
        var requirements = Take("requirements");
        var decisions = Take("decisions");
        var team = Take("team");
        var stories = Take("stories") as JsonArray;
        var tasks = Take("tasks") as JsonArray;
        files[DocumentFolder.Project] = WriteRoot(root, null, sections: true);
        if (sources is not null) files[DocumentFolder.Sources] = WriteRoot(new JsonObject { ["sources"] = sources.DeepClone() }, null, sections: true);
        if (requirements is not null) files[DocumentFolder.Requirements] = WriteRoot(new JsonObject { ["requirements"] = requirements.DeepClone() }, null, sections: true);
        if (decisions is not null) files[DocumentFolder.Decisions] = WriteRoot(new JsonObject { ["decisions"] = decisions.DeepClone() }, null, sections: true);
        if (team is not null) files[DocumentFolder.Team] = WriteRoot(new JsonObject { ["team"] = team.DeepClone() }, null, sections: true);
        foreach (var s in stories ?? [])
            if (s is JsonObject o) files[$"{DocumentFolder.Stories}{o["id"]?.GetValue<string>()}{DocumentFolder.Extension}"] = WriteRoot(o, null, sections: false);
        foreach (var t in tasks ?? [])
            if (t is JsonObject o) files[$"{DocumentFolder.Tasks}{o["id"]?.GetValue<string>()}{DocumentFolder.Extension}"] = WriteRoot(o, TaskOrder, sections: false);
        return files;
    }

    /// <param name="sections">A blank line before every list or object at the top: the layout of a whole document.</param>
    private static string WriteRoot(JsonObject root, string[]? order, bool sections)
    {
        var sb = new StringBuilder();
        var first = true;
        foreach (var (key, value) in Ordered(root, order))
        {
            if (value is null) continue;
            if (sections && !first && value is JsonArray or JsonObject) sb.Append('\n');
            first = false;
            WriteEntry(sb, key, value, 0, key is "stories");
        }
        return sb.ToString();
    }

    private static void WriteEntry(StringBuilder sb, string key, JsonNode node, int indent, bool spaced = false)
    {
        var pad = new string(' ', indent);
        switch (node)
        {
            case JsonValue v:
                sb.Append(pad).Append(key).Append(':').Append(Scalar(v, indent)).Append('\n');
                break;
            case JsonArray a when a.Count == 0:
                sb.Append(pad).Append(key).Append(": []\n");
                break;
            case JsonArray a when Flow(a) is { } flow && pad.Length + key.Length + flow.Length < FlowLimit:
                sb.Append(pad).Append(key).Append(": ").Append(flow).Append('\n');
                break;
            case JsonArray a:
                sb.Append(pad).Append(key).Append(":\n");
                // Small records stay one per line when all of them can; a list never mixes the two styles.
                var oneLine = a.All(x => x is JsonObject o && Flow(o) is not null);
                var order = key switch { "tasks" => TaskOrder, "requirements" => RequirementOrder, _ => null };
                foreach (var (item, i) in a.Select((x, i) => (x!, i)))
                {
                    if (spaced && i > 0) sb.Append('\n');
                    WriteItem(sb, item, indent + 2, order, oneLine);
                }
                break;
            case JsonObject o:
                sb.Append(pad).Append(key).Append(":\n");
                foreach (var (k, v) in Ordered(o, null)) WriteEntry(sb, k, v!, indent + 2);
                break;
        }
    }

    private static void WriteItem(StringBuilder sb, JsonNode item, int indent, string[]? order, bool flowRecords)
    {
        var pad = new string(' ', indent);
        if (item is JsonObject o)
        {
            if (flowRecords && Flow(o) is { } flow)
            {
                sb.Append(pad).Append("- ").Append(flow).Append('\n');
                return;
            }
            var entries = Ordered(o, order).ToList();
            var start = sb.Length;
            foreach (var (k, v) in entries) WriteEntry(sb, k, v!, indent + 2);
            // The first line of the item carries the dash instead of two spaces.
            sb[start + indent] = '-';
            return;
        }
        if (item is JsonValue value) sb.Append(pad).Append('-').Append(Scalar(value, indent)).Append('\n');
    }

    private static IEnumerable<KeyValuePair<string, JsonNode?>> Ordered(JsonObject o, string[]? order) =>
        order is null ? o.Where(kv => kv.Value is not null)
                      : o.Where(kv => kv.Value is not null)
                         .OrderBy(kv => Array.IndexOf(order, kv.Key) is var i and >= 0 ? i : order.Length);

    /// <summary>A list of scalars as [a, b, c], or null when it holds anything else.</summary>
    private static string? Flow(JsonArray a) =>
        a.All(x => x is JsonValue) ? "[" + string.Join(", ", a.Select(x => Text((JsonValue)x!, true))) + "]" : null;

    /// <summary>A record of a few scalars as { id: AC-1, text: … }, or null.</summary>
    private static string? Flow(JsonObject o) =>
        o.Count <= 3 && o.All(kv => kv.Value is JsonValue)
            ? "{ " + string.Join(", ", o.Select(kv => kv.Key + ": " + Text((JsonValue)kv.Value!, true))) + " }"
            : null;

    private static string Scalar(JsonValue v, int indent)
    {
        if (v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is var s && s.Contains('\n'))
        {
            var pad = new string(' ', indent + 2);
            return " |-\n" + string.Join("\n", s.Split('\n').Select(l => l.Length == 0 ? "" : pad + l));
        }
        return " " + Text(v, false);
    }

    private static string Text(JsonValue v, bool inFlow) => v.GetValueKind() switch
    {
        JsonValueKind.String => Quote(v.GetValue<string>(), inFlow),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => v.ToJsonString(),
        _ => "null",
    };

    // Plain (unquoted) only when it starts with a letter and has nothing YAML could read as structure.
    [GeneratedRegex(@"^\p{L}[^:#\[\]{},""\n\r\t]*$")]
    private static partial Regex PlainText();

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "true", "false", "yes", "no", "on", "off", "null", "y", "n", "nan", "inf", "infinity" };

    public static string Quote(string s, bool inFlow = false)
    {
        if (s.Length > 0 && s == s.Trim() && PlainText().IsMatch(s) && !Reserved.Contains(s))
            return s;
        var sb = new StringBuilder("\"");
        foreach (var c in s)
            sb.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when char.IsControl(c) => "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture),
                _ => c.ToString(),
            });
        return sb.Append('"').ToString();
    }
}
