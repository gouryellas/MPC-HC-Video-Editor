using System.Text.RegularExpressions;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// The console's colour rules, the same for every operation.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Work starting or under way: its verb yellow, and the linking words.</item>
/// <item>Finished work: its verb green, and the linking words.</item>
/// <item>"Bookmark 3" and bookmark counts blue; "set" yellow; "closed" and
/// "close" red.</item>
/// <item>"Waveform" pink, "tag" orange, "Seeked" purple.</item>
/// <item>"Audio may drift out of sync" red.</item>
/// <item>Errors and warnings: the whole line yellow. Deletions, "Closed" and
/// "No video loaded": the whole line red.</item>
/// <item>File names, folders, times and numbers: white.</item>
/// </list>
/// Words are only painted outside names (<see cref="ConsoleNames"/>), so a
/// file called "from" or "Created" is left alone.
/// </remarks>
public static class ConsoleColors
{
    private const string Pink = "ConsolePink", Green = "StatusOk", Yellow = "ValueYellow",
                         Blue = "ConsoleBlue", Red = "StatusError", Name = "ConsoleLogText",
                         Orange = "ConsoleOrange", Purple = "ValuePurple";

    private static Regex Rule(string pattern) => new(pattern, RegexOptions.Compiled);

    // "segment 2/5" and its like belong to the verb: "Trimming segment".
    private static readonly Regex UnderWay = Rule(
        @"^(?:Loading|Trimming|Concatenating|Checking|Merging|Splitting|Converting|Resizing|Rotating|" +
        @"Compressing|Watermarking|Cleaning|Extracting|Organizing|Sorting|Reading|Searching|Saving|" +
        @"Exporting|Encoding|Scanning|Writing|Playing|Finding|Starting|Fetching|Renaming|Pairing|" +
        @"Deleting|Stripping|Adding|Removing|Building|Cropping|Processing|Keeping|Pass(?= \d)|" +
        @"Quick save(?! (?:folder|set|failed)))(?![\w-])(?: (?:segment|file|image)(?= \d))?");

    private static readonly Regex Finished = Rule(
        @"^(?:Loaded:|(?:Loaded|Changed|Created|Converted|Resized|Rotated|Sorted|Organized|Merged|Split|" +
        @"Wrote|Cropped|Exported|Imported|Saved|Renamed|Paired|Added|Reloaded|Relocated|Found|Finished|" +
        @"Compressed|Watermarked|Stripped|Extracted|Opened|Read(?= \d))\b)");

    // "Toolbar updated", "Audio removal finished": the word comes later.
    private static readonly Regex FinishedLater = Rule(
        @"\b(?:saved|updated|loaded|copied|finished|reset|added|renamed|cleared|set)\b");

    private static readonly Regex Linking = Rule(
        @"(?<= )(?:in the folder|from|into|to|in|at|as|of)(?= )");

    private static readonly Regex BookmarkNumber = Rule(
        @"\b[Bb]ookmark \d+(?:/\d+)?|\(\d+ bookmarks?(?:\(s\))?\)|\b\d+ bookmarks?\b(?:\(s\))?");

    private static readonly Regex BookmarkSet = Rule(
        @"^Bookmark \d+ (?<set>set) at (?:.*\(press again to (?<close>close)\)$)?");

    private static readonly Regex BookmarkClosed = Rule(
        @"^(?:Bookmark \d+ (?<closed>closed)|(?<closed>Closed) bookmark \d+) \(");

    private static readonly Regex Waveform = Rule(@"\b[Ww]aveform\b");

    private static readonly Regex Tag = Rule(@"\b[Tt]ag(?:s|ged|\(s\))?(?![\w(])");

    private static readonly Regex Seeked = Rule(@"^Seeked\b");

    private static readonly Regex Drift = Rule(@"\b[Aa]udio may drift out of sync\b");

    /// <summary>The level the line as a whole is painted at.</summary>
    public static StatusLevel LineLevel(string text, StatusLevel saved) => Paint(text, saved).Level;

    /// <summary>The line cut into pieces, one to a colour.</summary>
    public static IReadOnlyList<(string Text, string? Brush)> Parts(string text, StatusLevel saved)
    {
        var brushes = Paint(text, saved).Brushes;
        var parts = new List<(string, string?)>();
        var start = 0;

        for (var i = 1; i <= text.Length; i++)
        {
            if (i < text.Length && brushes[i] == brushes[start]) continue;
            parts.Add((text[start..i], brushes[start]));
            start = i;
        }

        return parts;
    }

    private static (StatusLevel Level, string?[] Brushes) Paint(string text, StatusLevel saved)
    {
        // Judged from the words for new lines as much as restored ones, so
        // the two cannot differ.
        var level = ConsoleRecolor.LevelFor(text, saved);
        var brushes = new string?[text.Length];
        var plain = level == StatusLevel.Blue;

        void Fill(Capture at, string brush) => Array.Fill(brushes, brush, at.Index, at.Length);

        void Each(Regex words, string brush)
        {
            foreach (Match match in words.Matches(text)) Fill(match, brush);
        }

        // A line that is red or a warning throughout keeps its colour; one
        // that only reads as under way does not count as a warning.
        var wholeLine = level is StatusLevel.Deleted or StatusLevel.Alert or StatusLevel.Failed
                        || ConsoleRecolor.IsProblem(text);

        if (!wholeLine && UnderWay.Match(text) is { Success: true } going)
        {
            Each(Linking, Yellow);
            Fill(going, Yellow);
            plain = true;
        }
        else if (BookmarkSet.Match(text) is { Success: true } set)
        {
            Fill(set.Groups["set"], Yellow);
            if (set.Groups["close"].Success) Fill(set.Groups["close"], Red);
            plain = true;
        }
        else if (BookmarkClosed.Match(text) is { Success: true } closed)
        {
            Fill(closed.Groups["closed"], Red);
            plain = true;
        }
        else if (Seeked.Match(text) is { Success: true } seeked)
        {
            Fill(seeked, Purple);
            plain = true;
        }
        else if (!wholeLine && level != StatusLevel.Warning)
        {
            var done = Finished.Match(text) is { Success: true } first ? first : FinishedLater.Match(text);

            if (done.Success)
            {
                Each(Linking, Green);
                Fill(done, Green);
                plain = true;
            }
        }

        Each(BookmarkNumber, Blue);
        Each(Waveform, Pink);
        Each(Tag, Orange);
        Each(Drift, Red);

        var name = ConsoleNames.In(text);
        for (var i = 0; i < text.Length; i++)
            if (name[i]) brushes[i] = Name;

        return (plain ? StatusLevel.Normal : level, brushes);
    }
}
