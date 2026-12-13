namespace Throughline.Core;

public sealed record LoadResult(ThroughlineDocument? Document, Chain? Chain, Diagnostics Diagnostics)
{
    public bool Success => Chain is not null && !Diagnostics.HasErrors;
}

/// <summary>Parse, validate and index the chain in one call.</summary>
public static class DocumentLoader
{
    public static LoadResult FromJson(string json)
    {
        var d = new Diagnostics();
        var doc = DocumentJson.Parse(json, d);
        return Finish(doc, d);
    }

    public static LoadResult Finish(ThroughlineDocument? doc, Diagnostics d)
    {
        if (doc is null || d.HasErrors) return new(doc, null, d);
        Validator.Validate(doc, d);
        return d.HasErrors ? new(doc, null, d) : new(doc, new Chain(doc), d);
    }
}
