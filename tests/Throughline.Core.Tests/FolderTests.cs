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
        Assert.Contains("project.thrln", files);
        Assert.Contains("stories/US-08.thrln", files);
        Assert.Contains("tasks/US-08.2.thrln", files);
        Assert.Equal(4 + 19 + 41, files.Count);
        Assert.Contains("team.thrln", files);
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
        var i = files.FindIndex(f => f.Path == "stories/US-08.thrln");
        files[i] = (files[i].Path, files[i].Text.Replace("checks: [REQ-009]", "checks: [REQ-999]"));
        var e = Assert.Single(TestData.LoadFiles(files).Diagnostics.Errors);
        Assert.Equal("unknown-requirement", e.Code);
        Assert.Equal("stories/US-08.thrln", e.File);
    }

    [Fact]
    public void FileNameIsTheId()
    {
        var files = TestData.RoomBookingFiles();
        var i = files.FindIndex(f => f.Path == "tasks/US-08.2.thrln");
        files[i] = ("tasks/US-08-2.thrln", files[i].Text);
        var e = Assert.Single(TestData.LoadFiles(files).Diagnostics.Errors);
        Assert.Equal("file-name", e.Code);
        Assert.Equal("tasks/US-08-2.thrln", e.File);
    }

    [Fact]
    public void ListsLiveInTheirOwnFiles()
    {
        var files = TestData.RoomBookingFiles();
        files.Add(("notes.thrln", "a: b"));
        var i = files.FindIndex(f => f.Path == "project.thrln");
        files[i] = (files[i].Path, files[i].Text + "\ntasks: []\n");
        var errors = TestData.LoadFiles(files).Diagnostics.Errors.ToList();
        Assert.Equal(2, errors.Count(e => e.Code == "unknown-file"));
        Assert.Contains(errors, e => e.File == "notes.thrln");
        Assert.Contains(errors, e => e.File == "project.thrln");
    }

    [Fact]
    public void FolderNeedsProjectYaml()
    {
        var files = TestData.RoomBookingFiles().Where(f => f.Path != "project.thrln").ToList();
        Assert.Contains(TestData.LoadFiles(files).Diagnostics.Errors, e => e.Code == "required" && e.File == "project.thrln");
    }

    [Fact]
    public void OneFileStaysOneDocument()
    {
        var text = DocumentYamlWriter.Write(TestData.RoomBooking().Document!);
        var r = TestData.LoadFiles([("roombooking.thrln", text)]);
        Assert.Empty(r.Diagnostics.Items);
        Assert.Equal(41, r.Chain!.Tasks.Count);
    }

    [Fact]
    public void TeamLivesInItsOwnFile()
    {
        var files = TestData.RoomBookingFiles();
        var doc = TestData.LoadFiles(files).Document!;
        Assert.Equal(["Марія Савчук", "Тарас Гнатюк", "Оксана Литвин"], doc.Team!.Select(p => p.Name));
        Assert.Contains("team.thrln", DocumentYamlWriter.WriteFolder(doc).Keys);

        // A problem in team.thrln names that file.
        var t = files.FindIndex(f => f.Path == "team.thrln");
        var broken = files.ToList();
        broken[t] = (broken[t].Path, broken[t].Text.Replace("roles: [Технічний лідер]", "github: \"-bad\"\n    roles: [Технічний лідер]"));
        var e = Assert.Single(TestData.LoadFiles(broken).Diagnostics.Errors);
        Assert.Equal(("bad-login", "team.thrln"), (e.Code, e.File));

        // In project.thrln the team is out of place.
        var i = files.FindIndex(f => f.Path == "project.thrln");
        files[i] = (files[i].Path, files[i].Text + "\nteam: []\n");
        e = Assert.Single(TestData.LoadFiles(files).Diagnostics.Errors);
        Assert.Equal(("unknown-file", "project.thrln"), (e.Code, e.File));
    }
}
