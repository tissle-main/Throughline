using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Core.Tests;

public class YamlWriterTests
{
    [Fact]
    public void RoomBookingSurvivesTheRoundTrip()
    {
        var original = TestData.RoomBooking().Document!;
        var yaml = DocumentYamlWriter.Write(original);
        var again = TestData.Load(yaml);
        Assert.Empty(again.Diagnostics.Items);
        Assert.Equal(DocumentJson.Write(original), DocumentJson.Write(again.Document!));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10:00–11:00")]
    [InlineData("true")]
    [InlineData("No")]
    [InlineData("null")]
    [InlineData("a: b")]
    [InlineData("x # y")]
    [InlineData("[a]")]
    [InlineData("- item")]
    [InlineData(" leading")]
    [InlineData("пов'язані \"лапки\" і \\ слеш")]
    [InlineData("два\nрядки")]
    [InlineData("")]
    public void StringsThatLookLikeSomethingElseStayStrings(string text)
    {
        var doc = new ThroughlineDocument
        {
            Format = ThroughlineDocument.CurrentFormat,
            Vision = new Vision { Product = "P", Problem = text, Roles = [new Role { Id = "r", Name = "R" }] },
            Stories = [new Story { Id = "S", Title = "S", As = "r", Want = "w", Acceptance = [new AcceptanceCriterion { Id = "AC-1", Text = "t" }] }],
            Tasks = [new WorkTask { Id = "T", Title = "T", Covers = ["S/AC-1"], Steps = [text.Length == 0 ? "x" : text] }],
        };
        var again = TestData.Load(DocumentYamlWriter.Write(doc));
        Assert.Equal(text, again.Document!.Vision!.Problem);
        Assert.Equal(text.Length == 0 ? "x" : text, again.Document.Tasks![0].Steps![0]);
    }

    [Fact]
    public void WritesTasksAndRequirementsInReadingOrder()
    {
        var yaml = DocumentYamlWriter.Write(TestData.RoomBooking().Document!);
        var task = yaml[yaml.IndexOf("  - id: T-10", StringComparison.Ordinal)..];
        Assert.True(task.IndexOf("title:", StringComparison.Ordinal) < task.IndexOf("covers:", StringComparison.Ordinal));
        Assert.True(task.IndexOf("covers:", StringComparison.Ordinal) < task.IndexOf("steps:", StringComparison.Ordinal));
        var nfr = yaml[yaml.IndexOf("  - id: NFR-001", StringComparison.Ordinal)..];
        Assert.True(nfr.IndexOf("text:", StringComparison.Ordinal) < nfr.IndexOf("sources:", StringComparison.Ordinal));
        Assert.Contains("      - text: Сценарій навантаження.\n        details: ", yaml);
        Assert.Contains("      - { id: AC-1, text: Експортувати можна лише своє підтверджене бронювання. }", yaml);
    }
}
