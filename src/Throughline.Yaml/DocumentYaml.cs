using Throughline.Core;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace Throughline.Yaml;

/// <summary>
/// YAML front end. YAML is converted to JSON and read by <see cref="DocumentJson"/>,
/// so both syntaxes share one set of rules.
/// </summary>
public static class DocumentYaml
{
    private static readonly IDeserializer Reader = new DeserializerBuilder()
        .WithAttemptingUnquotedStringTypeDeserialization()
        .Build();

    private static readonly ISerializer JsonWriter = new SerializerBuilder()
        .JsonCompatible()
        .Build();

    /// <summary>Converts YAML text to JSON text; null and a diagnostic on a syntax error.</summary>
    public static string? ToJson(string yaml, Diagnostics diagnostics)
    {
        try
        {
            var data = Reader.Deserialize(new StringReader(yaml));
            if (data is null) { diagnostics.Error("empty", "Файл порожній."); return null; }
            return JsonWriter.Serialize(data);
        }
        catch (YamlException ex)
        {
            diagnostics.Error("syntax", ex.Message, $"рядок {ex.Start.Line}, позиція {ex.Start.Column}");
            return null;
        }
    }

    /// <summary>Loads a file by its text, choosing YAML or JSON by name (".json" means JSON).</summary>
    public static LoadResult Load(string text, string? fileName = null)
    {
        if (fileName?.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == true || text.TrimStart().StartsWith('{'))
            return DocumentLoader.FromJson(text);
        var d = new Diagnostics();
        var json = ToJson(text, d);
        return json is null ? new LoadResult(null, null, d) : DocumentLoader.Finish(DocumentJson.Parse(json, d), d);
    }
}
