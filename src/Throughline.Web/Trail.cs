namespace Throughline.Web;

/// <summary>
/// What the page shows: a tab (in the URL as ?tab=, the stories when absent) and the element whose page is open, by key:
/// "story:US-08", "task:T-12", "req:REQ-016", "dec:DEC-01", "src:SRC-01" or "goal:G-1" (a goal opens on the project page).
/// </summary>
public sealed record View(string Tab = View.StoriesTab, string? Node = null)
{
    public const string SourcesTab = "sources", ProjectTab = "project", RequirementsTab = "reqs", DecisionsTab = "decisions", StoriesTab = "stories", TasksTab = "tasks";

    /// <summary>The tabs in the order of the chain: where intent comes from, down to the work.</summary>
    public static readonly string[] Screens = [SourcesTab, ProjectTab, RequirementsTab, DecisionsTab, StoriesTab, TasksTab];

    public static readonly View None = new();

    public static string TabName(string tab) => tab switch
    {
        SourcesTab => "Джерела",
        ProjectTab => "Проєкт",
        RequirementsTab => "Вимоги",
        DecisionsTab => "Рішення",
        TasksTab => "Задачі",
        _ => "Історії",
    };

    /// <summary>The tab that shows an element's page.</summary>
    public static View Of(string key) => new(Split(key).Type switch
    {
        "src" => SourcesTab,
        "goal" or "role" => ProjectTab,
        "req" => RequirementsTab,
        "dec" => DecisionsTab,
        "task" => TasksTab,
        _ => StoriesTab,
    }, key);

    public static (string Type, string Id) Split(string key) =>
        key.IndexOf(':') is var i and >= 0 ? (key[..i], key[(i + 1)..]) : (key, "");

    public string Describe() => Node is null ? TabName(Tab) : Split(Node).Id;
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
