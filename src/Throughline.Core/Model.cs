using System.Text.Json.Serialization;

namespace Throughline.Core;

/// <summary>
/// A throughline/1 file: the chain sources → vision and goals | requirements → user stories → acceptance criteria → tasks.
/// Properties map to snake_case keys (see <see cref="DocumentJson"/>). There are no dates, durations or status:
/// state comes from git.
/// </summary>
public sealed class ThroughlineDocument
{
    public const string CurrentFormat = "throughline/1";

    public string? Format { get; set; }
    public List<Source>? Sources { get; set; }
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

/// <summary>
/// An input document — a specification, a letter, meeting notes — that goals, requirements and decisions come from.
/// Never edited: a new version is a new source that <see cref="Replaces"/> the old one.
/// </summary>
public sealed class Source
{
    public string? Id { get; set; }
    public string? Title { get; set; }

    /// <summary>The kind in a word: a specification, a letter, a meeting.</summary>
    public string? Kind { get; set; }

    /// <summary>From whom and when.</summary>
    public string? From { get; set; }

    /// <summary>The file, relative to the root of the document, usually in sources/.</summary>
    public string? File { get; set; }

    /// <summary>The source this one is a new version of.</summary>
    public string? Replaces { get; set; }

    /// <summary>Parts of a large source, each with its own id to refer to.</summary>
    public List<SourcePart>? Parts { get; set; }
}

/// <summary>A part of a source, such as a section of a specification kept as its own file.</summary>
public sealed class SourcePart
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? File { get; set; }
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

/// <summary>What the product must achieve; reached when the stories that serve it are accepted.</summary>
public sealed class Goal
{
    public string? Id { get; set; }
    public string? Text { get; set; }
    public string? Priority { get; set; }

    /// <summary>Sources (or parts of them) the goal comes from.</summary>
    public List<string>? Sources { get; set; }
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

    /// <summary>Sources (or parts of them) the requirement comes from.</summary>
    public List<string>? Sources { get; set; }

    /// <summary>Only for <see cref="Quality"/>: a number or condition that can be measured.</summary>
    public string? Target { get; set; }
}

/// <summary>What a role wants and why; kept by its owner. One branch and one PR, checked by QA as a whole; done through its tasks.</summary>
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

    /// <summary>Stories that must be accepted before this one can start.</summary>
    public List<string>? After { get; set; }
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

    /// <summary>Examples "given → result" that take the ambiguity out of the text.</summary>
    public List<string>? Examples { get; set; }
}

/// <summary>
/// How to do it: one task, one branch, one PR into the branch of its story. Kept by whoever does it. A task covers
/// criteria of one story; the tasks of a story run in parallel.
/// </summary>
public sealed class WorkTask
{
    public string? Id { get; set; }
    public string? Title { get; set; }

    /// <summary>Criteria the task makes true: "US-08/AC-2", all of one story.</summary>
    public List<string>? Covers { get; set; }
    public List<TaskStep>? Steps { get; set; }

    /// <summary>The story of the task: the story of its first criterion.</summary>
    [JsonIgnore]
    public string? Story => Covers is { Count: > 0 } c && c[0].IndexOf('/') is var i and > 0 ? c[0][..i] : null;
}

/// <summary>A point of a task: what to do and, if needed, a description detailed enough to do it.</summary>
[JsonConverter(typeof(TaskStepConverter))]
public sealed record TaskStep
{
    public string? Text { get; set; }
    public string? Details { get; set; }

    public static implicit operator TaskStep(string text) => new() { Text = text };
}

/// <summary>A step is a string, or text with details.</summary>
public sealed class TaskStepConverter : JsonConverter<TaskStep>
{
    public override TaskStep? Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType == System.Text.Json.JsonTokenType.String) return new TaskStep { Text = reader.GetString() };
        if (reader.TokenType != System.Text.Json.JsonTokenType.StartObject)
            throw new System.Text.Json.JsonException("Пункт задачі — рядок або text з details.");
        var step = new TaskStep();
        while (reader.Read() && reader.TokenType != System.Text.Json.JsonTokenType.EndObject)
        {
            var name = reader.GetString();
            reader.Read();
            switch (name)
            {
                case "text": step.Text = reader.TokenType == System.Text.Json.JsonTokenType.Null ? null : reader.GetString(); break;
                case "details": step.Details = reader.TokenType == System.Text.Json.JsonTokenType.Null ? null : reader.GetString(); break;
                default: throw new System.Text.Json.JsonException($"Невідоме поле пункту задачі: {name}.");
            }
        }
        return step;
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, TaskStep value, System.Text.Json.JsonSerializerOptions options)
    {
        if (string.IsNullOrEmpty(value.Details)) { writer.WriteStringValue(value.Text); return; }
        writer.WriteStartObject();
        writer.WriteString("text", value.Text);
        writer.WriteString("details", value.Details);
        writer.WriteEndObject();
    }
}

/// <summary>
/// A question neither the vision, the requirements nor the sources answer, kept as a short decision record: the question and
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

    /// <summary>Where the answer comes from: a letter, meeting notes.</summary>
    public List<string>? Sources { get; set; }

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
