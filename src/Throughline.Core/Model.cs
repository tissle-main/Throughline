using System.Text.Json.Serialization;

namespace Throughline.Core;

/// <summary>
/// A throughline/1 file: the chain vision → user stories → acceptance criteria → tasks, with requirements beside it.
/// Properties map to snake_case keys (see <see cref="DocumentJson"/>). There are no dates, durations or status:
/// state comes from git.
/// </summary>
public sealed class ThroughlineDocument
{
    public const string CurrentFormat = "throughline/1";

    public string? Format { get; set; }
    public Vision? Vision { get; set; }
    public List<GlossaryTerm>? Glossary { get; set; }
    public Scope? Scope { get; set; }
    public List<Requirement>? Requirements { get; set; }
    public List<Story>? Stories { get; set; }
    public List<WorkTask>? Tasks { get; set; }
    public List<Decision>? Decisions { get; set; }
    public List<DodItem>? DefinitionOfDone { get; set; }
    public List<Convention>? Conventions { get; set; }
    public List<Person>? Team { get; set; }
}

/// <summary>Why the product exists: the root of the chain. Belongs to the product, not to one release.</summary>
public sealed class Vision
{
    public string? Product { get; set; }
    public string? Owner { get; set; }
    public string? Problem { get; set; }
    public string? Value { get; set; }
    public List<string>? OutOfScope { get; set; }
    public List<Role>? Roles { get; set; }
    public List<Goal>? Goals { get; set; }
}

/// <summary>Who uses the product; a story speaks for one role.</summary>
public sealed class Role
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Needs { get; set; }
}

/// <summary>What the product must achieve, and how to tell it did.</summary>
public sealed class Goal
{
    public string? Id { get; set; }
    public string? Text { get; set; }
    public string? Measure { get; set; }
    public string? Priority { get; set; }
}

/// <summary>One meaning for one word; the words in <see cref="Not"/> are not used as synonyms.</summary>
public sealed class GlossaryTerm
{
    public string? Term { get; set; }
    public string? Means { get; set; }
    public List<string>? Not { get; set; }
}

/// <summary>Goals put off for later; stories that serve only them are not planned.</summary>
public sealed class Scope
{
    public List<string>? Later { get; set; }
}

public static class Priority
{
    public const string Must = "must", Should = "should", Could = "could";
    public static readonly string[] All = [Must, Should, Could];

    /// <summary>Higher number, higher priority; unknown or none is 0.</summary>
    public static int Rank(string? p) => p switch { Must => 3, Should => 2, Could => 1, _ => 0 };
}

/// <summary>
/// What must stay true however the work is split into stories: a rule several stories share or one promised to
/// someone outside, a quality, a constraint, an interface. The id prefix follows the kind.
/// </summary>
public sealed class Requirement
{
    public const string Functional = "functional", Quality = "quality", Constraint = "constraint", Interface = "interface";

    public string? Id { get; set; }
    public string? Kind { get; set; }
    public string? Title { get; set; }
    public string? Text { get; set; }
    public string? Priority { get; set; }
    public List<string>? Goals { get; set; }
    public string? Source { get; set; }

    /// <summary>Only for <see cref="Quality"/>: a number or condition that can be measured.</summary>
    public string? Target { get; set; }
}

/// <summary>What a role wants and why; kept by its owner. Done through tasks only.</summary>
public sealed class Story
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Owner { get; set; }

    /// <summary>A role id from <see cref="Vision.Roles"/>.</summary>
    public string? As { get; set; }
    public string? Want { get; set; }
    public string? SoThat { get; set; }
    public List<string>? Goals { get; set; }
    public List<AcceptanceCriterion>? Acceptance { get; set; }
    public List<string>? Decisions { get; set; }
}

/// <summary>When the story is done. Its id is local to the story; from elsewhere it is "US-08/AC-2".</summary>
public sealed class AcceptanceCriterion
{
    public string? Id { get; set; }
    public string? Text { get; set; }

    /// <summary>Requirements this criterion verifies.</summary>
    public List<string>? Checks { get; set; }
}

/// <summary>How to do it: one task, one branch, one PR. Kept by whoever does it.</summary>
public sealed class WorkTask
{
    public string? Id { get; set; }
    public string? Title { get; set; }

    /// <summary>Criteria the task makes true: "US-08/AC-2", from any story.</summary>
    public List<string>? Covers { get; set; }

    /// <summary>Requirements that technical work serves when it covers no criterion.</summary>
    public List<string>? Requirements { get; set; }

    /// <summary>Definition of Done items the task provides, such as CI.</summary>
    public List<string>? Dod { get; set; }

    /// <summary>Tasks that must be done before this one can start.</summary>
    public List<string>? After { get; set; }
    public List<string>? Steps { get; set; }
    public string? DoneWhen { get; set; }
    public List<string>? Decisions { get; set; }
}

/// <summary>
/// A question neither the vision nor the requirements answer, kept as a short decision record: the question and
/// its context, the options, who decides, what was chosen and why. Open while <see cref="Choice"/> is empty.
/// A decision is never rewritten once work depends on it: a new decision <see cref="Supersedes"/> it.
/// </summary>
public sealed class Decision
{
    public string? Id { get; set; }
    public string? Question { get; set; }

    /// <summary>The context: why the question comes up and what is at stake.</summary>
    public string? Description { get; set; }
    public List<string>? Options { get; set; }
    public string? Owner { get; set; }

    /// <summary>Who decides when the owners of the work it touches do not agree.</summary>
    public string? EscalateTo { get; set; }

    [JsonPropertyName("decision")]
    public string? Choice { get; set; }

    /// <summary>Why this option was chosen over the others.</summary>
    public string? Rationale { get; set; }

    /// <summary>What follows from the choice: what becomes easier, harder, or has to be done.</summary>
    public string? Consequences { get; set; }

    /// <summary>The decision this one replaces; the replaced one stays as history.</summary>
    public string? Supersedes { get; set; }

    [JsonIgnore]
    public bool IsOpen => string.IsNullOrWhiteSpace(Choice);
}

/// <summary>A Definition of Done condition shared by all work.</summary>
public sealed class DodItem
{
    public string? Id { get; set; }
    public string? Text { get; set; }
}

/// <summary>
/// A rule of the project every piece of work follows: the stack, architectural boundaries, coding standards.
/// Context for people and coding agents, next to the Definition of Done; nothing in the chain refers to it.
/// </summary>
public sealed class Convention
{
    public string? Id { get; set; }
    public string? Text { get; set; }
}

/// <summary>
/// Who is who: a person of the project, their GitHub login and their posts in the team. Owners (owner, escalate_to)
/// name a post, not a person, so a new person changes the team alone.
/// </summary>
public sealed class Person
{
    public string? Name { get; set; }

    /// <summary>The GitHub login: approves pull requests (CODEOWNERS), sees their own questions on the site.</summary>
    public string? Github { get; set; }

    /// <summary>Posts in the team, the same words as in owner and escalate_to; not the users' roles of the vision.</summary>
    public List<string>? Roles { get; set; }
}
