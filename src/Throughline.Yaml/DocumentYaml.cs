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

    /// <summary>
    /// Loads a document from its files: one file, or a folder (project.yaml, stories/…, tasks/…; spec: "Зберігання").
    /// Paths are relative to the folder.
    /// </summary>
    public static LoadResult LoadFiles(IReadOnlyList<(string Path, string Text)> files)
    {
        if (files.Count == 1 && !DocumentFolder.IsFolder([files[0].Path]))
            return Load(files[0].Text, files[0].Path);
        var d = new Diagnostics();
        var paths = DocumentFolder.Normalize([.. files.Select(f => f.Path)]);
        var json = new List<(string, string?)>();
        for (var i = 0; i < files.Count; i++)
        {
            var (path, text) = (paths[i], files[i].Text);
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) { json.Add((path, text)); continue; }
            var own = new Diagnostics();
            json.Add((path, ToJson(text, own)));
            d.AddRange(own.Items.Select(x => x with { File = path }));
        }
        return DocumentFolder.Load(json, d);
    }

    /// <summary>
    /// Loads a document from disk: a folder (every *.yaml under it, by path relative to it) or one file.
    /// A path that does not exist is an error.
    /// </summary>
    public static LoadResult LoadPath(string path)
    {
        if (Directory.Exists(path))
            return LoadFiles([.. Directory.EnumerateFiles(path, "*.yaml", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .Select(f => (System.IO.Path.GetRelativePath(path, f).Replace('\\', '/'), File.ReadAllText(f)))]);
        if (File.Exists(path)) return Load(File.ReadAllText(path), path);
        var d = new Diagnostics();
        d.Error("syntax", $"Немає файлу чи теки {path}.");
        return new LoadResult(null, null, d);
    }
}
