namespace Throughline.Core;

/// <summary>An open decision the person answers: as its owner, or as whoever decides when owners disagree.</summary>
/// <param name="Escalated">The person is asked through <see cref="Decision.EscalateTo"/>, not as the owner.</param>
/// <param name="Held">Unfinished tasks it holds back, those that wait for them included.</param>
public sealed record InboxDecision(string Decision, bool Escalated, int Held);

/// <summary>Finished work in the person's story that a later change made suspect: redo it as a new task, or confirm it still holds.</summary>
public sealed record InboxSuspect(string Story, string Task, string Key);

/// <summary>
/// What waits for one person of the team (spec: «Команда»): open decisions of their posts and suspect links
/// in the stories they own; and the screen to open for them. Computed from the chain and, when there is one, the state from git.
/// </summary>
public sealed class Inbox
{
    public required Person Person { get; init; }

    /// <summary>Open decisions, most held work first.</summary>
    public required IReadOnlyList<InboxDecision> Decisions { get; init; }

    /// <summary>Suspect links in the person's stories, in the order of the state.</summary>
    public required IReadOnlyList<InboxSuspect> Suspect { get; init; }

    /// <summary>The person owns something: the vision, a story or a decision.</summary>
    public required bool Owns { get; init; }

    /// <summary>The person only decides escalations: the client, as a rule.</summary>
    public required bool OnlyEscalations { get; init; }

    public int Count => Decisions.Count + Suspect.Count;

    /// <summary>The person of the team with this GitHub login, case ignored; null if there is none.</summary>
    public static Person? Find(ThroughlineDocument doc, string? login) =>
        string.IsNullOrWhiteSpace(login) ? null
        : doc.Team?.FirstOrDefault(p => string.Equals(p.Github?.Trim(), login.Trim(), StringComparison.OrdinalIgnoreCase));

    public static Inbox For(Chain chain, Person person, ProjectState? state = null)
    {
        var posts = new HashSet<string>((person.Roles ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()), StringComparer.Ordinal);
        bool Holds(string? post) => post is not null && posts.Contains(post.Trim());
        var doc = chain.Document;
        var visionOwner = doc.Vision?.Owner;

        var held = Overview.Compute(chain, state).Blockers.ToDictionary(b => b.Decision, b => b.Held);
        var ids = (doc.Decisions ?? []).Select(d => d.Id).OfType<string>().Distinct().Where(chain.Decisions.ContainsKey).ToList();
        var decisions = ids.Where(d => chain.Decisions[d].IsOpen && !chain.SupersededBy.ContainsKey(d))
            .Select(d => chain.Decisions[d] is var dec && Holds(dec.Owner) ? new InboxDecision(d, false, held.GetValueOrDefault(d))
                : Holds(dec.EscalateTo) ? new InboxDecision(d, true, held.GetValueOrDefault(d)) : null)
            .OfType<InboxDecision>()
            .OrderByDescending(d => d.Held).ThenBy(d => ids.IndexOf(d.Decision)).ToList();

        // A story without an owner is the vision owner's, as in the impact analysis.
        bool Mine(Story s) => Holds(s.Owner ?? visionOwner);
        var suspect = new List<InboxSuspect>();
        foreach (var link in state?.Suspect ?? [])
        {
            if (!chain.Tasks.TryGetValue(link.Task, out var task)) continue;
            foreach (var story in chain.StoriesOf(task).Where(Mine))
                if (story.Id is { } id && !suspect.Any(x => x.Story == id && x.Task == link.Task && x.Key == link.Key))
                    suspect.Add(new(id, link.Task, link.Key));
        }

        var owns = Holds(visionOwner) || (doc.Stories ?? []).Any(s => Holds(s.Owner)) || (doc.Decisions ?? []).Any(d => Holds(d.Owner));
        var escalations = (doc.Decisions ?? []).Any(d => Holds(d.EscalateTo));
        return new Inbox
        {
            Person = person,
            Decisions = decisions,
            Suspect = suspect,
            Owns = owns,
            OnlyEscalations = escalations && !owns,
        };
    }
}
