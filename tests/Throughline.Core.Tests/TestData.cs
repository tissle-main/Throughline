using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Core.Tests;

internal static class TestData
{
    private static string SampleFolder => Path.Combine(AppContext.BaseDirectory, "samples", "roombooking");

    /// <summary>The sample folder: path relative to it and text of every file.</summary>
    public static List<(string Path, string Text)> RoomBookingFiles() =>
        [.. Directory.EnumerateFiles(SampleFolder, "*" + DocumentFolder.Extension, SearchOption.AllDirectories)
            .Select(f => (Path.GetRelativePath(SampleFolder, f).Replace('\\', '/'), File.ReadAllText(f)))];

    public static LoadResult Load(string yaml) => DocumentYaml.Load(yaml);

    public static LoadResult LoadFiles(IReadOnlyList<(string Path, string Text)> files) => DocumentYaml.LoadFiles(files);

    public static LoadResult RoomBooking() => LoadFiles(RoomBookingFiles());
}
