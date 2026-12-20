namespace Throughline.Web;

/// <summary>
/// What the page shows: a tab (in the URL as ?tab=, the overview when absent) and the selected element, by key: "story:US-08", "task:T-12", "req:REQ-016",
/// "ac:US-08/AC-2", "goal:G-1", "role:user", "dec:DEC-02", "dod:DOD-1", "term:Активне бронювання" or "vision".
/// </summary>
public sealed record View(string Tab = View.OverviewTab, string? Node = null)
{
    public const string OverviewTab = "overview", DecisionsTab = "decisions", TasksTab = "tasks", ChecksTab = "checks", ClientTab = "client", PlanTab = "plan", LinksTab = "links", EditorTab = "editor";

    /// <summary>Screens for the people of the team; the rest are tools over the whole chain.</summary>
    public static readonly string[] Screens = [OverviewTab, DecisionsTab, TasksTab, ChecksTab, ClientTab], Tools = [PlanTab, LinksTab, EditorTab];

    public static readonly View None = new();

    public static string TabName(string tab) => tab switch { PlanTab => "План", EditorTab => "Редактор", LinksTab => "Зв'язки", DecisionsTab => "Рішення", TasksTab => "Задачі", ChecksTab => "Перевірка", ClientTab => "Для клієнта", _ => "Огляд" };

    public static (string Type, string Id) Split(string key) =>
        key.IndexOf(':') is var i and >= 0 ? (key[..i], key[(i + 1)..]) : (key, "");

    public string Describe() => Node is null ? TabName(Tab) : Split(Node) is (var type, "") ? Texts.NodeKind(type) : Split(Node).Id;
}

/// <summary>
/// The user's path through the chain, mirrored from browser history:
/// the URL holds the current view, this list remembers the neighbours to label Back and Forward.
/// </summary>
public sealed class Trail
{
    private readonly List<View> views = [View.None];
    private int index;

    public View? Previous => index > 0 ? views[index - 1] : null;
    public View? Next => index < views.Count - 1 ? views[index + 1] : null;

    public void Reset(View current)
    {
        views.Clear();
        views.Add(current);
        index = 0;
    }

    /// <summary>A new step forward: whatever was ahead is dropped, as in a browser.</summary>
    public void Push(View view)
    {
        views.RemoveRange(index + 1, views.Count - index - 1);
        views.Add(view);
        index++;
    }

    /// <summary>The browser moved through history on its own (Back, Forward, mouse buttons).</summary>
    public void Moved(View view)
    {
        if (Previous == view) index--;
        else if (Next == view) index++;
        else Reset(view);
    }
}
