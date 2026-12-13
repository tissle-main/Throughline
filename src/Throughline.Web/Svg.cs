namespace Throughline.Web;

internal static class Svg
{
    /// <summary>SVG numbers must use a dot whatever the UI culture is.</summary>
    public static string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Ukrainian plural: 1 історія, 2 історії, 5 історій.</summary>
    public static string Plural(int n, string one, string few, string many) => (n % 10, n % 100) switch
    {
        (1, not 11) => one,
        (2 or 3 or 4, not (12 or 13 or 14)) => few,
        _ => many,
    };
}
