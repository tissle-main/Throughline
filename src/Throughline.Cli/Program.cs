using System.Text.Json;
using Throughline.Git;
using Throughline.Core;
using Throughline.Yaml;

// throughline check <path>          — перевірка документа; код 1, якщо є помилки.
// throughline impact <base> <head>  — аналіз впливу між двома версіями (Markdown у stdout).
// throughline state <path> [<out>]  — стан робіт з історії git поточної гілки (Markdown у stdout, JSON у <out>).
// throughline tests <path> <src> [--trx <файл чи тека>]... [--out <json>]
//                                   — тести критеріїв: позначки [Trait("AC", "US-08/AC-2")] у коді <src> і результати .trx.
// <path> — файл (*.thrln) або тека (.throughline/).

var console = Console.Out;
switch (args)
{
    case ["check", var path]:
        return Check(path);
    case ["impact", var before, var after]:
        return Compare(before, after);
    case ["state", var path]:
        return State(path, null);
    case ["state", var path, var output]:
        return State(path, output);
    case ["tests", var path, var source, .. var rest]:
        return Tests(path, source, rest);
    default:
        Console.Error.WriteLine("""
            Використання:
              throughline check <файл або тека>
              throughline impact <base> <head>
              throughline state <файл або тека> [<куди писати JSON>]
              throughline tests <файл або тека> <тека з кодом тестів> [--trx <файл чи тека>]... [--out <JSON>]
            """);
        return 2;
}

int Check(string path)
{
    var r = Load(path);
    foreach (var d in r.Diagnostics.Items) console.WriteLine($"{(d.Severity == Severity.Error ? "помилка" : "попередження")} {d.Code} — {d}");
    console.WriteLine($"Помилок: {r.Diagnostics.Errors.Count()}, попереджень: {r.Diagnostics.Warnings.Count()}.");
    return r.Success ? 0 : 1;
}

int Compare(string beforePath, string afterPath)
{
    var after = Load(afterPath);
    if (!after.Success || after.Document is null)
    {
        console.WriteLine("## Аналіз впливу");
        console.WriteLine();
        console.WriteLine($"Документ у {afterPath} має помилки, аналіз неможливий:");
        console.WriteLine();
        foreach (var d in after.Diagnostics.Errors) console.WriteLine($"- `{d.Code}` {d}");
        return 1;
    }
    // A document that did not exist before is compared with an empty one: everything in it is new.
    var before = File.Exists(beforePath) || Directory.Exists(beforePath) ? Load(beforePath).Document : null;
    console.Write(Impact.ToMarkdown(Impact.Compare(before ?? new ThroughlineDocument(), after.Document)));
    return 0;
}

int State(string path, string? output)
{
    var now = Load(path);
    if (!now.Success || now.Document is null || now.Chain is null)
    {
        console.WriteLine($"Документ у {path} має помилки, стан не обчислено.");
        return 1;
    }
    var git = new GitHistory(path);
    var state = ProjectState.Compute(now.Document, git.Read(now.Document), git.Branches());
    console.Write(state.ToMarkdown(now.Chain));
    if (output is not null)
        File.WriteAllText(output, JsonSerializer.Serialize(state, new JsonSerializerOptions(DocumentJson.WriteOptions) { WriteIndented = true }));
    return 0;
}

int Tests(string path, string source, string[] options)
{
    var now = Load(path);
    if (!now.Success || now.Document is null || now.Chain is null)
    {
        console.WriteLine($"Документ у {path} має помилки, тести не зіставлено.");
        return 1;
    }
    string? output = null;
    var trx = new List<string>();
    for (var i = 0; i + 1 < options.Length; i += 2)
        switch (options[i])
        {
            case "--trx": trx.Add(options[i + 1]); break;
            case "--out": output = options[i + 1]; break;
            default:
                Console.Error.WriteLine($"Невідомий параметр {options[i]}.");
                return 2;
        }

    var results = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var file in trx.SelectMany(t => Directory.Exists(t) ? Directory.EnumerateFiles(t, "*.trx", SearchOption.AllDirectories) : File.Exists(t) ? new[] { t } : Enumerable.Empty<string>()))
        foreach (var (name, outcome) in TestCoverage.ReadTrx(File.ReadAllText(file)))
            results[name] = results.TryGetValue(name, out var was) && was == TestOutcome.Failed ? was : outcome;

    var coverage = TestCoverage.Compute(now.Chain, TestCoverage.ScanFolder(source), trx.Count > 0 ? results : null);
    console.Write(coverage.ToMarkdown(now.Chain, GitHistory.StateOf(path, now.Document)));
    if (output is not null)
        File.WriteAllText(output, JsonSerializer.Serialize(coverage, new JsonSerializerOptions(DocumentJson.WriteOptions) { WriteIndented = true }));
    // A failed test of a criterion fails the step; missing tests are warnings.
    return coverage.Failed.Any() ? 1 : 0;
}

static LoadResult Load(string path) => DocumentYaml.LoadPath(path);
