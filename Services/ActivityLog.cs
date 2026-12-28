using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using MpcHcVideoEditor.Helpers;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// The console log's file on disk: one file, written always.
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
    /// <summary>How many days of entries are kept.</summary>
    /// <remarks>
    /// A month answers "what did I do last Tuesday", which is what anybody
    /// asks a log of this kind, and a day of heavy work is a few hundred
    /// kilobytes.
    /// </remarks>
    public const int KeepDays = 30;

    /// <summary>The one file's name, in both folders.</summary>
    public const string FileName = "activity.log";

    private static readonly object Gate = new();
    private static DateTime _tidiedOn;

    /// <summary>The folder beside the executable holding the files.</summary>
    public static string Folder => PortablePaths.DataFolder("Logs");

    /// <summary>The %APPDATA% copy of it.</summary>
    public static string BackupFolder => Path.Combine(PortablePaths.BackupFolder, "Logs");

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
                // At the first line of a run, and again when the date turns
                // over under a program left open.
                if (_tidiedOn != DateTime.Today)
                {
                    _tidiedOn = DateTime.Today;
                    Tidy(Folder, DateTime.Today);
                    Tidy(BackupFolder, DateTime.Today);
                }

                var text = Render(line) + Environment.NewLine;

                File.AppendAllText(Path.Combine(Folder, FileName), text, Encoding.UTF8);

                Directory.CreateDirectory(BackupFolder);
                File.AppendAllText(Path.Combine(BackupFolder, FileName), text, Encoding.UTF8);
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

    /// <summary>The last <paramref name="count"/> entries written, oldest first.</summary>
    public static List<ConsoleLine> Tail(int count)
    {
        var result = new List<ConsoleLine>();
        if (count <= 0) return result;

        try
        {
            var file = Path.Combine(Folder, FileName);
            if (!File.Exists(file)) return result;

            result = Entries(File.ReadAllLines(file))
                .TakeLast(count)
                .Select(Parse)
                .OfType<ConsoleLine>()
                .ToList();
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("ActivityLog.Tail", ex);
        }

        return result;
    }

    /// <summary>Groups a file's lines into entries.</summary>
    /// <remarks>
    /// A failure's reason can run over several lines. Only the first carries
    /// a stamp, so the others belong to the entry above them.
    /// </remarks>
    private static List<string> Entries(IEnumerable<string> lines)
    {
        var entries = new List<string>();

        foreach (var line in lines)
        {
            if (Written.IsMatch(line) || entries.Count == 0) entries.Add(line);
            else entries[^1] += Environment.NewLine + line;
        }

        return entries;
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
        @"  (?<mark>.{3})  (?<text>.*)\z",
        RegexOptions.Compiled | RegexOptions.Singleline);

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
            "!! " => StatusLevel.Alert,
            "** " => StatusLevel.Pink,
            "## " => StatusLevel.Blue,
            _ => StatusLevel.Normal
        };

        return new ConsoleLine(at, level, text);
    }

    /// <summary>
    /// Drops entries older than <see cref="KeepDays"/> from a folder's log,
    /// taking in the one-file-a-day logs that came before it.
    /// </summary>
    /// <remarks>
    /// The new file is written beside the old one and swapped in, so a
    /// program closed half way through leaves the log as it was. The daily
    /// files go only once their entries are in place.
    /// </remarks>
    public static void Tidy(string folder, DateTime today)
    {
        try
        {
            if (!Directory.Exists(folder)) return;

            var target = Path.Combine(folder, FileName);

            var daily = Directory.GetFiles(folder, "*.log")
                .Where(f => DateTime.TryParseExact(
                    Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var current = File.Exists(target)
                ? Entries(File.ReadAllLines(target))
                : new List<string>();

            // Already there if the program stopped between the swap and the
            // deletes last time.
            var known = new HashSet<string>(current);

            var all = daily
                .SelectMany(f => Entries(File.ReadAllLines(f)))
                .Where(e => !known.Contains(e))
                .Concat(current)
                .ToList();

            var cutoff = today.AddDays(-KeepDays);

            // A stable sort, so lines sharing a minute keep their order. An
            // entry with no readable date is damage, and is kept.
            var kept = all
                .Select(e => (Entry: e, At: Parse(e)?.At))
                .Where(x => x.At is null || x.At.Value.Date >= cutoff)
                .OrderBy(x => x.At ?? DateTime.MinValue)
                .Select(x => x.Entry)
                .ToList();

            if (daily.Count == 0 && kept.Count == current.Count) return;

            var temp = target + ".tmp";
            File.WriteAllLines(temp, kept, Encoding.UTF8);
            File.Move(temp, target, overwrite: true);

            foreach (var file in daily) File.Delete(file);
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("ActivityLog.Tidy", ex);
        }
    }
}
