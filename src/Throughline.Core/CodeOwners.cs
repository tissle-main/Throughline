using System.Text;

namespace Throughline.Core;

/// <summary>One line of CODEOWNERS: a path in the repository and who approves changes to it; no owners — nobody's approval is needed.</summary>
public sealed record OwnerRule(string Pattern, IReadOnlyList<string> Owners);

/// <summary>The lines for the document and what stops a post from getting an owner on GitHub.</summary>
public sealed record OwnersResult(IReadOnlyList<OwnerRule> Rules, IReadOnlyList<string> Gaps);

/// <summary>
/// CODEOWNERS from the graph (spec: «Зміни», CODEOWNERS): GitHub asks the owners of what a pull request changes
/// to approve it. The vision owner keeps the folder (vision, requirements, team), a story's owner its file,
/// decision owners the decisions; tasks are the executor's and need nobody's approval. Owners are posts;
/// the team (<see cref="ThroughlineDocument.Team"/>) gives the people and their GitHub logins.
/// </summary>
public static class CodeOwners
{
    /// <summary>The generated part of CODEOWNERS lies between these lines; the rest of the file is the team's own.</summary>
    public const string Begin = "# >>> throughline", End = "# <<< throughline";

    /// <param name="location">Where the document lies, from the root of the repository: "samples/roombooking", ".throughline" or "plan.thrln".</param>
    /// <param name="folder">The document is a folder, not one file.</param>
    public static OwnersResult Build(ThroughlineDocument doc, string location, bool folder)
    {
        var rules = new List<OwnerRule>();
        var gaps = new List<string>();
        if (doc.Team is not { Count: > 0 })
        {
            gaps.Add("Команди (team) немає: невідомо, хто з GitHub погоджує зміни.");
            return new(rules, gaps);
        }

        var asked = new HashSet<string>(StringComparer.Ordinal);
        List<string> Logins(IEnumerable<string?> posts)
        {
            var logins = new List<string>();
            foreach (var post in posts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!).Distinct())
            {
                var found = doc.Team.Where(p => p.Roles?.Contains(post) == true && !string.IsNullOrWhiteSpace(p.Github)).Select(p => "@" + p.Github!.Trim()).ToList();
                if (found.Count == 0 && asked.Add(post)) gaps.Add($"Посада «{post}»: у команді немає людини з логіном GitHub.");
                logins.AddRange(found);
            }
            return [.. logins.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        }

        var visionOwner = doc.Vision?.Owner;
        if (string.IsNullOrWhiteSpace(visionOwner)) gaps.Add("Власника бачення (vision.owner) не вказано: тека документа лишається без власника.");
        var root = "/" + Escape(location.Replace('\\', '/').Trim('/'));
        var main = Logins([visionOwner]);
        if (!folder)
        {
            if (main.Count > 0) rules.Add(new(root, main));
            return new(rules, gaps);
        }

        var dir = root == "/" ? "/" : root + "/";
        if (main.Count > 0) rules.Add(new(dir, main));
        // A line without owners would take the folder's owner away, so a post without logins keeps the folder's.
        var decisions = Logins((doc.Decisions ?? []).Select(x => x.Owner));
        if (decisions.Count > 0 && !decisions.SequenceEqual(main)) rules.Add(new($"{dir}{DocumentFolder.Decisions}", decisions));
        foreach (var s in (doc.Stories ?? []).OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            if (s.Id is null || string.IsNullOrWhiteSpace(s.Owner) || s.Owner == visionOwner) continue;
            var owners = Logins([s.Owner]);
            if (owners.Count > 0 && !owners.SequenceEqual(main)) rules.Add(new($"{dir}{DocumentFolder.Stories}{Escape(s.Id)}{DocumentFolder.Extension}", owners));
        }
        // How the work is done is the executor's: no approval (spec: «Зміни»).
        rules.Add(new($"{dir}{DocumentFolder.Tasks}", []));
        return new(rules, gaps);
    }

    /// <summary>The generated part of CODEOWNERS, between <see cref="Begin"/> and <see cref="End"/>.</summary>
    public static string Block(OwnersResult result, string location)
    {
        var sb = new StringBuilder();
        sb.Append(Begin).Append(" — згенеровано з документа ").Append(location.Replace('\\', '/'))
          .Append(" командою throughline codeowners; не правте вручну.\n");
        foreach (var gap in result.Gaps) sb.Append("# ").Append(gap).Append('\n');
        foreach (var rule in result.Rules)
            sb.Append(rule.Pattern).Append(rule.Owners.Count == 0 ? "" : " " + string.Join(' ', rule.Owners)).Append('\n');
        sb.Append(End).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// CODEOWNERS with the block put in: in place of the old one, or at the end, where it wins over the team's own
    /// lines for the same files (in CODEOWNERS the last matching line wins).
    /// </summary>
    public static string Merge(string? existing, string block)
    {
        var text = (existing ?? "").Replace("\r\n", "\n");
        var lines = text.Split('\n').ToList();
        var start = lines.FindIndex(l => l.StartsWith(Begin, StringComparison.Ordinal));
        var end = start < 0 ? -1 : lines.FindIndex(start, l => l.StartsWith(End, StringComparison.Ordinal));
        if (start >= 0 && end >= 0)
        {
            var before = string.Join('\n', lines.Take(start));
            var after = string.Join('\n', lines.Skip(end + 1));
            return (before.Length > 0 ? before + "\n" : "") + block + after;
        }
        if (text.Length == 0) return block;
        return text.TrimEnd('\n') + "\n\n" + block;
    }

    /// <summary>A space in a CODEOWNERS path is written with a backslash.</summary>
    private static string Escape(string path) => path.Replace(" ", "\\ ");
}
