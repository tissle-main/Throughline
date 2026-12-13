using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Core.Tests;

internal static class TestData
{
    public static string RoomBookingText() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "roombooking.throughline.yaml"));

    public static LoadResult Load(string yaml) => DocumentYaml.Load(yaml);

    public static LoadResult RoomBooking() => Load(RoomBookingText());
}
