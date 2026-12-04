using System.IO;
using System.Security.Cryptography;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

/// <summary>How a group of files was found to match.</summary>
public enum DuplicateKind
{
    /// <summary>Byte for byte. A match is a fact, not a judgement.</summary>
    Identical,

    /// <summary>
    /// The same length of video and all but the same size on disk — the same
    /// encode written twice, differing by a container field or a byte of
    /// padding rather than by any of its content.
    /// </summary>
    NearIdentical,

    /// <summary>
    /// The same footage encoded differently — a different size, bitrate or
    /// container. Judged from sampled frames, so it is a strong suggestion
    /// rather than a certainty.
    /// </summary>
    SameFootage,

    /// <summary>
    /// The same name in more than one place. Folders only, and about the name
    /// alone — nothing has looked inside them, so it reports a collision
    /// rather than a copy.
    /// </summary>
    SameName
}

/// <summary>One file a scan found.</summary>
public sealed class DuplicateFile
{
    public DuplicateFile(string path, long bytes, double seconds, bool isFolder = false)
    {
        Path = path;
        Bytes = bytes;
        Seconds = seconds;
        IsFolder = isFolder;
    }

    /// <summary>Whether this is a folder rather than a file.</summary>
    /// <remarks>
    /// A folder is reported, never offered for deletion: the scan matched its
    /// name and has not looked inside, so there is nothing here to justify
    /// removing whatever it holds.
    /// </remarks>
    public bool IsFolder { get; }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public long Bytes { get; }

    /// <summary>Length in seconds; zero when it could not be read.</summary>
    public double Seconds { get; }

    public string SizeDisplay => Bytes >= 1024L * 1024 * 1024
        ? $"{Bytes / 1024.0 / 1024 / 1024:0.##} GB"
        : $"{Bytes / 1024.0 / 1024:0.#} MB";
}

/// <summary>A set of files that match each other.</summary>
public sealed class DuplicateGroup
{
    public DuplicateGroup(DuplicateKind kind, IReadOnlyList<DuplicateFile> files, int confidence)
    {
        Kind = kind;
        Files = files;
        Confidence = confidence;
    }

    public DuplicateKind Kind { get; }
    public IReadOnlyList<DuplicateFile> Files { get; }

    /// <summary>
    /// How alike the sampled frames were, as a percentage. Always 100 for an
    /// identical group, where it is not an estimate.
    /// </summary>
    public int Confidence { get; }

    /// <summary>
    /// The lowest frame similarity the group was built on, where that is
    /// what built it. Not the same thing as <see cref="Certainty"/>.
    /// </summary>
    internal const int FootageFloor = 92;

    /// <summary>
    /// How likely it is that these really are copies of each other, as a
    /// percentage.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each pass answers a different question, and they are not equally
    /// worth believing — so this is worked out per kind from what that pass
    /// actually established, rather than from how sure the pass felt.
    /// </para>
    /// <para>
    /// <b>Byte for byte</b> is 100. The whole file hashed the same; there is
    /// nothing left to doubt.
    /// </para>
    /// <para>
    /// <b>Same size and length</b> starts at 97 and comes down as the sizes
    /// and running times spread apart. It never reaches 100 because the
    /// bytes differ, so something about them differs; and a group whose
    /// sizes are a few percent apart is a weaker claim than one whose sizes
    /// differ by a byte of padding.
    /// </para>
    /// <para>
    /// <b>Same footage</b> is a judgement read off sampled frames, and the
    /// pass starts looking at 92% of bits agreeing — which is nowhere near
    /// proof, since two dark shots agree on most bits by accident. So the
    /// range from there to perfect is stretched across the middle of the
    /// scale: it takes near-perfect frames to reach the eighties.
    /// </para>
    /// <para>
    /// <b>Folders sharing a name</b> is 10. The name matched. Nothing has
    /// looked inside them, so this is barely a claim at all.
    /// </para>
    /// </remarks>
    public int Certainty
    {
        get
        {
            if (Files.Count < 2) return 0;

            switch (Kind)
            {
                case DuplicateKind.Identical:
                    return 100;

                case DuplicateKind.SameName:
                    return 10;

                case DuplicateKind.NearIdentical:
                {
                    var biggest = Files.Max(f => f.Bytes);
                    var sizeGap = biggest <= 0
                        ? 0
                        : (double)(biggest - Files.Min(f => f.Bytes)) / biggest;

                    var longest = Files.Max(f => f.Seconds);
                    var timeGap = longest <= 0
                        ? 0
                        : (longest - Files.Min(f => f.Seconds)) / longest;

                    return Pin(97 - (int)Math.Round(sizeGap * 400 + timeGap * 300));
                }

                default:
                {
                    // 92 becomes 0 and 100 becomes 100, then the result is
                    // laid over the middle of the scale rather than the top.
                    var room = Math.Max(1, 100 - FootageFloor);
                    var stretched = (Confidence - FootageFloor) * 100.0 / room;

                    return Pin(35 + (int)Math.Round(Math.Max(0, stretched) * 0.55));
                }
            }
        }
    }

    private static int Pin(int value) => Math.Clamp(value, 1, 100);

    /// <summary>
    /// What could be freed by keeping one of them — every file but the
    /// largest, which is the one a "keep the best copy" rule would keep.
    /// </summary>
    public long RecoverableBytes =>
        Files.Count < 2 ? 0 : Files.Sum(f => f.Bytes) - Files.Max(f => f.Bytes);
}

/// <summary>Where a scan has got to.</summary>
/// <param name="Stage">What it is doing, for the label.</param>
/// <param name="Done">Files finished.</param>
/// <param name="Total">Files to do, or 0 while still counting.</param>
public sealed record DuplicateProgress(string Stage, int Done, int Total)
{
    public double Percent => Total > 0 ? Math.Min(100, (double)Done / Total * 100) : 0;
}

/// <summary>
/// Finds files in a folder that are copies of each other.
/// </summary>
/// <remarks>
/// <para>
/// Two passes, because "duplicate" means two different things and only one of
/// them can be answered for certain. The first finds files that are byte for
/// byte the same — a fact. The second looks for the same footage encoded
/// differently, which can only ever be a strong suggestion, and is therefore
/// reported separately and never acted on without being looked at.
/// </para>
/// <para>
/// Nothing here deletes anything. The scan reports; what to do about it is
/// the caller's business, and the user's.
/// </para>
/// </remarks>
public sealed class DuplicateScanner
{
    private readonly FFmpegService _ffmpeg;

    public DuplicateScanner(FFmpegService ffmpeg) => _ffmpeg = ffmpeg;

    /// <summary>
    /// How much of each end of a file is read before committing to hashing
    /// all of it. Two videos of exactly the same length that differ at all
    /// almost always differ in their header or their tail, so this settles
    /// most non-matches for 128 KB instead of gigabytes.
    /// </summary>
    private const int EdgeBytes = 64 * 1024;

    /// <summary>
    /// Frames sampled from each video for the second pass. Four is enough to
    /// separate different footage of the same length, and each one costs a
    /// seek and a decode.
    /// </summary>
    private static readonly double[] SamplePoints = { 0.15, 0.35, 0.55, 0.75 };

    /// <summary>
    /// How far apart two lengths may be and still be compared. Re-encoding
    /// can shift a duration by a frame or two; anything beyond a second is a
    /// different cut, not a different encode.
    /// </summary>
    private const double DurationToleranceSeconds = 1.0;

    /// <summary>
    /// How alike two fingerprints must be to be reported, as a percentage of
    /// matching bits.
    /// </summary>
    /// <remarks>
    /// Deliberately high. The cost of a missed pair is that the user keeps a
    /// file they might have deleted; the cost of a false pair is that they
    /// are invited to delete something that is not a copy. Those are not the
    /// same mistake.
    /// </remarks>
    private const int SimilarityThreshold = DuplicateGroup.FootageFloor;

    /// <summary>
    /// Finds files that are byte for byte the same.
    /// </summary>
    /// <remarks>
    /// Three narrowing steps, each more expensive than the last and run on
    /// fewer files: group by length, then by the two ends, then by a full
    /// hash. A folder where nothing matches never reads a whole file.
    /// </remarks>
    public async Task<IReadOnlyList<DuplicateGroup>> FindIdenticalAsync(
        IReadOnlyList<string> files,
        IProgress<DuplicateProgress>? progress = null,
        CancellationToken ct = default)
    {
        var bySize = files
            .Select(TryDescribe)
            .Where(f => f is not null && f!.Bytes > 0)
            .GroupBy(f => f!.Bytes)
            .Where(g => g.Count() > 1)
            .ToList();

        var candidates = bySize.SelectMany(g => g).ToList();
        var groups = new List<DuplicateGroup>();
        var done = 0;

        foreach (var sameSize in bySize)
        {
            ct.ThrowIfCancellationRequested();

            // Same length is not the same file; the ends usually settle it.
            var byEdges = new Dictionary<string, List<DuplicateFile>>();

            foreach (var file in sameSize)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new DuplicateProgress("Comparing files", ++done, candidates.Count));

                var key = await Task.Run(() => EdgeHash(file!.Path), ct);
                if (key is null) continue;

                if (!byEdges.TryGetValue(key, out var bucket))
                    byEdges[key] = bucket = new List<DuplicateFile>();

                bucket.Add(file!);
            }

            foreach (var bucket in byEdges.Values.Where(b => b.Count > 1))
            {
                ct.ThrowIfCancellationRequested();

                // Only now is reading everything worth it.
                var byContent = new Dictionary<string, List<DuplicateFile>>();

                foreach (var file in bucket)
                {
                    var hash = await Task.Run(() => FullHash(file.Path), ct);
                    if (hash is null) continue;

                    if (!byContent.TryGetValue(hash, out var exact))
                        byContent[hash] = exact = new List<DuplicateFile>();

                    exact.Add(file);
                }

                groups.AddRange(byContent.Values
                    .Where(g => g.Count > 1)
                    .Select(g => new DuplicateGroup(DuplicateKind.Identical, Ordered(g), 100)));
            }
        }

        return groups;
    }

    /// <summary>
    /// How close two sizes may be and still be called the same encode: a
    /// twentieth of a percent, or 64 KB, whichever is larger.
    /// </summary>
    /// <remarks>
    /// Tight on purpose. Two copies of one encode differ by a container
    /// field, a padding byte, a rewritten index — kilobytes at most. Two
    /// different encodes of the same footage differ by far more than this,
    /// and are the deep scan's business, where frames are actually compared.
    /// </remarks>
    private const double SizeTolerance = 0.0005;
    private const long SizeToleranceFloor = 64 * 1024;

    /// <summary>
    /// How close two durations may be and still be called the same video.
    /// </summary>
    private const double NearDurationSeconds = 0.25;

    /// <summary>
    /// Finds files that are all but byte-identical: the same running time,
    /// and the same size give or take a rounding error.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The gap the exact pass leaves. It groups by exact length, so two
    /// copies of one file differing by a single byte — a container field, a
    /// rewritten index — are never even compared, and nothing short of the
    /// deep scan would look at them again. They are plainly the same video
    /// and ought to be reported as such.
    /// </para>
    /// <para>
    /// Size alone is not enough: two unrelated clips can happen to be within
    /// a kilobyte of each other. Running time is what makes it safe, and it
    /// is the cheap half — so only the files that already have a size
    /// neighbour are probed for it, and a folder with no near-size pairs
    /// costs nothing at all.
    /// </para>
    /// </remarks>
    public async Task<IReadOnlyList<DuplicateGroup>> FindNearIdenticalAsync(
        IReadOnlyList<string> files,
        IProgress<DuplicateProgress>? progress = null,
        CancellationToken ct = default)
    {
        var sized = files.Select(TryDescribe).Where(f => f is not null && f!.Bytes > 0)
                         .Select(f => f!)
                         .OrderBy(f => f.Bytes)
                         .ToList();

        // Files whose size is within tolerance of a neighbour. Everything
        // else cannot pair with anything and is never probed.
        var neighbours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < sized.Count; i++)
        {
            for (int j = i + 1; j < sized.Count && Near(sized[i].Bytes, sized[j].Bytes); j++)
            {
                neighbours.Add(sized[i].Path);
                neighbours.Add(sized[j].Path);
            }
        }

        var candidates = sized.Where(f => neighbours.Contains(f.Path)).ToList();
        if (candidates.Count < 2) return Array.Empty<DuplicateGroup>();

        var timed = new List<DuplicateFile>();
        var done = 0;

        foreach (var file in candidates)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new DuplicateProgress("Reading lengths", ++done, candidates.Count));

            double seconds;
            try { seconds = await _ffmpeg.GetDurationAsync(file.Path); }
            catch (Exception ex) { Diagnostics.Swallowed("DuplicateScan.NearDuration", ex); continue; }

            if (seconds > 0) timed.Add(new DuplicateFile(file.Path, file.Bytes, seconds));
        }

        var groups = new List<DuplicateGroup>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prints = new Dictionary<string, ulong[]>(StringComparer.OrdinalIgnoreCase);

        var probed = 0;

        foreach (var file in timed.OrderByDescending(f => f.Bytes))
        {
            // Counted whether or not this one needs probing, so the bar
            // reaches its end instead of stopping where the skips began.
            progress?.Report(new DuplicateProgress("Checking frames", ++probed, timed.Count));

            if (placed.Contains(file.Path)) continue;

            var candidatesHere = timed
                .Where(other => !placed.Contains(other.Path)
                             && Near(file.Bytes, other.Bytes)
                             && Math.Abs(file.Seconds - other.Seconds) <= NearDurationSeconds)
                .ToList();

            if (candidatesHere.Count < 2) continue;

            // Size and length agreeing is strong, but it is still only an
            // argument from the outside of the file: two unrelated clips of
            // the same length can be padded to the same size by nothing more
            // than coincidence. The frames settle it, and only this handful
            // of files is ever decoded.
            var print = await Remembered(file);
            if (print is null) continue;

            var set = new List<DuplicateFile> { file };

            foreach (var other in candidatesHere.Where(o => o.Path != file.Path))
            {
                ct.ThrowIfCancellationRequested();

                var theirs = await Remembered(other);
                if (theirs is not null && Similarity(print, theirs) >= NearFrameThreshold)
                    set.Add(other);
            }

            if (set.Count < 2) continue;

            foreach (var member in set) placed.Add(member.Path);
            groups.Add(new DuplicateGroup(DuplicateKind.NearIdentical, Ordered(set), 99));
        }

        return groups;

        async Task<ulong[]?> Remembered(DuplicateFile file)
        {
            if (prints.TryGetValue(file.Path, out var known)) return known;

            var made = await FingerprintAsync(file, ct);
            if (made is not null) prints[file.Path] = made;

            return made;
        }
    }

    /// <summary>
    /// How alike the frames of two near-identical candidates must be.
    /// </summary>
    /// <remarks>
    /// Higher than the deep scan's bar, and for a different job. There the
    /// question is whether two encodes show the same footage; here the two
    /// files claim to be the same encode, so their frames should be the same
    /// frames and anything much short of that means they are not.
    /// </remarks>
    private const int NearFrameThreshold = 97;

    /// <summary>Whether two sizes are close enough to be one encode.</summary>
    internal static bool Near(long a, long b)
    {
        var allowed = Math.Max(SizeToleranceFloor, (long)(Math.Max(a, b) * SizeTolerance));
        return Math.Abs(a - b) <= allowed;
    }

    /// <summary>
    /// Finds videos that look like the same footage encoded differently.
    /// </summary>
    /// <param name="files">
    /// What to examine. The caller is expected to have removed anything the
    /// exact pass already accounted for — there is no sense fingerprinting a
    /// file that is already known to be a copy.
    /// </param>
    /// <remarks>
    /// Only files of near enough the same length are compared, which is both
    /// the obvious filter and the one that keeps this from being quadratic
    /// over the whole folder.
    /// </remarks>
    public async Task<IReadOnlyList<DuplicateGroup>> FindSameFootageAsync(
        IReadOnlyList<string> files,
        IProgress<DuplicateProgress>? progress = null,
        CancellationToken ct = default)
    {
        var described = new List<DuplicateFile>();
        var done = 0;

        foreach (var path in files)
        {
            ct.ThrowIfCancellationRequested();
            // Named apart from the near pass's own length-reading: the
            // checklist lists a line per stage, and two lines reading the
            // same would be two steps nobody could tell apart.
            progress?.Report(new DuplicateProgress("Timing the rest", ++done, files.Count));

            var info = TryDescribe(path);
            if (info is null) continue;

            double seconds;
            try { seconds = await _ffmpeg.GetDurationAsync(path); }
            catch (Exception ex) { Diagnostics.Swallowed("DuplicateScan.Duration", ex); continue; }

            if (seconds > 0) described.Add(new DuplicateFile(path, info.Bytes, seconds));
        }

        // Files of a comparable length, in runs. Anything alone in its run
        // cannot match anything and is never decoded.
        var buckets = new List<List<DuplicateFile>>();
        foreach (var file in described.OrderBy(f => f.Seconds))
        {
            var last = buckets.LastOrDefault();
            if (last is not null && Math.Abs(last[^1].Seconds - file.Seconds) <= DurationToleranceSeconds)
                last.Add(file);
            else
                buckets.Add(new List<DuplicateFile> { file });
        }

        var comparable = buckets.Where(b => b.Count > 1).ToList();
        var toFingerprint = comparable.Sum(b => b.Count);
        var groups = new List<DuplicateGroup>();
        done = 0;

        foreach (var bucket in comparable)
        {
            ct.ThrowIfCancellationRequested();

            var prints = new List<(DuplicateFile File, ulong[] Print)>();

            foreach (var file in bucket)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new DuplicateProgress("Comparing footage", ++done, toFingerprint));

                var print = await FingerprintAsync(file, ct);
                if (print is not null) prints.Add((file, print));
            }

            // Simple agglomeration: each file joins the first group it is
            // close enough to. Good enough for copies of one original, which
            // is what this is looking for.
            var open = new List<(List<DuplicateFile> Files, ulong[] Print, List<int> Scores)>();

            foreach (var (file, print) in prints)
            {
                var home = open.FirstOrDefault(g => Similarity(g.Print, print) >= SimilarityThreshold);

                if (home.Files is null)
                    open.Add((new List<DuplicateFile> { file }, print, new List<int>()));
                else
                {
                    home.Scores.Add(Similarity(home.Print, print));
                    home.Files.Add(file);
                }
            }

            groups.AddRange(open
                .Where(g => g.Files.Count > 1)
                .Select(g => new DuplicateGroup(
                    DuplicateKind.SameFootage,
                    Ordered(g.Files),
                    g.Scores.Count > 0 ? g.Scores.Min() : SimilarityThreshold)));
        }

        return groups;
    }

    /// <summary>
    /// Largest first, so the one a "keep the best" rule keeps is at the top
    /// and the rest read as the candidates for removal.
    /// </summary>
    private static IReadOnlyList<DuplicateFile> Ordered(IEnumerable<DuplicateFile> files) =>
        files.OrderByDescending(f => f.Bytes).ThenBy(f => f.Path).ToList();

    private static DuplicateFile? TryDescribe(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new DuplicateFile(path, info.Length, 0) : null;
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("DuplicateScan.Describe", ex);
            return null;
        }
    }

    /// <summary>Both ends of a file, which is what tells copies apart cheaply.</summary>
    private static string? EdgeHash(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();

            var head = new byte[(int)Math.Min(EdgeBytes, stream.Length)];
            stream.ReadExactly(head);
            sha.TransformBlock(head, 0, head.Length, null, 0);

            if (stream.Length > EdgeBytes * 2)
            {
                stream.Seek(-EdgeBytes, SeekOrigin.End);
                var tail = new byte[EdgeBytes];
                stream.ReadExactly(tail);
                sha.TransformBlock(tail, 0, tail.Length, null, 0);
            }

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!);
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("DuplicateScan.EdgeHash", ex);
            return null;
        }
    }

    private static string? FullHash(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(stream));
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("DuplicateScan.FullHash", ex);
            return null;
        }
    }

    /// <summary>
    /// A short signature built from a few frames, one 64-bit average hash per
    /// sample.
    /// </summary>
    /// <remarks>
    /// Each frame is reduced to 8x8 greyscale and turned into a bit per
    /// pixel: set if the pixel is brighter than the frame's own mean. That
    /// survives a change of resolution, bitrate and container — which is the
    /// whole point — while still differing completely between unrelated
    /// shots.
    /// </remarks>
    private async Task<ulong[]?> FingerprintAsync(DuplicateFile file, CancellationToken ct)
    {
        try
        {
            var print = new ulong[SamplePoints.Length];

            for (int i = 0; i < SamplePoints.Length; i++)
            {
                var at = file.Seconds * SamplePoints[i];
                var pixels = await _ffmpeg.GreyThumbnailAsync(file.Path, at, 8, ct);

                if (pixels is null || pixels.Length < 64) return null;
                print[i] = AverageHash(pixels);
            }

            return print;
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("DuplicateScan.Fingerprint", ex);
            return null;
        }
    }

    /// <summary>One bit per pixel: brighter than the frame's mean, or not.</summary>
    internal static ulong AverageHash(byte[] pixels)
    {
        var mean = pixels.Take(64).Select(p => (int)p).Sum() / 64.0;
        ulong bits = 0;

        for (int i = 0; i < 64; i++)
            if (pixels[i] > mean) bits |= 1UL << i;

        return bits;
    }

    /// <summary>
    /// How alike two signatures are, as a percentage of matching bits.
    /// </summary>
    internal static int Similarity(ulong[] a, ulong[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0;

        var same = 0;
        for (int i = 0; i < a.Length; i++)
            same += 64 - System.Numerics.BitOperations.PopCount(a[i] ^ b[i]);

        return (int)Math.Round(same * 100.0 / (a.Length * 64));
    }

    /// <summary>
    /// The kinds of file a scan looks at. Combined, so a scan can take more
    /// than one.
    /// </summary>
    /// <remarks>
    /// <see cref="Everything"/> is not the other four together: it is no
    /// filter at all, which also takes the kinds with no name here — an
    /// archive, a font, a save file. That is why the dialog treats it as the
    /// odd one out rather than as a fifth box.
    /// </remarks>
    [Flags]
    public enum FileKinds
    {
        None = 0,
        Images = 1,
        Videos = 2,
        Documents = 4,
        Audio = 8,
        Executables = 16,

        /// <summary>Every file, whatever it is.</summary>
        Everything = 32
    }

    /// <summary>
    /// Every file of the wanted kinds under a folder, in a stable order.
    /// </summary>
    /// <remarks>
    /// Folders that cannot be read are stepped over rather than ending the
    /// walk — one permission-denied directory should not cost the scan the
    /// rest of the tree.
    /// </remarks>
    public static IReadOnlyList<string> FindFiles(string folder, bool recursive,
                                                  CancellationToken ct = default,
                                                  FileKinds kinds = FileKinds.Videos)
    {
        var found = new List<string>();

        if (kinds == FileKinds.None) return found;

        var pending = new Stack<string>();
        pending.Push(folder);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                    if (Wanted(file, kinds)) found.Add(file);

                if (recursive)
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                        pending.Push(sub);
            }
            catch (Exception ex)
            {
                Diagnostics.Swallowed("DuplicateScan.Walk", ex);
            }
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    /// <summary>
    /// Folders under <paramref name="folder"/> that share a name with another
    /// one, grouped by that name.
    /// </summary>
    /// <remarks>
    /// About the name and nothing else. Two folders called "Holiday" in
    /// different places are worth seeing — it is usually where one lot of
    /// files was copied and then added to — but whether they hold the same
    /// thing is a question this does not ask, so the group is reported and
    /// never offered for deletion.
    /// </remarks>
    public static IReadOnlyList<DuplicateGroup> FindFoldersByName(string folder, bool recursive,
                                                                  CancellationToken ct = default)
    {
        var byName = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(folder);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);

                    if (!byName.TryGetValue(name, out var places))
                        byName[name] = places = new List<string>();

                    places.Add(sub);

                    if (recursive) pending.Push(sub);
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Swallowed("DuplicateScan.Folders", ex);
            }
        }

        var groups = new List<DuplicateGroup>();

        foreach (var pair in byName.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (pair.Value.Count < 2) continue;

            pair.Value.Sort(StringComparer.OrdinalIgnoreCase);

            groups.Add(new DuplicateGroup(
                DuplicateKind.SameName,
                pair.Value.Select(p => new DuplicateFile(p, 0, 0, isFolder: true)).ToList(),
                100));
        }

        return groups;
    }

    /// <summary>Whether a file is one of the kinds asked for.</summary>
    /// <remarks>
    /// The extension lists live in <see cref="FileCategories"/>, which
    /// Organize files sorts by — one list, so the scan and the sort can never
    /// disagree about what an .flac is.
    /// </remarks>
    private static bool Wanted(string path, FileKinds kinds)
    {
        if (kinds.HasFlag(FileKinds.Everything)) return true;

        return FileCategories.Of(path) switch
        {
            FileCategory.Videos => kinds.HasFlag(FileKinds.Videos),
            FileCategory.Images => kinds.HasFlag(FileKinds.Images),
            FileCategory.Audio => kinds.HasFlag(FileKinds.Audio),
            FileCategory.Documents => kinds.HasFlag(FileKinds.Documents),
            FileCategory.Executables => kinds.HasFlag(FileKinds.Executables),
            _ => false
        };
    }
}
