namespace Throughline.Core;

public enum Severity { Error, Warning }

/// <param name="Code">Stable machine code, e.g. "unknown-ref".</param>
/// <param name="Path">Where in the file, e.g. "tasks[4].after" or an item id.</param>
public sealed record Diagnostic(Severity Severity, string Code, string Message, string? Path = null)
{
    public override string ToString() => Path is null ? $"{Code}: {Message}" : $"{Path}: {Message}";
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
}
