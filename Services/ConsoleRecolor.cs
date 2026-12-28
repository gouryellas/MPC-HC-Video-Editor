using System.Text.RegularExpressions;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Gives a line read back from the log file the colour it would get today.
/// </summary>
/// <remarks>
/// The file records the level a line had when it was written, so without this
/// a change to the colour code would only ever reach new lines. Judged from
/// the words, on the way to the screen; the file itself is left as it is.
/// A new or reworded message wants a matching rule here.
/// </remarks>
public static class ConsoleRecolor
{
    private static Regex Rule(string pattern) => new(pattern, RegexOptions.Compiled);

    private static readonly Regex Blue =
        Rule(@"^(Bookmark \d+ (set at|closed|now ends)\b|Closed bookmark \d)");

    private static readonly Regex Yellow =
        Rule(@"^(Settings changed|Checking the output|Concatenating|Trimming|Loading waveform)");

    private static readonly Regex Red = Rule(@"^(Closed$|No video loaded)");

    private static readonly Regex Started = Rule(@"^MPC-HC Video Editor .* started$");

    private static readonly Regex Deletion =
        Rule(@"^(Deleted |Removed (?!silences)|Permanently deleted |Moved \(\d|Bookmark file was emptied)");

    private static readonly Regex Problem = Rule(
        @"^(Could not|Cannot |Nothing |Not added|No (valid|playlist|bookmark|complete|recent|waveform)|" +
        @"Open a video|MPC-HC (is not|could not)|Another operation|Playlist file not found|" +
        @"(Dropped )?[Ff]ile not found|File is gone|That |Those |Finished with |Tick |Invalid |Unknown |" +
        @"Overlay was off|Quick save folder unavailable|Closing at|Playback stopped — left|" +
        @"Seek failed|Insert bookmark canceled|Name cannot|Chapter lists need|Undid the bookmark but|Deleted the bookmarks but|" +
        @"Thumbnails loaded, except|None of |The (waveform|frame) could not)" +
        @"| failed($| —|:)|could not (be|delete)|is not connected|are on a drive| is empty — nothing|cancell?ed(\.$|$| —)");

    private static readonly Regex Completion = Rule(
        @"^(Changed |Created |Converted |Resized |Rotated |Sorted |Organized |Merged |Split (into|at) |Wrote |" +
        @"Cropped to .* wrote |Exported |Imported |Saved |Renamed |Paired |Loaded|Thumbnails loaded$|" +
        @"Added |Reloaded |Relocated |Found |Finished playing|Compressed |Watermarked |Stripped |" +
        @"Audio (removal|extraction) finished|Read \d|Opened (\d|bookmark)|Tag (added|renamed)|" +
        @"Shortcut added|Settings saved|Console log copied|Toolbar back|Seekbar back|Quick save set)" +
        @"|(colors saved|colors updated|bar reset|Console reset|Background reset)\.?$" +
        @"|(Toolbar|Seekbar) updated( and hidden)?$| tag\(s\) saved$");

    /// <summary>The time a "Created" line used to end with, as m:ss.</summary>
    private static readonly Regex OldTook =
        Rule(@"(?<=^Created .*"" in )(?:(\d+):)?(\d{1,2}):(\d{2})$");

    /// <summary>The "@" a segment or file line used to carry before its length.</summary>
    private static readonly Regex OldTrimAt =
        Rule(@"(?<=^\w+ (?:segment|file) \d+/\d+:  ""[^""]*""[^""]* )@(?= [^""]*$)");

    /// <summary>A saved line's words as they are written today.</summary>
    public static string TextFor(string text) => OldTook.Replace(OldTrimAt.Replace(text, "at"), m =>
        Models.Bookmark.FormatDuration(
            (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 3600 : 0)
            + int.Parse(m.Groups[2].Value) * 60
            + int.Parse(m.Groups[3].Value)));

    /// <summary>Whether the words report an error or a warning.</summary>
    public static bool IsProblem(string text) => Problem.IsMatch(text);

    /// <summary>The level a saved line is shown at.</summary>
    public static StatusLevel LevelFor(string text, StatusLevel saved)
    {
        if (Blue.IsMatch(text)) return StatusLevel.Blue;
        if (Yellow.IsMatch(text)) return StatusLevel.Warning;
        if (Red.IsMatch(text)) return StatusLevel.Alert;
        if (Started.IsMatch(text)) return StatusLevel.Title;
        if (Problem.IsMatch(text)) return StatusLevel.Warning;
        if (Deletion.IsMatch(text)) return StatusLevel.Deleted;

        // Only a line saved with no verdict of its own is promoted to green:
        // one saved as a failure stays a failure.
        if (saved is StatusLevel.Normal or StatusLevel.Working && Completion.IsMatch(text))
            return StatusLevel.Ok;

        return saved;
    }
}
