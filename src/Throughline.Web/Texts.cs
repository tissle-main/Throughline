using Throughline.Core;

namespace Throughline.Web;

/// <summary>Ukrainian names for the kinds of things in a file.</summary>
public static class Texts
{
    public static string KindName(string? kind) => kind switch
    {
        Requirement.Functional => "функціональна",
        Requirement.Quality => "якість",
        Requirement.Constraint => "обмеження",
        Requirement.Interface => "інтерфейс",
        null => "без виду",
        _ => kind,
    };

    /// <summary>Heading of a group of requirements of one kind.</summary>
    public static string KindGroup(string? kind) => kind switch
    {
        Requirement.Functional => "Функціональні",
        Requirement.Quality => "Якість",
        Requirement.Constraint => "Обмеження",
        Requirement.Interface => "Інтерфейси",
        _ => "Без виду",
    };

    public static string PriorityName(string? p) => p switch
    {
        Priority.Must => "Must",
        Priority.Should => "Should",
        Priority.Could => "Could",
        null => "",
        _ => p,
    };

    public static readonly IEnumerable<(string, string)> PriorityOptions =
        [(Priority.Must, "Must — без цього продукт не має сенсу"), (Priority.Should, "Should — важливо, але реліз можливий без цього"), (Priority.Could, "Could — якщо лишиться час")];

    public static readonly IEnumerable<(string, string)> KindOptions =
        RequirementRules.Kinds.Select(k => (k.Kind, $"{KindName(k.Kind)} ({k.Prefix}-)"));

    /// <summary>What a selection key names: "story:US-08" → "Історія".</summary>
    public static string NodeKind(string type) => type switch
    {
        "vision" => "Бачення",
        "role" => "Роль",
        "goal" => "Ціль",
        "term" => "Термін",
        "req" => "Вимога",
        "story" => "Історія",
        "ac" => "Критерій приймання",
        "task" => "Задача",
        "dec" => "Рішення",
        "dod" => "Definition of Done",
        "conv" => "Правило проєкту",
        _ => "",
    };
}
