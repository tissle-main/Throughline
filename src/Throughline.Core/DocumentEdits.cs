namespace Throughline.Core;

/// <summary>
/// Edits that keep a document consistent: renaming an id also renames every reference to it,
/// so an editor (a person or an agent) does not leave dangling links behind.
/// </summary>
public static class DocumentEdits
{
    private static void Replace(List<string>? list, string from, string to)
    {
        if (list is null) return;
        for (var i = 0; i < list.Count; i++)
            if (list[i] == from) list[i] = to;
    }

    public static void RenameRole(ThroughlineDocument doc, string from, string to)
    {
        foreach (var r in doc.Vision?.Roles ?? []) if (r.Id == from) r.Id = to;
        foreach (var s in doc.Stories ?? []) if (s.As == from) s.As = to;
    }

    public static void RenameGoal(ThroughlineDocument doc, string from, string to)
    {
        foreach (var g in doc.Vision?.Goals ?? []) if (g.Id == from) g.Id = to;
        foreach (var s in doc.Stories ?? []) Replace(s.Goals, from, to);
        foreach (var r in doc.Requirements ?? []) Replace(r.Goals, from, to);
        Replace(doc.Scope?.Later, from, to);
    }

    public static void RenameRequirement(ThroughlineDocument doc, string from, string to)
    {
        foreach (var r in doc.Requirements ?? []) if (r.Id == from) r.Id = to;
        foreach (var s in doc.Stories ?? [])
            foreach (var a in s.Acceptance ?? []) Replace(a.Checks, from, to);
        foreach (var t in doc.Tasks ?? []) Replace(t.Requirements, from, to);
    }

    public static void RenameDecision(ThroughlineDocument doc, string from, string to)
    {
        foreach (var x in doc.Decisions ?? [])
        {
            if (x.Id == from) x.Id = to;
            if (x.Supersedes == from) x.Supersedes = to;
        }
        foreach (var s in doc.Stories ?? []) Replace(s.Decisions, from, to);
        foreach (var t in doc.Tasks ?? []) Replace(t.Decisions, from, to);
    }

    /// <summary>
    /// Records the choice of an open decision with why and what follows. A decision already taken is not
    /// changed here: a new one replaces it (supersedes), so the history of the choice stays in the document.
    /// </summary>
    /// <returns>False if there is no such open decision or the choice is empty.</returns>
    public static bool Decide(ThroughlineDocument doc, string id, string choice, string? rationale, string? consequences)
    {
        var d = doc.Decisions?.FirstOrDefault(x => x.Id == id);
        if (d is null || !d.IsOpen || string.IsNullOrWhiteSpace(choice)) return false;
        d.Choice = choice.Trim();
        d.Rationale = string.IsNullOrWhiteSpace(rationale) ? null : rationale.Trim();
        d.Consequences = string.IsNullOrWhiteSpace(consequences) ? null : consequences.Trim();
        return true;
    }

    public static void RenameDod(ThroughlineDocument doc, string from, string to)
    {
        foreach (var x in doc.DefinitionOfDone ?? []) if (x.Id == from) x.Id = to;
        foreach (var t in doc.Tasks ?? []) Replace(t.Dod, from, to);
    }

    /// <summary>Renames a story; its criteria are referred to as "US-08/AC-1", so the covers of tasks follow.</summary>
    public static void RenameStory(ThroughlineDocument doc, string from, string to)
    {
        foreach (var s in doc.Stories ?? []) if (s.Id == from) s.Id = to;
        var prefix = from + "/";
        foreach (var t in doc.Tasks ?? [])
            if (t.Covers is { } covers)
                for (var i = 0; i < covers.Count; i++)
                    if (covers[i].StartsWith(prefix, StringComparison.Ordinal)) covers[i] = to + "/" + covers[i][prefix.Length..];
    }

    /// <summary>Renames a task and the after lists that wait for it; PRs refer to it from git.</summary>
    public static void RenameTask(ThroughlineDocument doc, string from, string to)
    {
        foreach (var t in doc.Tasks ?? [])
        {
            if (t.Id == from) t.Id = to;
            Replace(t.After, from, to);
        }
    }

    /// <summary>Renames a criterion of a story and the "US-08/AC-1" covers that point at it.</summary>
    public static void RenameCriterion(ThroughlineDocument doc, Story story, string from, string to)
    {
        foreach (var a in story.Acceptance ?? []) if (a.Id == from) a.Id = to;
        foreach (var t in doc.Tasks ?? []) Replace(t.Covers, Chain.Key(story.Id, from), Chain.Key(story.Id, to));
    }

    /// <summary>A free id like "REQ-035" built from a prefix and the ids already taken.</summary>
    public static string NextId(IEnumerable<string?> taken, string prefix, int width = 3)
    {
        var set = taken.OfType<string>().ToHashSet();
        for (var n = 1; ; n++)
        {
            var id = prefix + n.ToString(new string('0', width), System.Globalization.CultureInfo.InvariantCulture);
            if (!set.Contains(id)) return id;
        }
    }
}
