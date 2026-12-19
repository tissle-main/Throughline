using Throughline.Core;

namespace Throughline.Core.Tests;

/// <summary>Tests as a link of the chain (spec: «Тести»).</summary>
public class TestCoverageTests
{
    private const string Source = """
        namespace Room.Tests;

        public class BookingTests
        {
            [Fact]
            [Trait("AC", "US-08/AC-1")]
            public void BooksAFreeRoom() { var x = new object(); }

            [Theory, Trait("AC", "US-08/AC-2"), Trait("AC", "US-99/AC-1")]
            [InlineData(1)]
            public async Task RejectsPast(int n) { await Task.Yield(); }

            [Fact]
            public void NotMarked() { }
        }
        """;

    private const string Trx = """
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
          <UnitTestResult testName="Room.Tests.BookingTests.BooksAFreeRoom" outcome="Passed" />
          <UnitTestResult testName="Room.Tests.BookingTests.RejectsPast(n: 1)" outcome="Failed" />
          <UnitTestResult testName="Room.Tests.BookingTests.RejectsPast(n: 2)" outcome="Passed" />
        </Results></TestRun>
        """;

    [Fact]
    public void MarkersNameTheTestAndItsCriteria()
    {
        var m = TestCoverage.Scan("BookingTests.cs", Source).ToList();
        Assert.Equal(3, m.Count);
        Assert.Equal(new TestMarker("Room.Tests.BookingTests.BooksAFreeRoom", "US-08/AC-1", "BookingTests.cs", 6), m[0]);
        Assert.All(m.Skip(1), x => Assert.Equal("Room.Tests.BookingTests.RejectsPast", x.Test));
    }

    [Fact]
    public void ResultsMakeACriterionVerifiedOrFailed()
    {
        var chain = TestData.RoomBooking().Chain!;
        var c = TestCoverage.Compute(chain, TestCoverage.Scan("BookingTests.cs", Source), TestCoverage.ReadTrx(Trx));
        Assert.True(c.Verified("US-08/AC-1"));
        Assert.False(c.Verified("US-08/AC-2"));
        Assert.Equal(TestOutcome.Failed, Assert.Single(c.Criteria["US-08/AC-2"]).Outcome);
        Assert.Equal("US-99/AC-1", Assert.Single(c.Unknown).Criterion);
        Assert.Contains("US-08/AC-3", c.Untested);
        Assert.DoesNotContain("US-08/AC-1", c.Untested);
        Assert.Single(c.Failed);
    }

    [Fact]
    public void WithoutARunTestsHaveNoOutcome()
    {
        var c = TestCoverage.Compute(TestData.RoomBooking().Chain!, TestCoverage.Scan("BookingTests.cs", Source));
        Assert.Null(Assert.Single(c.Criteria["US-08/AC-1"]).Outcome);
        Assert.False(c.Verified("US-08/AC-1"));
        Assert.Empty(c.Failed);
    }

    [Fact]
    public void DoneTaskWithoutTestsIsDrift()
    {
        var r = TestData.RoomBooking();
        var doc = r.Document!;
        var state = ProjectState.Compute(doc, [new("a", doc, [], [], []), new("b", null, ["US-08.1"], [], [], "US-08.1-x")], []);
        var c = TestCoverage.Compute(r.Chain!, TestCoverage.Scan("BookingTests.cs", Source));
        var text = c.ToMarkdown(r.Chain!, state);
        Assert.Contains("Зроблено без тестів", text);
        Assert.Contains("US-08.1: US-08/AC-3", text);
        Assert.DoesNotContain("US-08.1: US-08/AC-1", text);
    }

    [Fact]
    public void AgentContextListsTheTestsOfACriterion()
    {
        var chain = TestData.RoomBooking().Chain!;
        var c = TestCoverage.Compute(chain, TestCoverage.Scan("BookingTests.cs", Source));
        var text = AgentContext.ForTask(chain, "US-08.1", tests: c)!;
        Assert.Contains("Room.Tests.BookingTests.BooksAFreeRoom", text);
        Assert.Contains("Тестів ще немає", text);
    }
}
