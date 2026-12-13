namespace Throughline.Web;

/// <summary>A box of a column graph. Css adds classes such as "gap" or "blocked".</summary>
public sealed record GraphNode(string Key, string Type, int Col, string Label, string Title, int Order, string Css = "");

/// <summary>A line of a column graph; it runs from why to how, or from what comes first to what waits.</summary>
public sealed record GraphEdge(string From, string To, string Kind, string Title);
