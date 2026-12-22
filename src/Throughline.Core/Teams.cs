namespace Throughline.Core;

/// <summary>The people behind a post (spec: «Команда»): owner and escalate_to name posts, the team names the people.</summary>
public static class Teams
{
    /// <summary>Everyone in the team who holds the post, in the order of the team.</summary>
    public static IReadOnlyList<Person> Holding(IEnumerable<Person>? team, string post) =>
        [.. (team ?? []).Where(p => p.Roles?.Any(r => r.Trim() == post.Trim()) == true)];

    /// <summary>«Власник продукту (@maria-po, Ірина Бондар)»: a login mentions the person on GitHub, a name stands for one without; nobody — the post alone.</summary>
    public static string Who(string post, IReadOnlyList<Person> people) =>
        people.Count == 0 ? post
        : $"{post} ({string.Join(", ", people.Select(p => string.IsNullOrWhiteSpace(p.Github) ? p.Name : "@" + p.Github.Trim()))})";

    public static string Who(IEnumerable<Person>? team, string post) => Who(post, Holding(team, post));
}
