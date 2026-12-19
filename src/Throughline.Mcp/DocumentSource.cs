using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Mcp;

/// <summary>The document the server answers about. Read again on every call, so edits show at once.</summary>
public sealed class DocumentSource(string path)
{
    public string Path { get; } = path;

    public LoadResult Load() => DocumentYaml.LoadPath(Path);

    /// <summary>
    /// Tests marked in the code of the repository the document is in (its root: the folder with .git above the
    /// document); without a run, so with no outcomes.
    /// </summary>
    public TestCoverage? Tests(Chain chain)
    {
        var dir = Directory.Exists(Path) ? new DirectoryInfo(Path) : new FileInfo(Path).Directory;
        while (dir is not null && !Directory.Exists(System.IO.Path.Combine(dir.FullName, ".git")) && !File.Exists(System.IO.Path.Combine(dir.FullName, ".git")))
            dir = dir.Parent;
        return dir is null ? null : TestCoverage.Compute(chain, TestCoverage.ScanFolder(dir.FullName));
    }
}
