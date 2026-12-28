using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

public class ConsoleRecolorTests
{
    [Theory]
    [InlineData("Settings changed: theme", StatusLevel.Ok, StatusLevel.Warning)]
    [InlineData("No video loaded", StatusLevel.Ok, StatusLevel.Alert)]
    [InlineData("Closed", StatusLevel.Ok, StatusLevel.Alert)]
    [InlineData("Bookmark 3 set at 0:01:00  (press again to close)", StatusLevel.Blue, StatusLevel.Normal)]
    [InlineData("Closed bookmark 3 (0:05)", StatusLevel.Blue, StatusLevel.Normal)]
    [InlineData("Bookmark 3 closed (0:05)", StatusLevel.Blue, StatusLevel.Normal)]
    [InlineData("Loaded: a.mp4  (2 bookmarks)", StatusLevel.Ok, StatusLevel.Normal)]
    [InlineData("Concatenating segments\u2026", StatusLevel.Warning, StatusLevel.Normal)]
    [InlineData("Checking the output\u2026", StatusLevel.Warning, StatusLevel.Normal)]
    [InlineData("Waveform loaded", StatusLevel.Pink, StatusLevel.Normal)]
    [InlineData("Loading thumbnails\u2026", StatusLevel.Title, StatusLevel.Normal)]
    [InlineData("Loading waveform\u2026", StatusLevel.Warning, StatusLevel.Normal)]
    [InlineData("Trimming segment 1/1", StatusLevel.Working, StatusLevel.Normal)]
    [InlineData("Deleted duplicate  C:\\a.mp4", StatusLevel.Ok, StatusLevel.Deleted)]
    [InlineData("Could not launch MPC-HC.", StatusLevel.Normal, StatusLevel.Warning)]
    [InlineData("Converted 3 image(s) to PNG", StatusLevel.Normal, StatusLevel.Ok)]
    [InlineData("Seeked to 1:04", StatusLevel.Normal, StatusLevel.Normal)]
    [InlineData("Merge failed — no space", StatusLevel.Failed, StatusLevel.Warning)]
    public void Saved_lines_take_todays_colour(string text, StatusLevel saved, StatusLevel shown) =>
        Assert.Equal(shown, ConsoleRecolor.LevelFor(text, saved));

    [Fact]
    public void Bookmark_counts_are_blue_and_names_are_not()
    {
        var loaded = new ConsoleLine(default, StatusLevel.Ok, "Loaded: a (9 bookmarks).mp4  (1 bookmark)");
        var paired = new ConsoleLine(default, StatusLevel.Ok, "Paired \"a\" with \"b\" (2 bookmark(s))");

        Assert.Equal("(1 bookmark)", loaded.Parts[^1].Text);
        Assert.Equal(2, loaded.Parts.Count(p => p.Brush is not null && p.Brush != "ConsoleLogText"));
        Assert.Equal("(2 bookmark(s))", paired.Parts[^1].Text);
        Assert.Equal(StatusLevel.Ok, paired.ShownLevel);
    }

    [Fact]
    public void Bookmark_set_lines_colour_three_parts()
    {
        var line = new ConsoleLine(default, StatusLevel.Blue,
            "Bookmark 12 set at 0:01:00  (press again to close)");

        Assert.Equal(new[] { "Bookmark 12", "set", "close" },
            line.Parts.Where(p => p.Brush is not null && p.Brush != "ConsoleLogText").Select(p => p.Text));
        Assert.Equal(StatusLevel.Normal, line.ShownLevel);
    }

    [Theory]
    [InlineData("0:13", "13s")]
    [InlineData("2:05", "2m 5s")]
    [InlineData("1:00:07", "1hr 7s")]
    public void Old_times_read_as_durations(string old, string now) =>
        Assert.Equal($"Created \"a\" in the folder \"b\" in {now}",
            ConsoleRecolor.TextFor($"Created \"a\" in the folder \"b\" in {old}"));

    [Fact]
    public void Trimming_segments_say_at_and_colour_only_their_own_words()
    {
        var text = ConsoleRecolor.TextFor(
            "Trimming segment 1/1:  \"from @ at.mp4\" from 0:01 - 0:05 @ 4s");
        var line = new ConsoleLine(default, StatusLevel.Working, text);

        Assert.Equal("Trimming segment 1/1:  \"from @ at.mp4\" from 0:01 - 0:05 at 4s", text);
        Assert.Equal(new[] { "Trimming segment", "from", "at" },
            line.Parts.Where(p => p.Brush == "ValueYellow").Select(p => p.Text));
    }

    [Fact]
    public void Created_lines_colour_the_words_and_not_the_names()
    {
        var line = new ConsoleLine(default, StatusLevel.Ok,
            "Created \"Created in the folder.mp4\" in the folder \"C:\\in the folder\" in 0:05");

        Assert.Equal(new[] { "Created", "in the folder", "in" },
            line.Parts.Where(p => p.Brush is not null && p.Brush != "ConsoleLogText").Select(p => p.Text));
        Assert.Equal(line.Text, string.Concat(line.Parts.Select(p => p.Text)));
        Assert.Equal(" 0:05", line.Parts[^1].Text);
        Assert.Equal(StatusLevel.Normal, line.ShownLevel);
    }

    [Theory]
    [InlineData("Moved (2) file(s), \"a.mp4\" and \"b.mp4\" to the recycling bin from \"C:\\v\"", "\"a.mp4\"|\"b.mp4\"|\"C:\\v\"")]
    [InlineData("Deleted duplicate  C:\\v\\a b.mp4", "C:\\v\\a b.mp4")]
    [InlineData("Added a.mp4 → list.pls", "a.mp4|list.pls")]
    [InlineData("Opened a - b.mp4", "a - b.mp4")]
    [InlineData("Compressing a.mp4…", "a.mp4")]
    [InlineData("Deleted bookmark 3", "")]
    public void Names_are_white(string text, string names)
    {
        var line = new ConsoleLine(default, StatusLevel.Deleted, text);

        Assert.Equal(names,
            string.Join("|", line.Parts.Where(p => p.Brush == "ConsoleLogText").Select(p => p.Text)));
        Assert.Equal(text, string.Concat(line.Parts.Select(p => p.Text)));
    }
}
