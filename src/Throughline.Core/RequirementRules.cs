namespace Throughline.Core;

/// <summary>
/// The four kinds of requirement and their id prefixes (spec: "Вимоги"). The JSON Schema states the same table.
/// </summary>
public static class RequirementRules
{
    public static readonly IReadOnlyList<(string Kind, string Prefix)> Kinds =
    [
        (Requirement.Functional, "REQ"),
        (Requirement.Quality, "NFR"),
        (Requirement.Constraint, "CON"),
        (Requirement.Interface, "INT"),
    ];

    public static string? PrefixOf(string? kind) => Kinds.FirstOrDefault(k => k.Kind == kind).Prefix;

    public static void Check(Requirement r, string path, Diagnostics d)
    {
        if (string.IsNullOrWhiteSpace(r.Title)) d.Error("required", "Потрібна назва вимоги (title).", path + ".title");
        if (string.IsNullOrWhiteSpace(r.Text)) d.Error("required", "Потрібне формулювання вимоги (text).", path + ".text");
        if (r.Kind is null)
        {
            d.Error("required", "Потрібен вид вимоги (kind): " + string.Join(", ", Kinds.Select(k => k.Kind)) + ".", path + ".kind");
            return;
        }
        if (PrefixOf(r.Kind) is not { } prefix)
        {
            d.Error("bad-kind", $"Невідомий вид вимоги «{r.Kind}». Можливі: {string.Join(", ", Kinds.Select(k => k.Kind))}.", path + ".kind");
            return;
        }
        if (r.Id is not null && !r.Id.StartsWith(prefix + "-", StringComparison.Ordinal))
            d.Error("id-prefix", $"Ідентифікатор вимоги виду {r.Kind} починається з {prefix}-, а не «{r.Id}».", path + ".id");
        if (r.Kind == Requirement.Quality && string.IsNullOrWhiteSpace(r.Target))
            d.Error("required", "Вимога якості потребує target: числа чи умови, яку можна виміряти.", path + ".target");
        if (r.Kind != Requirement.Quality && r.Target is not null)
            d.Error("requirement-field", "target буває лише у вимоги якості (quality).", path + ".target");
        if (r.Priority is not null && !Priority.All.Contains(r.Priority))
            d.Error("bad-value", $"Пріоритет «{r.Priority}» не з переліку: {string.Join(", ", Priority.All)}.", path + ".priority");
    }
}
