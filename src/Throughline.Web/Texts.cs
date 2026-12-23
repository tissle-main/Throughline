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

    public static string StoryState(string state) => state switch
    {
        Core.StoryState.Waiting => "чекає",
        Core.StoryState.Ready => "можна починати",
        Core.StoryState.InProgress => "в роботі",
        Core.StoryState.Check => "перевірка",
        Core.StoryState.Accepted => "прийнята",
        _ => state,
    };

    public static string StoryTone(string state) => state switch
    {
        Core.StoryState.Waiting => "warn",
        Core.StoryState.Ready => "act",
        Core.StoryState.InProgress => "act",
        Core.StoryState.Check => "info",
        Core.StoryState.Accepted => "ok",
        _ => "",
    };

    public static string TaskState(string state) => state switch
    {
        Core.TaskState.InProgress => "в роботі",
        Core.TaskState.Done => "завершена",
        _ => "не розпочата",
    };

    public static string TaskTone(string state) => state switch
    {
        Core.TaskState.InProgress => "act",
        Core.TaskState.Done => "ok",
        _ => "",
    };

    public static string RequirementState(string state) => state switch
    {
        Core.RequirementState.Uncovered => "не покрита",
        Core.RequirementState.Planned => "заплановано",
        Core.RequirementState.Partial => "частково",
        Core.RequirementState.Done => "виконана",
        _ => state,
    };

    public static string RequirementTone(string state) => state switch
    {
        Core.RequirementState.Uncovered => "err",
        Core.RequirementState.Partial => "act",
        Core.RequirementState.Done => "ok",
        _ => "",
    };
}
