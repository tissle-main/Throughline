using System.Text.Json;
using Throughline.Git;
using Throughline.Core;
using Throughline.Yaml;

// throughline check <path>          — перевірка документа; код 1, якщо є помилки.
// throughline impact <base> <head>  — аналіз впливу між двома версіями (Markdown у stdout).
// throughline state <path> [<out>]  — стан робіт з історії git поточної гілки (Markdown у stdout, JSON у <out>).
// throughline tests <path> <src> [--trx <файл чи тека>]... [--out <json>]
//                                   — тести критеріїв: позначки [Trait("AC", "US-08/AC-2")] у коді <src> і результати .trx.
// throughline pr <base> <head> [--branch <гілка>] [--commits <діапазон>] [--src <код>] [--trx <файл чи тека>]...
//                                   — коментар до PR (Markdown у stdout): вплив, задачі PR, стан після злиття, тести.
//                                     Стан рахується на коміті, де запущено: у CI це злиття PR із базовою гілкою.
// throughline codeowners <path> [--out <файл>] [--check]
//                                   — CODEOWNERS з графа: власники файлів документа за посадами з team. Запускати з кореня
//                                     репозиторію; пише частину між «# >>> throughline» і «# <<< throughline» у
//                                     .github/CODEOWNERS (решту файла не чіпає). --check: код 1, якщо файл не відповідає документу.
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
    case ["pr", var before, var after, .. var rest]:
        return PullRequestComment(before, after, rest);
    case ["codeowners", var path, .. var rest]:
        return Owners(path, rest);
    default:
        Console.Error.WriteLine("""
            Використання:
              throughline check <файл або тека>
              throughline impact <base> <head>
              throughline state <файл або тека> [<куди писати JSON>]
              throughline tests <файл або тека> <тека з кодом тестів> [--trx <файл чи тека>]... [--out <JSON>]
              throughline pr <base> <head> [--branch <гілка>] [--commits <діапазон>] [--src <тека з кодом>] [--trx <файл чи тека>]...
              throughline codeowners <файл або тека> [--out <файл CODEOWNERS>] [--check]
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
    var branchList = git.Branches();
    var state = ProjectState.Compute(now.Document, git.Read(now.Document), branchList, git.StoryBranchCloses(now.Document, branchList));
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

    var coverage = Coverage(now.Chain, source, trx);
    console.Write(coverage.ToMarkdown(now.Chain, GitHistory.StateOf(path, now.Document)));
    if (output is not null)
        File.WriteAllText(output, JsonSerializer.Serialize(coverage, new JsonSerializerOptions(DocumentJson.WriteOptions) { WriteIndented = true }));
    // A failed test of a criterion fails the step; missing tests are warnings.
    return coverage.Failed.Any() ? 1 : 0;
}

int PullRequestComment(string beforePath, string afterPath, string[] options)
{
    string? branch = null, commits = null, source = null;
    var trx = new List<string>();
    for (var i = 0; i + 1 < options.Length; i += 2)
        switch (options[i])
        {
            case "--branch": branch = options[i + 1]; break;
            case "--commits": commits = options[i + 1]; break;
            case "--src": source = options[i + 1]; break;
            case "--trx": trx.Add(options[i + 1]); break;
            default:
                Console.Error.WriteLine($"Невідомий параметр {options[i]}.");
                return 2;
        }

    var head = Load(afterPath);
    if (head.Chain is null || head.Document is null || !head.Success)
    {
        console.Write(PullRequestReport.ToMarkdown(head, null, null, null, null));
        return 0;
    }
    var before = File.Exists(beforePath) || Directory.Exists(beforePath) ? Load(beforePath).Document : null;
    var impact = Impact.Compare(before ?? new ThroughlineDocument(), head.Document);

    ProjectState? stateBefore = null, stateAfter = null;
    var messages = new List<string>();
    try
    {
        var git = new GitHistory(afterPath);
        var steps = git.Read(head.Document);
        var branches = git.Branches();
        stateAfter = ProjectState.Compute(head.Document, steps, branches);
        if (steps.Count > 0) stateBefore = ProjectState.Compute(head.Document, [.. steps.Take(steps.Count - 1)], branches);
        if (commits is not null) messages.AddRange(git.Messages(commits));
    }
    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
    {
        Console.Error.WriteLine($"Стан із git недоступний: {e.Message}");
    }

    var tests = source is null ? null : Coverage(head.Chain, source, trx);
    var work = PullRequestReport.Analyze(head.Chain, new PullRequest(branch, messages), stateBefore, stateAfter, tests, !impact.IsEmpty);
    console.Write(PullRequestReport.ToMarkdown(head, impact, work, stateAfter, tests));
    // The comment is posted whatever it says; check and tests fail the build on their own.
    return 0;
}

int Owners(string path, string[] options)
{
    var output = Path.Combine(".github", "CODEOWNERS");
    var check = false;
    for (var i = 0; i < options.Length; i++)
    {
        if (options[i] == "--check") check = true;
        else if (options[i] == "--out" && i + 1 < options.Length) output = options[++i];
    }
    var now = Load(path);
    if (!now.Success || now.Document is null)
    {
        console.WriteLine($"Документ у {path} має помилки, CODEOWNERS не складено.");
        return 1;
    }
    // Paths in CODEOWNERS start at the root of the repository: the tool runs there.
    var location = Path.GetRelativePath(Directory.GetCurrentDirectory(), Path.GetFullPath(path)).Replace('\\', '/');
    if (location.StartsWith("..", StringComparison.Ordinal))
    {
        console.WriteLine($"Документ {path} лежить поза поточною текою: запускайте з кореня репозиторію.");
        return 2;
    }
    var result = CodeOwners.Build(now.Document, location == "." ? "" : location, Directory.Exists(path));
    foreach (var gap in result.Gaps) console.WriteLine($"попередження — {gap}");
    var existing = File.Exists(output) ? File.ReadAllText(output) : null;
    var merged = CodeOwners.Merge(existing, CodeOwners.Block(result, location));
    if (check)
    {
        if (existing?.Replace("\r\n", "\n") == merged)
        {
            console.WriteLine($"{output} відповідає документу.");
            return 0;
        }
        console.WriteLine($"{output} не відповідає документу. Оновіть: throughline codeowners {path}");
        return 1;
    }
    if (Path.GetDirectoryName(output) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
    File.WriteAllText(output, merged);
    console.WriteLine($"Записано {output}; рядків власників: {result.Rules.Count}.");
    return 0;
}

static TestCoverage Coverage(Chain chain, string source, IReadOnlyList<string> trx)
{
    var results = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var file in trx.SelectMany(t => Directory.Exists(t) ? Directory.EnumerateFiles(t, "*.trx", SearchOption.AllDirectories) : File.Exists(t) ? new[] { t } : Enumerable.Empty<string>()))
        foreach (var (name, outcome) in TestCoverage.ReadTrx(File.ReadAllText(file)))
            results[name] = results.TryGetValue(name, out var was) && was == TestOutcome.Failed ? was : outcome;
    return TestCoverage.Compute(chain, TestCoverage.ScanFolder(source), trx.Count > 0 ? results : null);
}

static LoadResult Load(string path) => DocumentYaml.LoadPath(path);
