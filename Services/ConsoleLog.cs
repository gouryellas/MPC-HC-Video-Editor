using System.Collections.ObjectModel;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>One line of the console log.</summary>
public sealed record ConsoleLine(DateTime At, StatusLevel Level, string Text)
{
    /// <summary>When the line was written: the date and the time.</summary>
    /// <remarks>
    /// Both, always. A log kept between sessions holds lines from any day,
    /// and "09:14:02" with no date in front of it reads as this morning
    /// whatever week it came from. The same shape the file uses, so a line
    /// read on screen and the same line read in the file match. Written the
    /// way a clock is read rather than the way a computer sorts.
    /// </remarks>
    public string When => At.ToString("M/d/yyyy h:mm tt",
                                      System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The mark at the head of the line, standing in for the colour.
    /// </summary>
    /// <remarks>
    /// Printed as well as coloured, because a log is the thing somebody
    /// copies into a bug report and the colour does not survive the paste.
    /// </remarks>
    public string Mark => Level switch
    {
        StatusLevel.Ok => "ok ",
        StatusLevel.Working => "…  ",
        StatusLevel.Failed => "err",
        StatusLevel.Title => ">  ",
        StatusLevel.Warning => "!  ",
        StatusLevel.Deleted => "del",
        StatusLevel.Alert => "!! ",
        StatusLevel.Pink => "** ",
        StatusLevel.Blue => "## ",
        _ => "   "
    };

    private const string Pink = "ConsolePink", Green = "StatusOk", Yellow = "ValueYellow",
                         Blue = "ConsoleBlue", Red = "StatusError",
                         Name = "ConsoleLogText";

    private const string InTheFolder = "in the folder";

    /// <summary>
    /// The line cut where its colour changes: each piece with the theme
    /// resource it is painted, or null for the line's own colour.
    /// </summary>
    /// <remarks>
    /// Words are found by where they stand, never by searching the whole
    /// line, so a file or folder named "Created" or "in the folder" is left
    /// alone.
    /// </remarks>
    public IReadOnlyList<(string Text, string? Brush)> Parts
    {
        get
        {
            var parts = new List<(string, string?)>();
            var done = 0;

            void Paint(int at, int length, string brush)
            {
                if (at > done) parts.Add((Text[done..at], null));
                parts.Add((Text.Substring(at, length), brush));
                done = at + length;
            }

            bool Starts(string with) => Text.StartsWith(with, StringComparison.Ordinal);

            if (Text == "Waveform loaded")
            {
                Paint(0, "Waveform".Length, Pink);
                Paint("Waveform ".Length, "loaded".Length, Green);
            }
            else if (Starts("Loaded:")) Paint(0, "Loaded:".Length, Green);
            else if (Starts("Loading "))
            {
                Paint(0, "Loading".Length, Yellow);
                if (Starts("Loading waveform")) Paint("Loading ".Length, "waveform".Length, Pink);
            }
            else if (Starts("Trimming segment"))
            {
                Paint(0, "Trimming segment".Length, Yellow);

                // Placed by what follows the quoted name, so the same words
                // inside a name are never picked up.
                if (TrimmedSegment.Match(Text) is { Success: true } trim)
                {
                    Paint(trim.Groups[1].Index, trim.Groups[1].Length, Yellow);
                    Paint(trim.Groups[2].Index, trim.Groups[2].Length, Yellow);
                }
            }
            else if (Starts("Trimming")) Paint(0, "Trimming".Length, Yellow);
            else if (Starts("Concatenating")) Paint(0, "Concatenating".Length, Yellow);
            else if (Starts("Checking ")) Paint(0, "Checking".Length, Yellow);
            else if (BookmarkSet.Match(Text) is { Success: true } set)
            {
                Paint(0, set.Groups[1].Length, Blue);
                Paint(set.Groups[2].Index, set.Groups[2].Length, Yellow);
                if (set.Groups[3].Success) Paint(set.Groups[3].Index, set.Groups[3].Length, Red);
            }
            else if (BookmarkClosed.Match(Text) is { Success: true } closed)
            {
                Paint(0, closed.Groups[1].Length, Blue);
                Paint(closed.Groups[2].Index, closed.Groups[2].Length, Red);
            }
            // The same event as a drag on the timeline words it.
            else if (ClosedBookmark.Match(Text) is { Success: true } dragged)
            {
                Paint(0, dragged.Groups[1].Length, Red);
                Paint(dragged.Groups[2].Index, dragged.Groups[2].Length, Blue);
            }
            else if (Starts("Created "))
            {
                Paint(0, "Created".Length, Green);

                // The last one, and only with its quote: a path cannot hold a
                // quote, so nothing inside a name can look like this.
                var folder = Text.LastIndexOf(InTheFolder + " \"", StringComparison.Ordinal);
                if (folder >= done) Paint(folder, InTheFolder.Length, Green);

                // And the "in" before the time, which follows the folder's
                // closing quote.
                var took = Text.LastIndexOf("\" in ", StringComparison.Ordinal);
                if (folder >= 0 && took >= done) Paint(took + 2, "in".Length, Green);
            }

            // The bookmark count, only where one is written: at the end of
            // these two lines. A name that reads the same is further in.
            if ((Starts("Loaded: ") || Starts("Paired ")) && BookmarkCount.Match(Text) is { Success: true } count
                && count.Index >= done)
                Paint(count.Index, count.Length, Blue);

            if (done < Text.Length) parts.Add((Text[done..], null));
            return WhitenNames(parts);
        }
    }

    /// <summary>Cuts the pieces again around names, which are white.</summary>
    private List<(string, string?)> WhitenNames(List<(string Text, string? Brush)> parts)
    {
        var name = ConsoleNames.In(Text);
        var result = new List<(string, string?)>();
        var at = 0;

        foreach (var (text, brush) in parts)
        {
            var start = 0;
            for (var i = 1; i <= text.Length; i++)
            {
                if (i < text.Length && name[at + i] == name[at + start]) continue;
                result.Add((text[start..i], name[at + start] ? Name : brush));
                start = i;
            }

            at += text.Length;
        }

        return result;
    }

    private static readonly System.Text.RegularExpressions.Regex TrimmedSegment =
        new(@"^Trimming segment \d+/\d+:  ""[^""]*"" (from) [^""]* (at) [^""]*$");

    private static readonly System.Text.RegularExpressions.Regex BookmarkSet =
        new(@"^(Bookmark \d+) (set) at (?:.*\(press again to (close)\)$)?");

    private static readonly System.Text.RegularExpressions.Regex BookmarkClosed =
        new(@"^(Bookmark \d+) (closed) \(");

    private static readonly System.Text.RegularExpressions.Regex ClosedBookmark =
        new(@"^(Closed) (bookmark \d+) \(");

    private static readonly System.Text.RegularExpressions.Regex BookmarkCount =
        new(@"\(\d+ bookmarks?(\(s\))?\)$");

    /// <summary>Whether coloured words make the rest of the line plain.</summary>
    /// <remarks>Not for a bookmark count, which leaves the line as it was.</remarks>
    public bool PlainAroundWords => Parts.Any(p => p.Brush is not null && p.Brush != Blue && p.Brush != Name);

    /// <summary>The level the line as a whole is painted at.</summary>
    /// <remarks>Plain around coloured words, whatever it was written as.</remarks>
    public StatusLevel ShownLevel => PlainAroundWords ? StatusLevel.Normal : Level;

    /// <summary>The whole line, for copying out.</summary>
    public override string ToString() => $"{When}  {Mark}  {Text}";
}

/// <summary>
/// What has happened since the program was opened.
/// </summary>
/// <remarks>
/// <para>
/// The status bar says one thing at a time and forgets it the moment the
/// next thing happens, which is fine while watching it and no use at all
/// afterwards — "it said something went wrong, I did not catch what" is the
/// usual way a problem gets reported. This keeps the same messages in order,
/// with the time and the outcome, until the program closes.
/// </para>
/// <para>
/// Not the diagnostics file. That records exceptions for whoever is fixing
/// the program; this records actions for whoever is using it, in the same
/// words the status bar used.
/// </para>
/// <para>
/// Every line also goes to <see cref="ActivityLog"/>, which keeps one file
/// beside the executable. What is on screen is a window onto that: how
/// many lines it shows, and whether it comes back filled after a restart,
/// are settings. What is written down is not.
/// </para>
/// </remarks>
public sealed class ConsoleLog
{
    /// <summary>
    /// How many lines are kept.
    /// </summary>
    /// <remarks>
    /// A session that renames four thousand files would otherwise hold four
    /// thousand lines of it. The oldest go first: the end of the log is the
    /// part anybody is reading.
    /// </remarks>
    public const int Keep = 500;

    /// <summary>The fewest lines the console may be asked to show.</summary>
    public const int Fewest = 1;

    /// <summary>
    /// How many lines this one keeps on screen, between
    /// <see cref="Fewest"/> and <see cref="Keep"/>.
    /// </summary>
    /// <remarks>
    /// Only what is shown. The file keeps everything either way, so a
    /// console set to twenty lines is a short view of a long record rather
    /// than a short record.
    /// </remarks>
    public int Limit
    {
        get => _limit;
        set
        {
            _limit = Math.Clamp(value, Fewest, Keep);
            Trim();
        }
    }

    private int _limit = Keep;

    /// <summary>
    /// The console this session is writing to, for the places that have no
    /// view model to reach it through.
    /// </summary>
    /// <remarks>
    /// The dialogs that rename and delete files are windows of their own
    /// doing their own work, and what they do is exactly what a record is
    /// kept for. Set once, when the view model is built.
    /// </remarks>
    public static ConsoleLog? Current { get; set; }

    /// <summary>Writes a line to this session's console, wherever from.</summary>
    /// <remarks>
    /// With no console yet — a dialog shown before the window, or a test —
    /// the line still reaches the file, because the file is the record and
    /// the console is only the view of it.
    /// </remarks>
    public static void Line(string text, StatusLevel level = StatusLevel.Normal)
    {
        if (Current is not null) Current.Add(text, level);
        else if (!string.IsNullOrWhiteSpace(text))
            ActivityLog.Write(new ConsoleLine(DateTime.Now, level, text));
    }

    public ObservableCollection<ConsoleLine> Lines { get; } = new();

    /// <summary>Raised after a line is added, for the view to scroll.</summary>
    public event Action? Added;

    public void Add(string text, StatusLevel level = StatusLevel.Normal)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        // The work that is worth logging is the work that runs off the UI
        // thread — renaming a folder of files, deleting duplicates — and
        // the collection behind this one is bound to a list on screen,
        // which may only be touched from the thread that owns it.
        //
        // A line written from this thread while others are still queued
        // joins the queue rather than jumping it: the summary at the end
        // of a rename was landing above the last file it was summing up.
        var ui = System.Windows.Application.Current?.Dispatcher;

        if (ui is not null && (!ui.CheckAccess() || Volatile.Read(ref _waiting) > 0))
        {
            Interlocked.Increment(ref _waiting);

            ui.BeginInvoke(() =>
            {
                try { Write(text, level); }
                finally { Interlocked.Decrement(ref _waiting); }
            });

            return;
        }

        Write(text, level);
    }

    /// <summary>How many lines are queued for the UI thread.</summary>
    private int _waiting;

    /// <summary>Adds the line, on the thread that owns the collection.</summary>
    private void Write(string text, StatusLevel level)
    {
        // The status bar repeats itself — a poll that re-reports the same
        // state, a progress line that ends where it started — and a log of
        // the same sentence forty times is a log nobody reads.
        if (Lines.Count > 0 && Lines[^1].Text == text && Lines[^1].Level == level) return;

        var line = new ConsoleLine(DateTime.Now, level, text);

        Lines.Add(line);
        ActivityLog.Write(line);

        Trim();

        Added?.Invoke();
    }

    /// <summary>A line naming a file, with its full path.</summary>
    /// <remarks>
    /// The path on its own line rather than run into the sentence: a long
    /// one pushes the words that matter off the right-hand edge, and the
    /// name is what is being read while the path is what is being copied.
    /// </remarks>
    public void AddFile(string what, string path, StatusLevel level = StatusLevel.Ok)
    {
        Add($"{what}  {System.IO.Path.GetFileName(path)}", level);
        Add($"        {path}");
    }

    /// <summary>Drops the oldest lines down to <see cref="Limit"/>.</summary>
    /// <remarks>
    /// The oldest go first: the end of the log is the part anybody is
    /// reading.
    /// </remarks>
    private void Trim()
    {
        while (Lines.Count > _limit) Lines.RemoveAt(0);
    }

    /// <summary>
    /// Fills the console from the file, for a session picking up where the
    /// last one left off.
    /// </summary>
    /// <remarks>
    /// Written straight into the collection rather than through
    /// <see cref="Add"/>, which would write every restored line back to the
    /// file it was just read from.
    /// </remarks>
    public void Restore(IEnumerable<ConsoleLine> lines)
    {
        foreach (var line in lines)
            Lines.Add(line with
            {
                Text = ConsoleRecolor.TextFor(line.Text),
                Level = ConsoleRecolor.LevelFor(line.Text, line.Level)
            });

        Trim();
        Added?.Invoke();
    }

    /// <summary>Empties what is on screen. The file is untouched.</summary>
    public void Clear() => Lines.Clear();

    /// <summary>Every line, for the clipboard.</summary>
    public string AsText() => string.Join(Environment.NewLine, Lines);
}
