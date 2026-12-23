using System.Text.Json;
using System.Text.Json.Serialization;

namespace Throughline.Core;

/// <summary>Reads throughline/1 from JSON. Unknown fields (for example a date) are rejected.</summary>
public static class DocumentJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Options for writing: the same names, empty fields left out.</summary>
    public static readonly JsonSerializerOptions WriteOptions = new(Options)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Writes a document as JSON; reading it back gives the same document.</summary>
    public static string Write(ThroughlineDocument doc) => JsonSerializer.Serialize(doc, WriteOptions);

    /// <summary>A deep copy, to try a change and compare it with the document as it is.</summary>
    public static ThroughlineDocument Copy(ThroughlineDocument doc) => JsonSerializer.Deserialize<ThroughlineDocument>(Write(doc), Options)!;

    public static ThroughlineDocument? Parse(string json, Diagnostics diagnostics)
    {
        try
        {
            json = DropRemoved(json, diagnostics);
            var doc = JsonSerializer.Deserialize<ThroughlineDocument>(json, Options);
            if (doc is null) diagnostics.Error("empty", "Файл порожній.");
            return doc;
        }
        catch (JsonException ex)
        {
            // With invariant globalization the message is only a resource key: name the field instead.
            var unknown = ex.Message.Contains("UnmappedJsonProperty", StringComparison.Ordinal) || ex.Message.Contains("could not be mapped", StringComparison.Ordinal);
            var field = ex.Path is { } p ? p[(p.LastIndexOf('.') + 1)..] : null;
            diagnostics.Error("syntax", unknown && field is not null ? $"Невідоме поле «{field}»: у форматі throughline/1 його немає." : ex.Message, ex.Path);
            return null;
        }
    }

    /// <summary>
    /// Fields the format had and no longer has: a document written before still opens, with a warning.
    /// Task points (steps) were dropped: what to do is said by the criteria, how — by the code and the PR.
    /// </summary>
    private static string DropRemoved(string json, Diagnostics diagnostics)
    {
        if (!json.Contains("\"steps\"", StringComparison.Ordinal)) return json;
        if (System.Text.Json.Nodes.JsonNode.Parse(json, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is not System.Text.Json.Nodes.JsonObject root ||
            root["tasks"] is not System.Text.Json.Nodes.JsonArray tasks) return json;
        var changed = false;
        foreach (var (task, i) in tasks.Select((t, i) => (t, i)))
            if (task is System.Text.Json.Nodes.JsonObject t && t.Remove("steps"))
            {
                changed = true;
                diagnostics.Warning("removed-field", "Пунктів виконання (steps) у форматі більше немає: їх пропущено. Що зробити, кажуть критерії; важливе з пунктів перенесіть у критерій, вимогу чи правило проєкту.", $"tasks[{i}].steps");
            }
        return changed ? root.ToJsonString() : json;
    }
}
