using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

public class ConsoleRecolorTests
{
    private static string Painted(string text, string brush, StatusLevel level = StatusLevel.Normal) =>
        string.Join("|", new ConsoleLine(default, level, text).Parts
            .Where(p => p.Brush == brush).Select(p => p.Text));

    [Theory]
    [InlineData("Settings changed: theme", StatusLevel.Ok, StatusLevel.Warning)]
    [InlineData("No video loaded", StatusLevel.Ok, StatusLevel.Alert)]
    [InlineData("Closed", StatusLevel.Ok, StatusLevel.Alert)]
    [InlineData("Could not launch MPC-HC.", StatusLevel.Normal, StatusLevel.Warning)]
    [InlineData("Split canceled.", StatusLevel.Normal, StatusLevel.Warning)]
    [InlineData("Merge failed — no space", StatusLevel.Failed, StatusLevel.Warning)]
    [InlineData("Quick save failed", StatusLevel.Failed, StatusLevel.Warning)]
    [InlineData("Deleted bookmark 3", StatusLevel.Deleted, StatusLevel.Deleted)]
    [InlineData("Seeked to 1:04", StatusLevel.Normal, StatusLevel.Normal)]
    [InlineData("Converted 3 image(s) to PNG", StatusLevel.Ok, StatusLevel.Normal)]
    [InlineData("Concatenating segments\u2026", StatusLevel.Warning, StatusLevel.Normal)]
    [InlineData("Bookmark 3 now ends at 0:01:00", StatusLevel.Blue, StatusLevel.Normal)]
    public void The_line_takes_its_level(string text, StatusLevel saved, StatusLevel shown) =>
        Assert.Equal(shown, new ConsoleLine(default, saved, text).ShownLevel);

    [Theory]
    [InlineData("Trimming segment 1/1:  \"from @ at.mp4\" from 0:01 - 0:05 at 4s", "Trimming segment|from|at")]
    [InlineData("Merging file 1/3:  \"a.mp4\" at 4s", "Merging file|at")]
    [InlineData("Loading waveform\u2026", "Loading")]
    [InlineData("Converting images to PNG", "Converting|to")]
    [InlineData("Quick save", "Quick save")]
    [InlineData("Checking the output\u2026", "Checking")]
    [InlineData("Merging cuts from in.mp4", "Merging|from")]
    [InlineData("Merging segment 3/10 from 0:01 - 0:05 at 4s", "Merging segment|from|at")]
    [InlineData("Splitting segment 1/1 as at[cs1].mp4 from 0:01 - 0:05 at 4s", "Splitting segment|as|from|at")]
    [InlineData("Keeping segment 1/2 as a.mp4 from 0:01 - 0:05 at 4s", "Keeping segment|as|from|at")]
    public void Work_under_way_is_yellow(string text, string words) =>
        Assert.Equal(words, Painted(text, "ValueYellow"));

    [Theory]
    [InlineData("Created \"Created in the folder.mp4\" in the folder \"C:\\in the folder\" in 5s", "Created|in the folder|in")]
    [InlineData("Loaded: from.mp4  (1 bookmark)", "Loaded:")]
    [InlineData("Waveform loaded", "loaded")]
    [InlineData("Toolbar updated", "updated")]
    [InlineData("Changed bookmark 2 to 0:01 → 0:05", "Changed|to")]
    public void Finished_work_is_green(string text, string words) =>
        Assert.Equal(words, Painted(text, "StatusOk", StatusLevel.Ok));

    [Fact]
    public void Bookmarks_and_waveforms_have_their_own_colours()
    {
        Assert.Equal("(1 bookmark)", Painted("Loaded: a (9 bookmarks).mp4  (1 bookmark)", "ConsoleBlue"));
        Assert.Equal("bookmark 3", Painted("Deleted bookmark 3", "ConsoleBlue", StatusLevel.Deleted));
        Assert.Equal("Bookmark 12", Painted("Bookmark 12 set at 0:01:00  (press again to close)", "ConsoleBlue"));
        Assert.Equal("set", Painted("Bookmark 12 set at 0:01:00  (press again to close)", "ValueYellow"));
        Assert.Equal("close", Painted("Bookmark 12 set at 0:01:00  (press again to close)", "StatusError"));
        Assert.Equal("closed", Painted("Bookmark 3 closed (5s)", "StatusError"));
        Assert.Equal("Closed", Painted("Closed bookmark 3 (5s)", "StatusError"));
        Assert.Equal("Waveform", Painted("Waveform loaded", "ConsolePink"));
    }

    [Fact]
    public void Seeked_and_tag_are_single_words()
    {
        Assert.Equal("Seeked", Painted("Seeked to 1:04", "ValuePurple"));
        Assert.Equal("", Painted("Seeked to 1:04", "StatusOk"));
        Assert.Equal("Tag", Painted("Tag added: [my tag]", "ConsoleOrange", StatusLevel.Ok));
        Assert.Equal("[my tag]", Painted("Tag added: [my tag]", "ConsoleLogText", StatusLevel.Ok));
        Assert.Equal("tag", Painted("Naming tag: none", "ConsoleOrange"));
        Assert.Equal("tag(s)", Painted("3 tag(s) saved", "ConsoleOrange", StatusLevel.Ok));
        Assert.Equal("", Painted("Opened tag.mp4", "ConsoleOrange"));
    }

    [Fact]
    public void Audio_drift_phrase_is_red() =>
        Assert.Equal("Audio may drift out of sync",
            Painted("Audio may drift out of sync \u2014 Audio runs 40ms longer than the video", "StatusError", StatusLevel.Warning));

    [Theory]
    [InlineData("0:13", "13s")]
    [InlineData("2:05", "2m 5s")]
    [InlineData("1:00:07", "1hr 7s")]
    public void Old_times_read_as_durations(string old, string now) =>
        Assert.Equal($"Created \"a\" in the folder \"b\" in {now}",
            ConsoleRecolor.TextFor($"Created \"a\" in the folder \"b\" in {old}"));

    [Theory]
    [InlineData("Trimming segment 1/1:  \"a @ b\" from 0:01 - 0:05 @ 4s", "Trimming segment 1/1:  \"a @ b\" from 0:01 - 0:05 at 4s")]
    [InlineData("Merging file 1/2:  \"a\" @ 4s", "Merging file 1/2:  \"a\" at 4s")]
    public void Old_at_signs_read_as_at(string old, string now) =>
        Assert.Equal(now, ConsoleRecolor.TextFor(old));

    [Theory]
    [InlineData("Moved (2) file(s), \"a.mp4\" and \"b.mp4\" to the recycling bin from \"C:\\v\"", "\"a.mp4\"|\"b.mp4\"|\"C:\\v\"")]
    [InlineData("Deleted duplicate  C:\\v\\a b.mp4", "C:\\v\\a b.mp4")]
    [InlineData("Added a.mp4 → list.pls", "a.mp4|list.pls")]
    [InlineData("Opened a - b.mp4", "a - b.mp4")]
    [InlineData("Compressing a to b.mp4…", "a to b.mp4")]
    [InlineData("Deleted bookmark 3", "")]
    [InlineData("Merging cuts from my clip.mp4", "my clip.mp4")]
    [InlineData("Merging from a.mp4 and b.mp4", "a.mp4 and b.mp4")]
    [InlineData("Converting images to PNG from 12 files", "12 files")]
    [InlineData("Trimming segment 1/1 as a b[cs1].mp4:  from 0:01 - 0:05 at 4s", "a b[cs1].mp4")]
    [InlineData("Splitting segment 1/1 as a from b.mp4 from 0:01 - 0:05 at 4s", "a from b.mp4")]
    [InlineData("Merging file 1/2:  \"a.mp4\" at 4s as out b.mp4", "\"a.mp4\"|out b.mp4")]
    [InlineData("Converting file 1/1:  \"a.mov\" as a b.mp4", "\"a.mov\"|a b.mp4")]
    [InlineData("Concatenating segments as a b.mp4", "a b.mp4")]
    [InlineData("Saving clip 2 as a b.mp4", "a b.mp4")]
    public void Names_are_white(string text, string names)
    {
        Assert.Equal(names, Painted(text, "ConsoleLogText", StatusLevel.Deleted));
        Assert.Equal(text, string.Concat(new ConsoleLine(default, StatusLevel.Normal, text).Parts.Select(p => p.Text)));
    }
}
