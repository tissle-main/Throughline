using System.Text.Json.Nodes;
using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.GitHub;

/// <summary>What changed in a document between the files read from git and the files written by the editor.</summary>
public static class FileChanges
{
    /// <summary>
    /// Files added, changed or deleted. A file whose content means the same is left as it was, even if the editor wrote it
    /// differently (another order of keys, other quotes, comments dropped): the pull request touches only what the person changed.
    /// </summary>
    public static List<FileChange> Between(IReadOnlyList<DocumentFile> before, IReadOnlyList<DocumentFile> after)
    {
        var old = before.ToDictionary(f => f.Path, f => f.Text, StringComparer.Ordinal);
        var changes = new List<FileChange>();
        foreach (var f in after.OrderBy(f => f.Path, StringComparer.Ordinal))
            if (!old.TryGetValue(f.Path, out var text) || !Same(text, f.Text)) changes.Add(new FileChange(f.Path, f.Text));
        var kept = after.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        changes.AddRange(before.Where(f => !kept.Contains(f.Path)).OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => new FileChange(f.Path, null)));
        return changes;
    }

    /// <summary>The same text, or the same data once read: a file that does not parse is compared as text.</summary>
    public static bool Same(string a, string b)
    {
        if (Normalize(a) == Normalize(b)) return true;
        var d = new Diagnostics();
        if (DocumentYaml.ToJson(a, d) is not { } ja || DocumentYaml.ToJson(b, d) is not { } jb) return false;
        return JsonNode.DeepEquals(JsonNode.Parse(ja), JsonNode.Parse(jb));
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n").TrimEnd();
}
