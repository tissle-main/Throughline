using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Throughline.Core;

/// <summary>A test that marks the criterion it checks: [Trait("AC", "US-08/AC-2")] on a test method.</summary>
/// <param name="Test">"Namespace.Class.Method"; the namespace may be empty.</param>
public sealed record TestMarker(string Test, string Criterion, string File, int Line);

public static class TestOutcome
{
    public const string Passed = "passed", Failed = "failed", Skipped = "skipped", NotRun = "not-run";
}

/// <summary>A marked test and how it ended in the last run; <see cref="Outcome"/> is null when no run was given.</summary>
public sealed record CriterionTest(string Test, string File, int Line, string? Outcome);

/// <summary>
/// Tests as a link of the chain (spec: «Тести»): which tests check each criterion and how they ended, criteria
/// no test checks, and markers that name a criterion that does not exist.
/// </summary>
public sealed partial class TestCoverage
{
    public const string FileName = "throughline.tests.json";

    public required SortedDictionary<string, List<CriterionTest>> Criteria { get; init; }

    /// <summary>Criteria of planned stories that no test marks.</summary>
    public required IReadOnlyList<string> Untested { get; init; }

    /// <summary>Markers that name a criterion the document does not have.</summary>
    public required IReadOnlyList<TestMarker> Unknown { get; init; }

    public static TestCoverage Compute(Chain chain, IEnumerable<TestMarker> markers, IReadOnlyDictionary<string, string>? results = null)
    {
        var criteria = new SortedDictionary<string, List<CriterionTest>>(StringComparer.Ordinal);
        foreach (var key in chain.Criteria.Keys) criteria[key] = [];
        var unknown = new List<TestMarker>();
        foreach (var m in markers)
        {
            if (!criteria.TryGetValue(m.Criterion, out var list)) { unknown.Add(m); continue; }
            list.Add(new(m.Test, m.File, m.Line, results is null ? null : OutcomeOf(m.Test, results)));
        }
        return new TestCoverage
        {
            Criteria = criteria,
            Untested = [.. criteria.Where(c => c.Value.Count == 0 && !chain.IsDeferred(chain.Criteria[c.Key].Story)).Select(c => c.Key)],
            Unknown = unknown,
        };
    }

    /// <summary>A criterion is verified when it has tests and every one of them passed.</summary>
    public bool Verified(string criterion) =>
        Criteria.TryGetValue(criterion, out var tests) && tests.Count > 0 && tests.All(t => t.Outcome == TestOutcome.Passed);

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<CriterionTest> Failed => Criteria.Values.SelectMany(x => x).Where(t => t.Outcome == TestOutcome.Failed);

    // Results are named as the runner names them: "Ns.Class.Method" or "Ns.Class.Method(x: 1)" for a theory.
    private static string OutcomeOf(string test, IReadOnlyDictionary<string, string> results)
    {
        var parts = test.Split('.');
        var method = parts.Length >= 2 ? $"{parts[^2]}.{parts[^1]}" : test;   // "Class.Method"
        var outcomes = results.Where(r => r.Key == test || r.Key.EndsWith("." + method, StringComparison.Ordinal) || r.Key == method)
            .Select(r => r.Value).ToList();
        if (outcomes.Count == 0) return TestOutcome.NotRun;
        if (outcomes.Contains(TestOutcome.Failed)) return TestOutcome.Failed;
        return outcomes.All(o => o == TestOutcome.Skipped) ? TestOutcome.Skipped : TestOutcome.Passed;
    }

    /// <summary>
    /// Markers in C# source: every [Trait("AC", "US-08/AC-2")] before a method, with the class and the namespace
    /// around it. A test may check several criteria.
    /// </summary>
    public static IEnumerable<TestMarker> Scan(string file, string text)
    {
        var ns = "";
        var cls = "";
        var pending = new List<(string Criterion, int Line)>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (Namespace().Match(line) is { Success: true } n && ns.Length == 0) ns = n.Groups[1].Value;
            if (Class().Match(line) is { Success: true } c) cls = c.Groups[1].Value;
            foreach (Match t in Trait().Matches(line)) pending.Add((t.Groups[1].Value, i + 1));
            if (pending.Count > 0 && !line.TrimStart().StartsWith('[') && Method().Match(line) is { Success: true } m)
            {
                var name = string.Join('.', new[] { ns, cls, m.Groups[1].Value }.Where(x => x.Length > 0));
                foreach (var (criterion, at) in pending) yield return new(name, criterion, file, at);
                pending.Clear();
            }
        }
    }

    /// <summary>Markers in every .cs file under the folder, except build output (bin, obj); paths relative to it.</summary>
    public static List<TestMarker> ScanFolder(string folder)
    {
        var skip = new[] { "bin", "obj", ".git", "node_modules" };
        return [.. Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(folder, f).Replace('\\', '/').Split('/').Any(skip.Contains))
            .Order(StringComparer.Ordinal)
            .SelectMany(f => Scan(Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText(f)))];
    }

    /// <summary>Outcomes from a .trx file of dotnet test (--logger trx): test name → passed, failed or skipped.</summary>
    public static Dictionary<string, string> ReadTrx(string xml)
    {
        var results = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "UnitTestResult"))
        {
            var name = (string?)r.Attribute("testName");
            if (name is null) continue;
            name = name.IndexOf('(') is var p and > 0 ? name[..p] : name;
            var outcome = ((string?)r.Attribute("outcome"))?.ToLowerInvariant() switch
            {
                "passed" => TestOutcome.Passed,
                "failed" or "error" or "timeout" or "aborted" => TestOutcome.Failed,
                _ => TestOutcome.Skipped,
            };
            // A theory runs many times under one name: one failure fails it.
            results[name] = results.TryGetValue(name, out var was) && was == TestOutcome.Failed ? was : outcome;
        }
        return results;
    }

    /// <summary>The coverage for the summary of a CI step; done tasks whose criteria have no test are drift.</summary>
    public string ToMarkdown(Chain chain, ProjectState? state = null)
    {
        var sb = new StringBuilder();
        var tested = Criteria.Count(c => c.Value.Count > 0);
        sb.AppendLine("## Тести критеріїв");
        sb.AppendLine();
        sb.AppendLine($"Критерії з тестами: {tested} з {Criteria.Count}. Позначка тесту: `[Trait(\"AC\", \"US-08/AC-2\")]`.");
        var failed = Failed.ToList();
        if (failed.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Тести не пройшли**");
            sb.AppendLine();
            foreach (var (key, tests) in Criteria)
                foreach (var t in tests.Where(t => t.Outcome == TestOutcome.Failed)) sb.AppendLine($"- {key}: {t.Test} ({t.File}:{t.Line})");
        }
        if (Unknown.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Позначки на критерії, яких немає**");
            sb.AppendLine();
            foreach (var m in Unknown) sb.AppendLine($"- {m.Criterion}: {m.Test} ({m.File}:{m.Line})");
        }
        if (state is not null)
        {
            var drift = state.Tasks.Where(t => t.Value.State == TaskState.Done && chain.Tasks.ContainsKey(t.Key))
                .SelectMany(t => (chain.Tasks[t.Key].Covers ?? []).Where(c => Untested.Contains(c)).Select(c => (Task: t.Key, Criterion: c))).ToList();
            if (drift.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("**Зроблено без тестів** — задачу завершено, а її критерій ніщо не перевіряє");
                sb.AppendLine();
                foreach (var d in drift) sb.AppendLine($"- {d.Task}: {d.Criterion}");
            }
        }
        if (Untested.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Без тестів: {string.Join(", ", Untested.Take(20))}{(Untested.Count > 20 ? $" і ще {Untested.Count - 20}" : "")}.");
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)")]
    private static partial Regex Namespace();

    [GeneratedRegex(@"\b(?:class|record)\s+(\w+)")]
    private static partial Regex Class();

    [GeneratedRegex(@"Trait\(\s*""AC""\s*,\s*""([^""]+)""\s*\)")]
    private static partial Regex Trait();

    // A method declaration: an access modifier or "void"/"Task" before a name and "(".
    [GeneratedRegex(@"^\s*(?:(?:public|internal|private|protected|static|async|override|virtual)\s+)*(?:void|Task|ValueTask|[\w<>\[\],.?]+)\s+(\w+)\s*\(")]
    private static partial Regex Method();
}
