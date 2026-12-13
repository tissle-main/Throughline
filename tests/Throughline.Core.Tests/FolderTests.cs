using Throughline.Core;
using Throughline.Yaml;

namespace Throughline.Core.Tests;

/// <summary>A document kept as a folder (spec: "Зберігання").</summary>
public class FolderTests
{
    [Fact]
    public void SampleFolderHasAFilePerStoryAndTask()
    {
        var files = TestData.RoomBookingFiles().Select(f => f.Path).ToList();
        Assert.Contains("project.yaml", files);
        Assert.Contains("stories/US-08.yaml", files);
        Assert.Contains("tasks/US-08.2.yaml", files);
        Assert.Equal(3 + 19 + 41, files.Count);
    }

    [Fact]
    public void FolderSurvivesTheRoundTrip()
    {
        var original = TestData.RoomBooking().Document!;
        var files = DocumentYamlWriter.WriteFolder(original);
        Assert.Equal(TestData.RoomBookingFiles().Select(f => f.Path).OrderBy(p => p, StringComparer.Ordinal), files.Keys);
        var again = TestData.LoadFiles([.. files.Select(f => (f.Key, f.Value))]);
        Assert.Empty(again.Diagnostics.Items);
        Assert.Equal(DocumentJson.Write(original), DocumentJson.Write(again.Document!));
    }

    [Fact]
    public void PickedFolderNameIsDropped()
    {
        var files = TestData.RoomBookingFiles().Select(f => (".throughline/" + f.Path, f.Text)).ToList();
        Assert.Empty(TestData.LoadFiles(files).Diagnostics.Items);
    }

    [Fact]
    public void ProblemsNameTheirFile()
    {
        var files = TestData.RoomBookingFiles();
        var i = files.FindIndex(f => f.Path == "stories/US-08.yaml");
        files[i] = (files[i].Path, files[i].Text.Replace("checks: [REQ-009]", "checks: [REQ-999]"));
        var e = Assert.Single(TestData.LoadFiles(files).Diagnostics.Errors);
        Assert.Equal("unknown-requirement", e.Code);
        Assert.Equal("stories/US-08.yaml", e.File);
    }

    [Fact]
    public void FileNameIsTheId()
    {
        var files = TestData.RoomBookingFiles();
        var i = files.FindIndex(f => f.Path == "tasks/US-08.2.yaml");
        files[i] = ("tasks/US-08-2.yaml", files[i].Text);
        var e = Assert.Single(TestData.LoadFiles(files).Diagnostics.Errors);
        Assert.Equal("file-name", e.Code);
        Assert.Equal("tasks/US-08-2.yaml", e.File);
    }

    [Fact]
    public void ListsLiveInTheirOwnFiles()
    {
        var files = TestData.RoomBookingFiles();
        files.Add(("notes.yaml", "a: b"));
        var i = files.FindIndex(f => f.Path == "project.yaml");
        files[i] = (files[i].Path, files[i].Text + "\ntasks: []\n");
        var errors = TestData.LoadFiles(files).Diagnostics.Errors.ToList();
        Assert.Equal(2, errors.Count(e => e.Code == "unknown-file"));
        Assert.Contains(errors, e => e.File == "notes.yaml");
        Assert.Contains(errors, e => e.File == "project.yaml");
    }

    [Fact]
    public void FolderNeedsProjectYaml()
    {
        var files = TestData.RoomBookingFiles().Where(f => f.Path != "project.yaml").ToList();
        Assert.Contains(TestData.LoadFiles(files).Diagnostics.Errors, e => e.Code == "required" && e.File == "project.yaml");
    }

    [Fact]
    public void OneFileStaysOneDocument()
    {
        var text = DocumentYamlWriter.Write(TestData.RoomBooking().Document!);
        var r = TestData.LoadFiles([("roombooking.throughline.yaml", text)]);
        Assert.Empty(r.Diagnostics.Items);
        Assert.Equal(41, r.Chain!.Tasks.Count);
    }
}
