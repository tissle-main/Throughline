using System.ComponentModel;
using ModelContextProtocol.Server;
using Throughline.Core;
using Throughline.Git;
using Throughline.Yaml;

namespace Throughline.Mcp;

/// <summary>
/// Read-only tools: an agent learns what a task is for and how to tell it is done, but changes nothing.
/// Changes to intent go through a PR that its owners approve (spec: «Зміни»).
/// </summary>
[McpServerToolType]
public static class Tools
{
    [McpServerTool(Name = "task_context", ReadOnly = true)]
    [Description("Усе, що потрібно для однієї задачі throughline: навіщо вона (критерії приймання й історії, вимоги), " +
                 "коли готова, на що чекає, рішення, кого питати (посади й люди з команди), Definition of Done, правила проєкту й терміни. Викликайте перед початком роботи над задачею.")]
    public static string TaskContext(DocumentSource source, [Description("Ідентифікатор задачі, наприклад T-12 або US-08.1")] string taskId)
    {
        var r = source.Load();
        if (r.Chain is null) return Broken(r);
        return AgentContext.ForTask(r.Chain, taskId, GitHistory.StateOf(source.Path, r.Document!), source.Tests(r.Chain))
            ?? $"Задачі {taskId} немає. Відомі задачі: {string.Join(", ", r.Chain.Tasks.Keys.Order(StringComparer.Ordinal))}.";
    }

    [McpServerTool(Name = "ready_tasks", ReadOnly = true)]
    [Description("Задачі, які можна починати: ще не почато (за історією git), усе, на що вони чекають, зроблено, рішення ухвалено.")]
    public static string ReadyTasks(DocumentSource source)
    {
        var r = source.Load();
        return r.Chain is null ? Broken(r) : AgentContext.Ready(r.Chain, GitHistory.StateOf(source.Path, r.Document!));
    }

    [McpServerTool(Name = "check", ReadOnly = true)]
    [Description("Перевірка документа throughline: зламані посилання (помилки) і розриви в ланцюгу (попередження).")]
    public static string Check(DocumentSource source) => AgentContext.Problems(source.Load().Diagnostics);

    [McpServerTool(Name = "impact", ReadOnly = true)]
    [Description("Аналіз впливу: що змінилось у поточному документі порівняно з іншою версією (тека чи файл), " +
                 "які історії й задачі це зачіпає і хто має погодити.")]
    public static string ImpactAgainst(DocumentSource source,
        [Description("Шлях до попередньої версії документа, наприклад копія з гілки main")] string basePath)
    {
        var after = source.Load();
        if (after.Document is null || !after.Success) return Broken(after);
        var before = DocumentYaml.LoadPath(basePath).Document ?? new ThroughlineDocument();
        return Impact.ToMarkdown(Impact.Compare(before, after.Document));
    }

    [McpServerTool(Name = "state", ReadOnly = true)]
    [Description("Стан робіт з історії git: задачі зроблені й у роботі, виконані критерії й готові історії, підозрілі зв'язки, розходження з планом.")]
    public static string State(DocumentSource source)
    {
        var r = source.Load();
        if (r.Chain is null || r.Document is null) return Broken(r);
        return GitHistory.StateOf(source.Path, r.Document)?.ToMarkdown(r.Chain)
            ?? "Документ не в репозиторії git або git недоступний: стан обчислити нема з чого.";
    }

    [McpServerTool(Name = "tests", ReadOnly = true)]
    [Description("Тести критеріїв: які тести позначено [Trait(\"AC\", \"US-08/AC-2\")], які критерії без тестів, позначки на критерії, яких немає.")]
    public static string Tests(DocumentSource source)
    {
        var r = source.Load();
        if (r.Chain is null || r.Document is null) return Broken(r);
        return source.Tests(r.Chain)?.ToMarkdown(r.Chain, GitHistory.StateOf(source.Path, r.Document))
            ?? "Не знайдено теки з кодом: тести шукаються в корені репозиторію документа.";
    }

    private static string Broken(LoadResult r) =>
        "Документ має помилки, тож ланцюг не побудовано.\n" + AgentContext.Problems(r.Diagnostics);
}
