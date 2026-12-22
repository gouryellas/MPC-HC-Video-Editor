using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using MpcHcVideoEditor.Helpers;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// The console log's file on disk: one file a day, written always.
/// </summary>
/// <remarks>
/// <para>
/// Not a setting. The console can be told to come back with its lines after
/// a restart, and that is only possible if something was written down in the
/// first place — two switches for one mechanism would mean a tick box whose
/// off state silently breaks another one. So the file is simply always kept,
/// and the settings decide what is shown from it.
/// </para>
/// <para>
/// Not the diagnostics file either. That records exceptions for whoever is
/// fixing the program; this records actions for whoever is using it, in the
/// same words the status bar used.
/// </para>
/// <para>
/// Mirrored under %APPDATA% for the reason bookmarks and settings are:
/// upgrading by replacing the program folder would otherwise take the whole
/// history with it.
/// </para>
/// </remarks>
public static class ActivityLog
{
    /// <summary>How many days of files are kept.</summary>
    /// <remarks>
    /// A month answers "what did I do last Tuesday", which is what anybody
    /// asks a log of this kind, and a day of heavy work is a few hundred
    /// kilobytes.
    /// </remarks>
    public const int KeepDays = 30;

    private static readonly object Gate = new();
    private static bool _tidied;

    /// <summary>The folder beside the executable holding the files.</summary>
    public static string Folder => PortablePaths.DataFolder("Logs");

    /// <summary>The %APPDATA% copy of it.</summary>
    public static string BackupFolder => Path.Combine(PortablePaths.BackupFolder, "Logs");

    /// <summary>The file a given day's lines go to.</summary>
    public static string FileFor(DateTime day) =>
        Path.Combine(Folder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");

    /// <summary>Appends one line, here and to the mirror.</summary>
    /// <remarks>
    /// Failure is swallowed: a log that stops the work it is recording is
    /// worse than no log. The miss goes to diagnostics, where a folder that
    /// has been unwritable since January can be found before the day it is
    /// needed.
    /// </remarks>
    public static void Write(ConsoleLine line)
    {
        try
        {
            lock (Gate)
            {
                if (!_tidied) { _tidied = true; Tidy(); }

                var text = Render(line) + Environment.NewLine;
                var name = Path.GetFileName(FileFor(line.At));

                File.AppendAllText(FileFor(line.At), text, Encoding.UTF8);

                Directory.CreateDirectory(BackupFolder);
                File.AppendAllText(Path.Combine(BackupFolder, name), text, Encoding.UTF8);
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("ActivityLog.Write", ex);
        }
    }

    /// <summary>One line as the file holds it.</summary>
    /// <remarks>
    /// The date as well as the time, which the console on screen leaves out:
    /// a file read next month has no "today" to be read against.
    /// </remarks>
    private static string Render(ConsoleLine line) =>
        $"{line.When}  {line.Mark}  {line.Text}";

    /// <summary>The last <paramref name="count"/> lines written, oldest first.</summary>
    /// <remarks>
    /// Walks back through the files, newest first, until it has enough — a
    /// morning's work does not start the count again at midnight.
    /// </remarks>
    public static List<ConsoleLine> Tail(int count)
    {
        var result = new List<ConsoleLine>();
        if (count <= 0) return result;

        try
        {
            var files = Directory.Exists(Folder)
                ? Directory.GetFiles(Folder, "*.log").OrderByDescending(f => f).ToList()
                : new List<string>();

            foreach (var file in files)
            {
                var lines = File.ReadAllLines(file);

                for (var i = lines.Length - 1; i >= 0 && result.Count < count; i--)
                    if (Parse(lines[i]) is { } parsed)
                        result.Add(parsed);

                if (result.Count >= count) break;
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("ActivityLog.Tail", ex);
        }

        result.Reverse();
        return result;
    }

    /// <summary>The stamps a written line may carry.</summary>
    /// <remarks>
    /// The second is what files written before the stamp was made readable
    /// hold. Kept so that a log from an older build still comes back into
    /// the console rather than being skipped as unreadable.
    /// </remarks>
    private static readonly string[] Stamps =
    {
        "M/d/yyyy h:mm tt",
        "yyyy-MM-dd HH:mm:ss"
    };

    /// <summary>The shape of a written line, for reading one back.</summary>
    private static readonly Regex Written = new(
        @"^(?<when>\d{1,2}/\d{1,2}/\d{4} \d{1,2}:\d{2} [AP]M|\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})" +
        @"  (?<mark>.{3})  (?<text>.*)$",
        RegexOptions.Compiled);

    /// <summary>Reads a written line back, or null if it is not one.</summary>
    private static ConsoleLine? Parse(string raw)
    {
        // Matched rather than split: the mark is three characters that can
        // themselves be spaces, and the words after it keep whatever
        // spacing they were given — a path line is indented on purpose.
        var match = Written.Match(raw);
        if (!match.Success) return null;

        if (!DateTime.TryParseExact(match.Groups["when"].Value, Stamps,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return null;

        var mark = match.Groups["mark"].Value;
        var text = match.Groups["text"].Value;

        var level = mark switch
        {
            "ok " => StatusLevel.Ok,
            "…  " => StatusLevel.Working,
            "err" => StatusLevel.Failed,
            ">  " => StatusLevel.Title,
            "!  " => StatusLevel.Warning,
            "del" => StatusLevel.Deleted,
            _ => StatusLevel.Normal
        };

        return new ConsoleLine(at, level, text);
    }

    /// <summary>Drops files older than <see cref="KeepDays"/>.</summary>
    private static void Tidy()
    {
        var cutoff = DateTime.Today.AddDays(-KeepDays);

        foreach (var folder in new[] { Folder, BackupFolder })
        {
            if (!Directory.Exists(folder)) continue;

            foreach (var file in Directory.GetFiles(folder, "*.log"))
            {
                var name = Path.GetFileNameWithoutExtension(file);

                if (DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var day) && day < cutoff)
                    File.Delete(file);
            }
        }
    }
}
