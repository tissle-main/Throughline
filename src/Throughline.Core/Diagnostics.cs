namespace Throughline.Core;

public enum Severity { Error, Warning }

/// <param name="Code">Stable machine code, e.g. "unknown-ref".</param>
/// <param name="Path">Where in the document, e.g. "tasks[4].after".</param>
/// <param name="File">The file of a folder document the problem is in, e.g. "stories/US-08.thrln".</param>
public sealed record Diagnostic(Severity Severity, string Code, string Message, string? Path = null, string? File = null)
{
    public override string ToString() => (File, Path) switch
    {
        (null, null) => $"{Code}: {Message}",
        (null, _) => $"{Path}: {Message}",
        (_, null) => $"{File}: {Message}",
        _ => $"{File} ({Path}): {Message}",
    };
}

public sealed class Diagnostics
{
    private readonly List<Diagnostic> _items = [];
    public IReadOnlyList<Diagnostic> Items => _items;
    public IEnumerable<Diagnostic> Errors => _items.Where(d => d.Severity == Severity.Error);
    public IEnumerable<Diagnostic> Warnings => _items.Where(d => d.Severity == Severity.Warning);
    public bool HasErrors => _items.Any(d => d.Severity == Severity.Error);

    public void Error(string code, string message, string? path = null) => _items.Add(new(Severity.Error, code, message, path));
    public void Warning(string code, string message, string? path = null) => _items.Add(new(Severity.Warning, code, message, path));
    public void AddRange(IEnumerable<Diagnostic> items) => _items.AddRange(items);

    public void Add(Diagnostic item) => _items.Add(item);

    /// <summary>Names the file of every problem that has none yet, from its path in the document.</summary>
    public void AssignFiles(Func<string?, string?> fileOf)
    {
        for (var i = 0; i < _items.Count; i++)
            if (_items[i].File is null) _items[i] = _items[i] with { File = fileOf(_items[i].Path) };
    }
}
