using System.Text.RegularExpressions;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Where a console line names a file, a folder or a path.
/// </summary>
/// <remarks>
/// Names are white whatever colour the line around them is. They are found by
/// the shape of each message, so a new or reworded message that names a file
/// without quotes wants a pattern here.
/// </remarks>
public static class ConsoleNames
{
    private const string Ext =
        "mp4|mkv|avi|mov|wmv|webm|flv|m4v|ts|mpg|mpeg|mp3|m4a|wav|jpg|jpeg|png|gif|webp|bmp|tif|tiff|csv|pls|m3u|m3u8|txt|json";

    private static readonly Regex[] Shapes = new[]
    {
        // Anything quoted, and any full path.
        @"(?<n>""[^""\r\n]*"")",
        @"(?<n>[A-Za-z]:\\[^""\r\n]*?)(?=$| — |"")",
        // "name.ext: what went wrong", one to a line in an error.
        @"(?:^| — |\n)(?!\w+ segment \d+/\d+ as )(?<n>[^\r\n—]+?\.(?:" + Ext + @"))(?=: )",

        @"^Loaded: (?<n>.*?)(?=  \(\d+ bookmarks?\)$|$)",
        @"^Loaded \d+ bookmark\(s\) from (?<n>.+)$",
        @"^Loaded(?: empty)? playlist: (?<n>.*?)(?= — | \([^()]*\)$|$)",
        @"^Opened \d+ video\(s\) from (?<n>.*?)(?= \(\d+ missing|$)",
        @"^Opened: (?<n>.+)$",
        @"^Opened (?!bookmark |\d+ video)(?<n>.*?)(?= — |$)",
        @"^Saved (?<n>.*?)(?= — |$)",
        @"^Deleted playlist: (?<n>.+)$",
        @"^Deleted duplicate  (?<n>.+)$",
        @"^Deleted (?!bookmark \d|\d|playlist:|duplicate)(?<n>.+)$",
        @"^Could not delete  (?<n>.*?)(?= — |$)",
        @"^Added quick save shortcut: (?<n>.+)$",
        @"^Added (?!bookmark |quick save|\d)(?<n>.*?) → (?<n>.+)$",
        @"^Added \d+ (?:clips|file\(s\)) → (?<n>.*?)(?= \(\d+ already|$)",
        @"^(?:Exported \d+|Wrote \d+ chapters|Saving clip \d+)[^→]* → (?<n>.+)$",
        @"^Wrote \d+ .*? to (?<n>.+)$",
        @"^Cropped to .*? wrote (?<n>.+)$",
        @"^Imported \d+ bookmarks? from (?<n>.*?)(?= — |$)",
        @"^Removed entry \d+ from (?<n>.+)$",
        @"^Removed \d+ (?:entry|entries) from (?<n>.*?)(?= — |$)",
        @"^Removed (?:from recent list|quick save shortcut|shortcut): (?<n>.+)$",
        @"^(?:Shortcut added|Renamed shortcut to|Cleared loaded playlist): (?<n>.+)$",
        @"^Created playlist:?\s+(?<n>.+)$",
        @"^Created \d+ clip\(s\): (?<n>.*?)(?= in the folder "")",
        @"^Quick save set to (?<n>.+)$",
        @"^(?:Converting|Compressing|Watermarking|Cleaning) (?!file |image |\d)(?<n>.*?)…$",
        @"^Extracting: (?<n>.+)$",
        // What an operation reads, on its opening line.
        @"^(?:Merging|Trimming cut|Merging cuts|Splitting clips|Quick save|Converting video|Stripping audio|" +
        @"Removing silences|Adding watermark|Stripping metadata|Writing chapters|Cropping video|" +
        @"Exporting (?:GIF|WebP)|Building thumbnail sheets|Saving thumbnails|Organizing files|" +
        @"Sorting \d+ scene\(s\)|Compressing to [\d.,]+ MB|Converting images to [^:""]+?|" +
        @"Resizing images to \d+ × \d+|Rotating images (?:left|right|upside down)) from (?<n>.+)$",
        // And what each step writes.
        @"^(?:Trimming|Merging|Keeping|Splitting|Exporting) segment \d+/\d+ as (?<n>.+?)(?=:?  ?from \d[\d:.]* - |$)",
        @"^(?:(?:Converting|Resizing|Rotating|Compressing|Watermarking|Cleaning|Extracting|Stripping) " +
        @"(?:image|file)|Merging file) [\d,]+/[\d,]+:  ""[^""]*""(?: at [^""]*?)? as (?<n>.+)$",
        @"^(?:Concatenating (?:segments|files)|Encoding to \w+|Writing chapters|Cropping video|Saving clip \d+) as (?<n>.+)$",
        @"^Saving (?:sheets|thumbnails) as (?<n>.+?) onwards$",
        @"^(?:Naming tag|Tag added|Tag renamed to|Removed tag|Tag on|Tag off): (?<n>.+)$",
        @"removed from History: (?<n>.+)$",
        @"^(?<n>.+?): (?=every entry|none of the|nothing confirmed|\d+ (?:entry|entries) are)",
        @"^(?<n>.+?) is (?:empty — nothing|not connected)",
        @"^None of the \d+ files in (?<n>.+?) were found",
        @"^Found .*? — (?<n>.+?) now points",
        @"^Relocated \d+ of \d+ (?:entry|entries) in (?<n>.+)$",
        @"could be found under (?<n>.+?)\.$",
        @"^Searching (?!for )(?<n>.+?)(?= — |…|$)",
        @"^Nothing readable in (?<n>.+?)\.$",
    }.Select(p => new Regex(p, RegexOptions.Compiled)).ToArray();

    /// <summary>One flag a character: whether it is part of a name.</summary>
    public static bool[] In(string text)
    {
        var name = new bool[text.Length];

        foreach (var shape in Shapes)
            foreach (Match match in shape.Matches(text))
                foreach (Capture found in match.Groups["n"].Captures)
                    Array.Fill(name, true, found.Index, found.Length);

        return name;
    }
}
