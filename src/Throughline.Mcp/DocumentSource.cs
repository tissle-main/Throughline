using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Mcp;

/// <summary>The document the server answers about. Read again on every call, so edits show at once.</summary>
public sealed class DocumentSource(string path)
{
    public string Path { get; } = path;

    public LoadResult Load() => DocumentYaml.LoadPath(Path);
}
