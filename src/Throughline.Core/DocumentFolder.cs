using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Throughline.Core;

/// <summary>
/// A document kept as a folder (spec: "Зберігання"): project.thrln, sources.thrln, requirements.thrln,
/// decisions.thrln, team.thrln, one file per story in stories/ and one per task in tasks/; the sources themselves
/// lie in sources/ and are not read. The files are put together into one document and
/// checked as one; every problem names its file.
/// </summary>
public static partial class DocumentFolder
{
    /// <summary>Every file of a document ends so: one file (roombooking.thrln) or the files of a folder.</summary>
    public const string Extension = ".thrln";

    public const string Project = "project" + Extension, Sources = "sources" + Extension, Requirements = "requirements" + Extension,
        Decisions = "decisions" + Extension, Team = "team" + Extension;
    public const string Stories = "stories/", Tasks = "tasks/";

    /// <summary>The folder of the source documents themselves: any format, never read as part of the document.</summary>
    public const string SourceFiles = "sources/";

    private static readonly string[] Lists = ["sources", "requirements", "decisions", "team", "stories", "tasks"];

    /// <summary>The files look like a folder document rather than one file.</summary>
    public static bool IsFolder(IEnumerable<string> paths) =>
        Normalize(paths.ToList()).Any(p => p is Project or Sources or Requirements or Decisions or Team || p.StartsWith(Stories, StringComparison.Ordinal) || p.StartsWith(Tasks, StringComparison.Ordinal));

    /// <summary>
    /// Paths relative to the folder with "/" as separator. A picked folder brings its own name first
    /// (".throughline/project.thrln"); that common first part is dropped.
    /// </summary>
    public static List<string> Normalize(List<string> paths)
    {
        var clean = paths.Select(p => p.Replace('\\', '/').TrimStart('/')).ToList();
        if (clean.Count > 0 && !clean.Contains(Project) && clean.All(p => p.Contains('/')))
        {
            var first = clean[0][..(clean[0].IndexOf('/') + 1)];
            if (clean.All(p => p.StartsWith(first, StringComparison.Ordinal))) clean = clean.Select(p => p[first.Length..]).ToList();
        }
        return clean;
    }

    /// <summary>
    /// Loads a folder document. Files are given by their path and their content as JSON (the YAML front end converts
    /// YAML first); a null content is a file whose syntax error is already in the diagnostics.
    /// </summary>
    public static LoadResult Load(IReadOnlyList<(string Path, string? Json)> files, Diagnostics d)
    {
        var paths = Normalize(files.Select(f => f.Path).ToList());
        var ordered = files.Select((f, i) => (Path: paths[i], f.Json)).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();

        var root = new JsonObject();
        var stories = new JsonArray();
        var tasks = new JsonArray();
        var storyFiles = new List<string>();
        var taskFiles = new List<string>();
        var seenProject = false;
        string? sourcesFile = null, requirementsFile = null, decisionsFile = null, teamFile = null;

        foreach (var (path, json) in ordered)
        {
            if (path.StartsWith(SourceFiles, StringComparison.Ordinal)) continue;
            if (json is null)
            {
                if (path == Project) seenProject = true;
                continue;
            }
            JsonNode? node;
            try { node = JsonNode.Parse(json); }
            catch (System.Text.Json.JsonException ex) { d.Add(new(Severity.Error, "syntax", ex.Message, null, path)); continue; }
            if (node is not JsonObject obj)
            {
                d.Add(new(Severity.Error, "syntax", "Файл має містити об'єкт (ключі й значення).", null, path));
                continue;
            }

            switch (Kind(path))
            {
                case "project":
                    seenProject = true;
                    foreach (var (key, value) in obj.ToList())
                    {
                        if (Lists.Contains(key))
                        {
                            d.Add(new(Severity.Error, "unknown-file", $"{key} живе в окремому файлі, а не в {Project}.", key, path));
                            continue;
                        }
                        obj.Remove(key);
                        root[key] = value;
                    }
                    break;
                case "sources" or "requirements" or "decisions" or "team":
                    var list = Kind(path)!;
                    foreach (var (key, value) in obj.ToList())
                    {
                        if (key != list)
                        {
                            d.Add(new(Severity.Error, "unknown-file", $"У {path} буває лише {list}, а не {key}.", key, path));
                            continue;
                        }
                        obj.Remove(key);
                        root[key] = value;
                    }
                    if (list == "sources") sourcesFile = path;
                    else if (list == "requirements") requirementsFile = path;
                    else if (list == "decisions") decisionsFile = path;
                    else teamFile = path;
                    break;
                case "story" or "task":
                    var stem = path[(path.IndexOf('/') + 1)..];
                    stem = stem[..stem.LastIndexOf('.')];
                    var id = obj["id"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                    if (id != stem)
                        d.Add(new(Severity.Error, "file-name", $"Файл {path} має називатися за ідентифікатором: {id ?? "(без id)"}.", "id", path));
                    (Kind(path) == "story" ? stories : tasks).Add(obj);
                    (Kind(path) == "story" ? storyFiles : taskFiles).Add(path);
                    break;
                default:
                    d.Add(new(Severity.Error, "unknown-file",
                        $"Файл {path} не належить до теки: є лише {Project}, {Sources}, {Requirements}, {Decisions}, {Team}, {Stories}<ID>{Extension}, {Tasks}<ID>{Extension} і самі джерела в {SourceFiles}.", null, path));
                    break;
            }
        }
        if (!seenProject) d.Add(new(Severity.Error, "required", $"У теці немає {Project}: у ньому format і бачення.", null, Project));
        if (stories.Count > 0) root["stories"] = stories;
        if (tasks.Count > 0) root["tasks"] = tasks;

        var result = d.HasErrors ? new LoadResult(null, null, d) : DocumentLoader.Finish(DocumentJson.Parse(root.ToJsonString(), d), d);
        d.AssignFiles(p => FileOf(p, storyFiles, taskFiles, sourcesFile, requirementsFile, decisionsFile, teamFile));
        return result;
    }

    private static string? Kind(string path) => path switch
    {
        Project => "project",
        Sources => "sources",
        Requirements => "requirements",
        Decisions => "decisions",
        Team => "team",
        _ when Element(path, Stories) => "story",
        _ when Element(path, Tasks) => "task",
        _ => null,
    };

    private static bool Element(string path, string folder) =>
        path.StartsWith(folder, StringComparison.Ordinal) && !path[folder.Length..].Contains('/') &&
        path.EndsWith(Extension, StringComparison.Ordinal);

    /// <summary>The file is part of a document: its name ends with <see cref="Extension"/> and it is not a source document itself.</summary>
    public static bool IsDocumentFile(string path) =>
        path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && !path.Replace('\\', '/').Split('/').SkipLast(1).Contains("sources");

    [GeneratedRegex(@"^(?:\$\.)?(stories|tasks|sources|requirements|decisions|team)\b(?:\[(\d+)\])?")]
    private static partial Regex ListPath();

    private static string FileOf(string? path, List<string> stories, List<string> tasks, string? sources, string? requirements, string? decisions, string? team)
    {
        if (path is null || ListPath().Match(path) is not { Success: true } m) return Project;
        var index = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : -1;
        return m.Groups[1].Value switch
        {
            "stories" when index >= 0 && index < stories.Count => stories[index],
            "tasks" when index >= 0 && index < tasks.Count => tasks[index],
            "sources" => sources ?? Project,
            "requirements" => requirements ?? Project,
            "decisions" => decisions ?? Project,
            "team" => team ?? Project,
            _ => Project,
        };
    }
}
