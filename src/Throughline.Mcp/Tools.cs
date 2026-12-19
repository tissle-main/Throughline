using System.ComponentModel;
using ModelContextProtocol.Server;
using Throughline.Core;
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
                 "коли готова, на що чекає, рішення, Definition of Done, правила проєкту й терміни. Викликайте перед початком роботи над задачею.")]
    public static string TaskContext(DocumentSource source, [Description("Ідентифікатор задачі, наприклад T-12 або US-08.1")] string taskId)
    {
        var r = source.Load();
        if (r.Chain is null) return Broken(r);
        return AgentContext.ForTask(r.Chain, taskId)
            ?? $"Задачі {taskId} немає. Відомі задачі: {string.Join(", ", r.Chain.Tasks.Keys.Order(StringComparer.Ordinal))}.";
    }

    [McpServerTool(Name = "ready_tasks", ReadOnly = true)]
    [Description("Задачі, які можна починати: вони ні на що не чекають і не залежать від відкритих рішень.")]
    public static string ReadyTasks(DocumentSource source)
    {
        var r = source.Load();
        return r.Chain is null ? Broken(r) : AgentContext.Ready(r.Chain);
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

    private static string Broken(LoadResult r) =>
        "Документ має помилки, тож ланцюг не побудовано.\n" + AgentContext.Problems(r.Diagnostics);
}
