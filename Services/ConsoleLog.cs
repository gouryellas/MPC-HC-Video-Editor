using System.Collections.ObjectModel;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>One line of the console log.</summary>
public sealed record ConsoleLine(DateTime At, StatusLevel Level, string Text)
{
    /// <summary>The time, as the log shows it.</summary>
    public string When => At.ToString("HH:mm:ss");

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
        _ => "   "
    };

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
/// In memory only. A log that writes to disk is a log that has to be cleaned
/// up, rotated and asked about on first run, and nothing here is worth any
/// of that — the file beside the executable already exists for the parts
/// that are.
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

    public ObservableCollection<ConsoleLine> Lines { get; } = new();

    /// <summary>Raised after a line is added, for the view to scroll.</summary>
    public event Action? Added;

    public void Add(string text, StatusLevel level = StatusLevel.Normal)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        // The status bar repeats itself — a poll that re-reports the same
        // state, a progress line that ends where it started — and a log of
        // the same sentence forty times is a log nobody reads.
        if (Lines.Count > 0 && Lines[^1].Text == text && Lines[^1].Level == level) return;

        Lines.Add(new ConsoleLine(DateTime.Now, level, text));

        while (Lines.Count > Keep) Lines.RemoveAt(0);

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

    public void Clear() => Lines.Clear();

    /// <summary>Every line, for the clipboard.</summary>
    public string AsText() => string.Join(Environment.NewLine, Lines);
}
