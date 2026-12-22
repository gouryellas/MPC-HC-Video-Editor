using System.IO;
using System.Threading;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Finds the bookmark file a video used to own before it was renamed.
/// </summary>
/// <remarks>
/// <para>
/// A bookmark file says which video it belongs to by recording that video's
/// full path in its header. Rename the video and the two come apart: the path
/// in the header points at a file that is no longer there, the CSV is still
/// called by the old name, and the editor — finding nothing that claims the
/// new name — starts the video with an empty list. The cuts are not lost, but
/// nothing in the program will ever reach them again.
/// </para>
/// <para>
/// There is no record of the rename to consult, so what is left is
/// circumstantial: where the old file was, what it was called, and whether
/// the cuts could have come from this video at all. Each of those is worth
/// points, and the points are added up rather than any one of them being
/// trusted — a folder match alone would pair every video in a folder with
/// every orphan in it.
/// </para>
/// <para>
/// Files written from now on also record the video's size, which a rename
/// does not change. That is the one signal that settles the question by
/// itself, and it is why <see cref="Match.Certain"/> can exist at all.
/// </para>
/// </remarks>
public static class BookmarkSync
{
    /// <summary>At or above this, the pairing is taken without asking.</summary>
    private const int CertainScore = 10;

    /// <summary>Below this, the pairing is not worth putting to anybody.</summary>
    private const int WorthAsking = 6;

    /// <summary>A bookmark file that may belong to a video, and why.</summary>
    /// <param name="CsvPath">The bookmark file.</param>
    /// <param name="ClaimedVideo">The video its header names, which is gone.</param>
    /// <param name="Cuts">How many bookmarks are in it.</param>
    /// <param name="Score">The points its evidence came to.</param>
    /// <param name="Reasons">Those points in words, for the user to judge.</param>
    public sealed record Match(
        string CsvPath,
        string? ClaimedVideo,
        int Cuts,
        int Score,
        IReadOnlyList<string> Reasons)
    {
        /// <summary>Beyond reasonable doubt: adopted without asking.</summary>
        public bool Certain { get; init; }

        /// <summary>The bookmark file's own name, which is what the user sees.</summary>
        public string CsvName => Path.GetFileName(CsvPath);

        /// <summary>The reasons as one line.</summary>
        public string Why => string.Join(", ", Reasons);
    }

    /// <summary>A video and the bookmark file a scan thinks belongs to it.</summary>
    public sealed record Pair(string VideoPath, Match Match)
    {
        public string VideoName => Path.GetFileName(VideoPath);
    }

    // ------------------------------------------------------------------
    // The extra header lines
    // ------------------------------------------------------------------

    /// <summary>Marks the size of the video a bookmark file belongs to.</summary>
    /// <remarks>
    /// Written after <see cref="BookmarkService.VideoHeaderPrefix"/>, never
    /// before it: that one is found by reading the first line and nothing
    /// else. Every loader this program has ever shipped skips a line it
    /// cannot parse as a bookmark, so an older build reads these files
    /// unchanged.
    /// </remarks>
    public const string SizeHeaderPrefix = "#size=";

    /// <summary>The recorded size of the video a bookmark file belongs to, or null.</summary>
    public static long? RecordedSize(string csvPath)
    {
        try
        {
            foreach (var raw in TextFile.ReadAllLines(csvPath))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;

                // The headers are the top of the file. The first line that is
                // not one ends them, and there is nothing to find below.
                if (!line.StartsWith('#')) return null;

                if (line.StartsWith(SizeHeaderPrefix, StringComparison.OrdinalIgnoreCase) &&
                    long.TryParse(line[SizeHeaderPrefix.Length..].Trim(), out var size))
                    return size;
            }
        }
        catch
        {
            // Unreadable: no recorded size, and the name and folder still have
            // something to say.
        }

        return null;
    }

    /// <summary>The size of a file, or null if it is not there to measure.</summary>
    public static long? SizeOf(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : null; }
        catch { return null; }
    }

    // ------------------------------------------------------------------
    // Matching
    // ------------------------------------------------------------------

    /// <summary>
    /// The bookmark file that most likely belongs to this video, or null.
    /// </summary>
    /// <remarks>
    /// Only ever called for a video that has no bookmark file of its own —
    /// a video with cuts has nothing to be reunited with, and asking about
    /// one would be an interruption with no question behind it.
    /// </remarks>
    public static Match? FindFor(string videoPath, BookmarkService bookmarks)
    {
        var matches = Rank(videoPath, Orphans(bookmarks), bookmarks);
        if (matches.Count == 0) return null;

        var best = matches[0];
        if (best.Score < WorthAsking) return null;

        // Certain also means alone. Two files with the same evidence are two
        // answers, and taking one of them silently is taking a guess quietly.
        var runnerUp = matches.Count > 1 ? matches[1].Score : 0;
        return best with { Certain = best.Score >= CertainScore && best.Score - runnerUp >= 3 };
    }

    /// <summary>
    /// Every bookmark file in the folder whose video is no longer where it
    /// said it was.
    /// </summary>
    /// <remarks>
    /// A file whose video is still there is in use and belongs to that video,
    /// whatever else it may resemble. A file with no header at all is in the
    /// scheme the program used before headers existed, and is fair game.
    /// </remarks>
    public static List<(string CsvPath, string? Claimed)> Orphans(BookmarkService bookmarks)
    {
        var result = new List<(string, string?)>();

        string[] files;
        try { files = Directory.GetFiles(PortablePaths.BookmarksFolder, "*.csv"); }
        catch { return result; }

        foreach (var csv in files)
        {
            var claimed = bookmarks.GetVideoPathFor(csv);
            if (claimed is not null && File.Exists(claimed)) continue;

            result.Add((csv, claimed));
        }

        return result;
    }

    /// <summary>The orphans that could be this video's, best first.</summary>
    private static List<Match> Rank(
        string videoPath,
        List<(string CsvPath, string? Claimed)> orphans,
        BookmarkService bookmarks)
    {
        var result = new List<Match>();

        var folder = Path.GetDirectoryName(videoPath) ?? "";
        var stem = Path.GetFileNameWithoutExtension(videoPath);
        var bare = WithoutTags(stem);
        var size = SizeOf(videoPath);

        foreach (var (csvPath, claimed) in orphans)
        {
            var reasons = new List<string>();
            var score = 0;

            // The size of the video this file was written for. A rename does
            // not touch a byte of the file, so a match here is the video
            // itself answering, not a resemblance.
            var recorded = RecordedSize(csvPath);
            if (recorded is not null && size is not null && recorded == size)
            {
                // On its own enough to be certain. The file recorded what the
                // video weighed when the cuts were written, and renaming does
                // not touch a byte — so this is the video answering rather
                // than a resemblance being noticed.
                score += 10;
                reasons.Add("same file size");
            }
            else if (recorded is not null && size is not null)
            {
                // It recorded a size and this is not it. Whatever else looks
                // similar, this file is about some other video.
                continue;
            }

            if (claimed is not null)
            {
                var claimedFolder = Path.GetDirectoryName(claimed) ?? "";
                if (claimedFolder.Length > 0 &&
                    string.Equals(claimedFolder, folder, StringComparison.OrdinalIgnoreCase))
                {
                    score += 4;
                    reasons.Add("same folder");
                }

                var claimedStem = Path.GetFileNameWithoutExtension(claimed);
                if (string.Equals(WithoutTags(claimedStem), bare, StringComparison.OrdinalIgnoreCase))
                {
                    score += 5;
                    reasons.Add("same name apart from tags");
                }
                else if (SharesOpening(claimedStem, stem))
                {
                    score += 2;
                    reasons.Add("name begins the same");
                }
            }
            else
            {
                // No header to go by, so the file's own name is all there is.
                var csvStem = Path.GetFileNameWithoutExtension(csvPath);
                if (string.Equals(WithoutTags(csvStem), bare, StringComparison.OrdinalIgnoreCase))
                {
                    score += 5;
                    reasons.Add("file is named after this video");
                }
                else if (SharesOpening(csvStem, stem))
                {
                    score += 2;
                    reasons.Add("name begins the same");
                }
            }

            var cuts = CountCuts(csvPath, bookmarks);
            if (cuts == 0) continue;

            if (score <= 0) continue;

            result.Add(new Match(csvPath, claimed, cuts, score, reasons));
        }

        return result.OrderByDescending(m => m.Score).ThenBy(m => m.CsvName).ToList();
    }

    /// <summary>How many bookmarks a file holds.</summary>
    private static int CountCuts(string csvPath, BookmarkService bookmarks)
    {
        try { return bookmarks.LoadFromCsv(csvPath).Count; }
        catch { return 0; }
    }

    /// <summary>The name with every bracketed tag taken off the end.</summary>
    private static string WithoutTags(string stem)
    {
        var name = stem;

        while (true)
        {
            var (bare, tag) = FileNameRules.SplitSuffix(name);
            if (string.IsNullOrEmpty(tag) || bare.Length == 0) break;
            name = bare;
        }

        return name.Trim();
    }

    /// <summary>
    /// Whether two names start with enough of the same thing to be the same
    /// video renamed.
    /// </summary>
    /// <remarks>
    /// Two thirds of the shorter name, and at least six characters. Shorter
    /// than that and any two files beginning "clip" are a pair.
    /// </remarks>
    private static bool SharesOpening(string a, string b)
    {
        var shared = 0;
        var limit = Math.Min(a.Length, b.Length);

        while (shared < limit && char.ToLowerInvariant(a[shared]) == char.ToLowerInvariant(b[shared]))
            shared++;

        return shared >= 6 && shared >= limit * 2 / 3;
    }

    // ------------------------------------------------------------------
    // Carrying it out
    // ------------------------------------------------------------------

    /// <summary>
    /// Hands a bookmark file to a video: the header is rewritten and the file
    /// takes the video's name.
    /// </summary>
    /// <returns>Where the file ended up.</returns>
    /// <remarks>
    /// The rename is for the user's benefit only — the header is what the
    /// program reads — but a folder of files named after videos that no
    /// longer exist is the thing that made this hard to see in the first
    /// place. A name already taken keeps the old one rather than overwriting
    /// anything.
    /// </remarks>
    public static string Adopt(string csvPath, string videoPath, BookmarkService bookmarks)
    {
        var cuts = bookmarks.LoadFromCsv(csvPath);

        var wanted = Path.Combine(
            Path.GetDirectoryName(csvPath) ?? PortablePaths.BookmarksFolder,
            Path.GetFileNameWithoutExtension(videoPath) + ".csv");

        var target = csvPath;

        if (!string.Equals(wanted, csvPath, StringComparison.OrdinalIgnoreCase) && !File.Exists(wanted))
        {
            try
            {
                File.Move(csvPath, wanted);
                BookmarkService.MirrorDelete(csvPath);
                target = wanted;
            }
            catch (Exception ex)
            {
                // The name is cosmetic and the header is not. A failed rename
                // is not a reason to leave the pairing undone.
                Diagnostics.Swallowed("BookmarkSync.Rename", ex);
            }
        }

        // Writes the header, the size, and the cuts, and mirrors the result.
        bookmarks.SaveToCsv(target, cuts, videoPath);

        return target;
    }

    // ------------------------------------------------------------------
    // A folder at a time
    // ------------------------------------------------------------------

    /// <summary>
    /// Every video in a folder that has no bookmarks, paired with the orphan
    /// that looks like its.
    /// </summary>
    /// <remarks>
    /// One orphan is offered to one video. The best pairing wins it, and the
    /// videos it did not win go without rather than two of them being handed
    /// the same cuts.
    /// </remarks>
    public static List<Pair> ScanFolder(
        string folder,
        bool recurse,
        BookmarkService bookmarks,
        Func<string, bool> isVideo,
        CancellationToken token = default,
        Action<int, int>? progress = null)
    {
        var pairs = new List<Pair>();

        string[] files;
        try
        {
            files = Directory.GetFiles(folder, "*",
                recurse ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
        }
        catch { return pairs; }

        var orphans = Orphans(bookmarks);
        if (orphans.Count == 0) return pairs;

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Best evidence first across the whole folder, so the strongest
        // pairing gets its file rather than whichever video came first
        // alphabetically.
        var all = new List<Pair>();

        var seen = 0;

        foreach (var video in files)
        {
            token.ThrowIfCancellationRequested();
            progress?.Invoke(++seen, files.Length);

            if (!isVideo(video)) continue;

            // Already has its own bookmarks: nothing to reunite.
            var existing = bookmarks.GetCsvPathForVideo(video);
            if (File.Exists(existing)) continue;

            foreach (var match in Rank(video, orphans, bookmarks))
            {
                if (match.Score < WorthAsking) continue;
                all.Add(new Pair(video, match));
            }
        }

        foreach (var pair in all.OrderByDescending(p => p.Match.Score))
        {
            if (!taken.Add(pair.Match.CsvPath)) continue;
            if (pairs.Any(p => string.Equals(p.VideoPath, pair.VideoPath, StringComparison.OrdinalIgnoreCase)))
                continue;

            pairs.Add(pair);
        }

        return pairs.OrderBy(p => p.VideoName).ToList();
    }
}
