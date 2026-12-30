using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

public class FFmpegProgressEventArgs : EventArgs
{
    public string Message { get; init; } = "";
    public int Current { get; init; }
    public int Total { get; init; }

    /// <summary>
    /// What this step is working on, spelled out, when there is more to
    /// say than the step itself.
    /// </summary>
    /// <remarks>
    /// Kept apart from <see cref="Message"/> because the two have
    /// different readers. The job panel shows the step beside the action
    /// it belongs to and the file it is writing, so it wants "Processing
    /// segment 1/4" and nothing more — the rest is already on screen
    /// around it. The console keeps the line forever with none of that
    /// context, so it wants the whole sentence.
    /// </remarks>
    public string? Detail { get; init; }

    /// <summary>
    /// Name of the file this step is working on, when the operation knows it.
    /// Optional — most callers already display a file name of their own.
    /// </summary>
    public string? File { get; init; }

    /// <summary>
    /// Which item of the caller's own list this step is working on, counted
    /// from zero, when the operation is walking one.
    /// </summary>
    /// <remarks>
    /// Its own field because <see cref="Current"/> is half of a fraction and
    /// cannot be both. A multi-step operation reports a percentage spanning
    /// steps of different sizes, so Current stopped being a count of items the
    /// moment the percentage stopped being items-done-over-items — and
    /// anything reading it as an index was then indexing with a percentage.
    /// </remarks>
    public int? ItemIndex { get; init; }

    public double Percent => Total > 0 ? (double)Current / Total * 100 : 0;
}

public class FFmpegService
{
    /// <summary>The progress message while a written file is checked.</summary>
    public const string CheckingOutput = "Checking the output…";

    private readonly string _ffmpegPath;
    private readonly string _ffprobePath;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    static FFmpegService()
    {
        // SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX. A child process that
        // fails to load — the broken ffprobe.exe described on Resolve — makes
        // Windows raise a modal hard-error dialog owned by no visible window.
        // It cannot be focused or closed, and it appears before any managed
        // exception we could catch. Child processes inherit this mode, so the
        // loader fails quietly and we handle the non-zero exit ourselves.
        SetErrorMode(0x0001 | 0x0002);
    }

    public event EventHandler<string>? LogReceived;

    /// <summary>
    /// x264 preset and CRF applied wherever this service re-encodes.
    /// </summary>
    /// <remarks>
    /// Settable rather than constructor-injected so a change in the Settings
    /// dialog takes effect on the next operation without rebuilding the
    /// service — and with it the ffmpeg path resolution, which shells out and
    /// is not worth repeating.
    ///
    /// Defaults to what the two re-encode paths used to hardcode, so a caller
    /// that never sets it behaves exactly as before.
    /// </remarks>
    public string QualityArgs { get; set; } = "-preset faster -crf 20";

    /// <summary>
    /// Which H.264 encoder the re-encode paths use.
    /// </summary>
    /// <remarks>
    /// Paired with <see cref="QualityArgs"/>, which must already match it — the
    /// two are set together from Settings, because a CRF handed to NVENC is not
    /// merely suboptimal, it is rejected.
    /// </remarks>
    public VideoEncoder Encoder { get; set; } = VideoEncoder.Software;

    /// <summary>The ffmpeg encoder name for <see cref="Encoder"/>.</summary>
    private string VideoCodec => VideoEncoders.CodecFor(Encoder);

    /// <summary>
    /// Cut exactly where asked, at the cost of re-encoding.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A stream-copied cut cannot start anywhere but a keyframe. ffmpeg is
    /// given the requested time, copies from the keyframe at or before it, and
    /// the clip therefore opens early — by a frame or two on a densely-keyed
    /// file, by several seconds on a sparsely-keyed one. Nothing about the
    /// output says this happened.
    /// </para>
    /// <para>
    /// Setting this decodes and re-encodes the segment so the first frame is
    /// the one asked for. It costs encode time and a generation of quality on
    /// every cut, including the ones that would otherwise have been a lossless
    /// copy — which is the trade a person turns off this setting to avoid, not
    /// one made for them by default.
    /// </para>
    /// <para>
    /// This only fixes where a segment starts. The audio drift that shows up
    /// across a merge of several segments is a separate rounding issue at the
    /// concat step, fixed there regardless of this setting — see the concat
    /// arguments in <see cref="MergeBookmarksAsync"/>.
    /// </para>
    /// </remarks>
    public bool PreciseCuts { get; set; } = true;

    /// <summary>
    /// Reach the exact frame by re-encoding only as far as the next keyframe,
    /// and copy everything from there on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read only alongside <see cref="PreciseCuts"/>: it is a cheaper way to
    /// the same exact start, not a third kind of accuracy. A precise cut
    /// re-encodes the whole segment to fix its first second; this re-encodes
    /// that second and copies the rest bit for bit.
    /// </para>
    /// <para>
    /// The two halves are joined through MPEG-TS, because that is where H.264
    /// carries its parameter sets in the stream rather than once in the file
    /// header. The re-encoded head and the copied tail were made by different
    /// encoders with different settings, and an MP4 holding both under one
    /// header would decode the tail with the head's settings. Carried in the
    /// stream, each part brings its own, and that survives the MP4 wrapping
    /// and the later join untouched.
    /// </para>
    /// <para>
    /// Every segment is then written on a 90 kHz clock, whether it went this
    /// way or was re-encoded in full. Segments on different clocks — a copied
    /// one on the source's, an encoded one on x264's — were measured joining
    /// into a file that claimed to be several times its real length.
    /// </para>
    /// </remarks>
    public bool SmartCuts { get; set; }

    /// <summary>
    /// How far past a smart cut's start to look for the keyframe the copy can
    /// begin from. A source keyed more sparsely than this is cut the precise
    /// way instead.
    /// </summary>
    private const double SmartCutSearchSeconds = 30;

    /// <summary>
    /// Even out loudness across the clips being written.
    /// </summary>
    /// <remarks>
    /// Forces a re-encode of anything it applies to, exactly as
    /// <see cref="PreciseCuts"/> does — audio cannot be normalized while being
    /// copied. Stated in the settings hint rather than left as a surprise.
    /// </remarks>
    public bool NormalizeAudio { get; set; }

    /// <summary>
    /// EBU R128 target. The broadcast-ish default: quiet enough to leave
    /// headroom, loud enough to match most streaming material.
    /// </summary>
    private const string LoudnormFilter = "loudnorm=I=-16:TP=-1.5:LRA=11";

    /// <summary>
    /// Set after an operation when the file produced does not match what was
    /// asked for, or null when it does.
    /// </summary>
    /// <remarks>
    /// Exists because a keyframe-aligned cut can run over a second long with
    /// nothing in the output saying so — the app knew what it asked for and
    /// never checked what it got. One ffprobe at the end of a job turns a
    /// silent discrepancy into a stated one.
    /// </remarks>
    public string? LastOutputWarning { get; private set; }

    /// <summary>
    /// How far the finished file's audio track runs from its video track, in
    /// seconds — positive when audio is longer, negative when shorter. Null
    /// when there is nothing to compare: no audio stream, or the file could
    /// not be probed.
    /// </summary>
    /// <remarks>
    /// Set after a merge by <see cref="VerifyAudioSyncAsync"/>. The join itself
    /// re-encodes audio across the whole output precisely to avoid the
    /// per-segment rounding that used to cause this (see the remarks in
    /// <see cref="MergeBookmarksAsync"/>) — this is the check that proves it
    /// actually worked on the file just written, rather than trusting the fix
    /// silently.
    /// </remarks>
    public double? LastAudioDriftSeconds { get; private set; }

    /// <summary>
    /// Below this, a drift between the audio and video track lengths is
    /// container/encoder rounding noise, not something a viewer would notice.
    /// Above it, the gap is worth a line in the finished-job toast.
    /// </summary>
    public const double AudioSyncToleranceSeconds = 0.08;

    /// <summary>
    /// Compares the finished file against the length that was asked for.
    /// </summary>
    /// <remarks>
    /// The tolerance is deliberately loose. Container overhead, audio frame
    /// alignment and rounding all move the duration slightly, and a warning
    /// that fires on every job is one nobody reads. Half a second, or 2% for
    /// longer edits, only trips on something a person would notice.
    /// </remarks>
    private async Task VerifyOutputAsync(string outputPath, double expectedSeconds, CancellationToken ct)
    {
        LastOutputWarning = null;
        if (expectedSeconds <= 0 || !File.Exists(outputPath)) return;

        var actual = await GetDurationAsync(outputPath);
        if (actual <= 0) return;

        var drift = actual - expectedSeconds;
        var tolerance = Math.Max(0.5, expectedSeconds * 0.02);
        if (Math.Abs(drift) <= tolerance) return;

        var longer = drift > 0;
        var amount = $"{Math.Abs(drift):0.0}s {(longer ? "longer" : "shorter")}";

        LastOutputWarning = PreciseCuts
            ? $"The finished file is {amount} than the marked range " +
              $"({Bookmark.FormatTime(actual)} against {Bookmark.FormatTime(expectedSeconds)}). " +
              "Precise cutting is on, so this is worth looking at — the source may have a broken timeline."
            : $"The finished file is {amount} than the marked range " +
              $"({Bookmark.FormatTime(actual)} against {Bookmark.FormatTime(expectedSeconds)}). " +
              "Copied cuts can only start at a keyframe, so a clip may begin before its mark. " +
              "Turn on Precise in Settings ▸ Encoding ▸ Cut accuracy to cut exactly.";
    }

    /// <summary>
    /// Measures how far the output file's audio and video streams actually
    /// land from each other and records it in <see cref="LastAudioDriftSeconds"/>.
    /// </summary>
    /// <remarks>
    /// A difference here is the one that matters for lip sync — the overall
    /// file duration checked by <see cref="VerifyOutputAsync"/> can match
    /// exactly while the two streams inside it are still offset, since a
    /// container's reported duration is whichever stream runs longest.
    /// </remarks>
    private async Task VerifyAudioSyncAsync(string outputPath)
    {
        LastAudioDriftSeconds = null;
        if (!File.Exists(outputPath)) return;

        var (video, audio) = await GetStreamDurationsAsync(outputPath);
        if (video <= 0 || audio <= 0) return;

        LastAudioDriftSeconds = audio - video;
    }

    /// <summary>
    /// The duration ffprobe reports for the first video and first audio
    /// stream individually — not the container's overall duration, which
    /// <see cref="GetDurationAsync"/> already covers and which hides a stream
    /// offset by reporting whichever stream is longer. Either value is 0 when
    /// that stream is missing or unreadable.
    /// </summary>
    /// <summary>
    /// Whether the file carries an audio stream at all.
    /// </summary>
    /// <remarks>
    /// Asked before extracting rather than inferred from the wreckage
    /// afterwards. ffmpeg's own answer to "extract the audio from a file that
    /// has none" is a muxer complaining that the output has no streams, an
    /// exit code of -22, and a page of input metadata — true, but it describes
    /// the output rather than the cause, and it reads like a bug in the
    /// program rather than a fact about the file.
    ///
    /// Returns true when the question cannot be answered — ffprobe missing,
    /// the file locked. Guessing "no audio" there would refuse a file that may
    /// be perfectly good, and the run itself is the better judge of a file
    /// this cannot read.
    /// </remarks>
    public async Task<bool> HasAudioAsync(string filePath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = "-v error -select_streams a -show_entries stream=index " +
                            $"-of csv=p=0 {Quoted(filePath)}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return true;

            var output = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();

            // One line per audio stream, and nothing at all when there are
            // none. Exit code is 0 either way — a file without audio is not an
            // error as far as ffprobe is concerned.
            return !string.IsNullOrWhiteSpace(output);
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Whether a turn can be written as metadata rather than encoded into the
    /// pixels, and by how much.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A quarter turn costs a full re-encode and a generation of quality when
    /// it is done with <c>transpose</c>, and costs nothing at all when it is
    /// done with the display matrix — four bytes in the container saying which
    /// way up the picture goes. Every player honours it. The catch is that it
    /// applies to a video stream, not to a moment in one, so it is only
    /// available when the whole output wants the same turn.
    /// </para>
    /// <para>
    /// Hence the conditions, each of which is a way the output could want
    /// something a single matrix cannot say. Cuts turned different ways need
    /// different pixels. Any other picture filter — flip, crop, speed, fade —
    /// re-encodes regardless, and once the encoder is running a transpose is
    /// free, so there is nothing to save. Precise cutting and loudness
    /// normalisation re-encode for their own reasons.
    /// </para>
    /// <para>
    /// A source that already carries a matrix is refused outright. Segments cut
    /// with <c>-c copy</c> inherit it, so writing a second one at the join
    /// compounds the two and turns the picture twice.
    /// </para>
    /// </remarks>
    /// <returns>Degrees for ffmpeg's <c>-display_rotation</c>, or null.</returns>
    private int? LosslessRotation(
        IList<Bookmark> bookmarks, VideoFormats.Format format, double? existingRotation)
    {
        // Smart cuts copy almost everything, so the matrix still saves the
        // re-encode it is there to save.
        if ((PreciseCuts && !SmartCuts) || NormalizeAudio) return null;

        // Written as a stream copy at the join, or the matrix is pointless —
        // the re-encode it would avoid is happening anyway.
        if (!format.CanCopyH264) return null;
        if (!SupportsDisplayMatrix(format.Extension)) return null;

        // The source is already turned, or could not be asked. Leave it alone.
        if (existingRotation is not { } already || Math.Abs(already) > 0.5) return null;

        var cuts = bookmarks.Where(b => b.IsValid).ToList();
        if (cuts.Count == 0) return null;

        var turn = cuts[0].Rotation;
        if (turn == Rotation.None) return null;

        foreach (var b in cuts)
        {
            if (b.Rotation != turn) return null;
            if (b.IsFlipped || b.HasCrop || b.HasFade || b.IsMuted) return null;
            if (Math.Abs(b.Speed - 1.0) > 0.01) return null;
        }

        // Signs verified against transpose by rendering both and comparing
        // pixels: transpose=1 is a clockwise quarter turn and matches -90.
        return turn switch
        {
            Rotation.Clockwise => -90,
            Rotation.Counterclockwise => 90,
            _ => 180
        };
    }

    /// <summary>
    /// Whether a file's existing streams are already legal in the target
    /// container, so the conversion is a rewrap rather than a re-encode.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately narrow. The question is not "could some muxer somewhere be
    /// persuaded to accept this" but "will it certainly work", because the
    /// cost of being wrong is a failed conversion and the prize for being
    /// right is only speed — a re-encode produces a correct file either way.
    /// Anything not listed re-encodes as before.
    /// </para>
    /// <para>
    /// AVI, WMV and MPEG are left out entirely. They are chosen when something
    /// old has to read the result, which is exactly when a surprising codec
    /// inside a familiar wrapper is least welcome.
    /// </para>
    /// </remarks>
    private static bool CanRemux(IReadOnlyList<MediaStream> streams, VideoFormats.Format format)
    {
        if (streams.Count == 0) return false;

        var video = streams.FirstOrDefault(s => s.Kind == "video" && !s.Disposition);
        var audio = streams.Where(s => s.Kind == "audio").ToList();
        if (video.Kind is null) return false;

        bool Video(params string[] ok) => ok.Contains(video.Codec, StringComparer.OrdinalIgnoreCase);
        bool Audio(params string[] ok) =>
            audio.Count == 0 || audio.All(a => ok.Contains(a.Codec, StringComparer.OrdinalIgnoreCase));

        return format.Extension.ToLowerInvariant() switch
        {
            ".mp4" or ".mov" or ".m4v" =>
                Video("h264", "hevc", "mpeg4", "av1") &&
                Audio("aac", "mp3", "ac3", "eac3", "alac"),

            // Matroska holds essentially anything, but the list stays explicit
            // so a stream nobody anticipated re-encodes rather than gambling.
            ".mkv" =>
                Video("h264", "hevc", "mpeg4", "av1", "vp8", "vp9", "mpeg2video") &&
                Audio("aac", "mp3", "ac3", "eac3", "flac", "opus", "vorbis", "dts", "truehd", "pcm_s16le"),

            ".webm" => Video("vp8", "vp9", "av1") && Audio("opus", "vorbis"),

            _ => false
        };
    }

    /// <summary>Containers that carry a display matrix.</summary>
    private static bool SupportsDisplayMatrix(string extension) =>
        extension.ToLowerInvariant() is ".mp4" or ".mov" or ".m4v" or ".mkv";

    /// <summary>
    /// The display rotation already on a file's first video stream, in degrees.
    /// Zero when there is none, null when the question cannot be answered.
    /// </summary>
    /// <remarks>
    /// Null rather than zero on failure, and the difference matters. Zero means
    /// "not turned", which is the answer that permits writing a matrix — so a
    /// probe that merely failed would hand out permission it never established,
    /// and a source that was already turned would come out turned twice.
    /// Declining instead costs a re-encode nobody will notice.
    /// </remarks>
    private async Task<double?> ExistingRotationAsync(string filePath, CancellationToken ct = default)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = "-v error -select_streams v:0 -show_entries stream_side_data=rotation " +
                            $"-of csv=p=0 {Quoted(filePath)}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return null;

            var output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);

            // Nothing printed means no side data, which is a real answer: the
            // stream carries no matrix.
            if (string.IsNullOrWhiteSpace(output)) return 0;

            return double.TryParse(output.Trim(), NumberStyles.Float,
                                   CultureInfo.InvariantCulture, out var degrees)
                ? degrees
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>What a file is carrying, one line per stream.</summary>
    /// <param name="Kind">ffprobe's codec_type: video, audio, subtitle, data…</param>
    /// <param name="Codec">codec_name, e.g. h264, aac, subrip, hdmv_pgs_subtitle.</param>
    /// <param name="Disposition">
    /// True when ffprobe marks the stream as attached cover art rather than
    /// moving pictures.
    /// </param>
    public readonly record struct MediaStream(int Index, string Kind, string Codec, bool Disposition);

    /// <summary>
    /// Every stream in a file.
    /// </summary>
    /// <remarks>
    /// Empty when the question cannot be answered, which callers read as "do
    /// not try to be clever about mapping" rather than as "the file is empty".
    /// </remarks>
    public async Task<List<MediaStream>> ListStreamsAsync(string filePath, CancellationToken ct = default)
    {
        var streams = new List<MediaStream>();

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = "-v error -show_entries " +
                            "stream=index,codec_type,codec_name:stream_disposition=attached_pic " +
                            $"-of csv=p=0 {Quoted(filePath)}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return streams;

            var output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);

            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split(',');
                if (parts.Length < 3) continue;
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                    continue;

                // index, codec_name, codec_type, attached_pic — ffprobe prints
                // the fields in the order the stream carries them, not the
                // order they were asked for, so codec_name arrives before
                // codec_type however the -show_entries list is written.
                var attached = parts.Length > 3 && parts[3].Trim() == "1";

                streams.Add(new MediaStream(index, parts[2].Trim(), parts[1].Trim(), attached));
            }
        }
        catch
        {
            streams.Clear();
        }

        return streams;
    }

    /// <summary>
    /// Subtitle codecs that are text, and so can be rewritten into whatever
    /// the target container wants.
    /// </summary>
    /// <remarks>
    /// The others — PGS off a Blu-ray, VobSub off a DVD — are pictures. They
    /// can ride along in Matroska untouched but there is no legal way to put
    /// them in MP4, and asking ffmpeg to try fails the whole mux. A cut that
    /// refuses to run is worse than a cut that leaves the subtitles behind, so
    /// those are dropped on purpose and reported.
    /// </remarks>
    private static readonly HashSet<string> TextSubtitleCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "subrip", "srt", "ass", "ssa", "mov_text", "text", "webvtt"
    };

    /// <summary>
    /// The <c>-map</c> and subtitle-codec flags that carry a file's extra
    /// tracks through an operation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not <c>-map 0</c>, which is the obvious answer and the wrong one. It
    /// takes the Matroska font attachments and the MP4 cover art along with
    /// everything else; the fonts fail the mux and the cover art arrives as a
    /// second video stream for the encoder to chew on.
    /// </para>
    /// <para>
    /// First video stream, every audio stream, every text subtitle stream. The
    /// <c>?</c> makes the last two optional so a file without them is not an
    /// error. Default selection — which is what this replaces — takes exactly
    /// one of each type, which is why a second language or a commentary track
    /// has always been dropped here without anything being said.
    /// </para>
    /// <para>
    /// The target container decides what the subtitles become, and whether
    /// they can come at all — see <see cref="SubtitleCodecFor"/>.
    /// </para>
    /// </remarks>
    private static string MappingFor(IReadOnlyList<MediaStream> streams, string extension,
        bool viaMp4Segments = true)
    {
        // Nothing probed, so nothing is known. Default selection is at least
        // the behaviour this has always had.
        if (streams.Count == 0) return string.Empty;

        var map = new StringBuilder("-map 0:v:0 -map 0:a? ");

        var codec = SubtitleCodecFor(extension, viaMp4Segments);
        if (codec is null) return map.ToString();

        var subs = streams.Where(s => s.Kind == "subtitle").ToList();

        // A container taking the subtitles untouched takes all of them,
        // pictures included. Anything being converted has to be text first.
        var carriable = codec == "copy"
            ? subs
            : subs.Where(s => TextSubtitleCodecs.Contains(s.Codec)).ToList();

        if (carriable.Count == 0) return map.ToString();

        // Every subtitle stream when they can all come, named individually when
        // only some can — a blanket -map 0:s? would pull the picture ones in
        // too and fail the mux.
        if (carriable.Count == subs.Count)
            map.Append("-map 0:s? ");
        else
            foreach (var s in carriable) map.Append($"-map 0:{s.Index} ");

        map.Append($"-c:s {codec} ");
        return map.ToString();
    }

    /// <summary>
    /// What subtitles have to become to enter a container, or null when that
    /// container will not take them at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every one of these converts, and none of them copies. Segments are
    /// written as MP4 whatever the final container is, so by the time anything
    /// reaches the join the subtitles are already mov_text — and Matroska
    /// refuses that outright: "Subtitle codec mov_text (94213) is not
    /// supported". It takes SubRip instead, which is what it gets.
    /// </para>
    /// <para>
    /// Conservative past that. AVI, MPEG program streams and ASF have no sane
    /// subtitle track between them, and an operation that fails the mux is a
    /// worse outcome than one that quietly writes no subtitles — the legacy
    /// formats are asked for precisely when something old has to read the
    /// result.
    /// </para>
    /// </remarks>
    private static string? SubtitleCodecFor(string extension, bool viaMp4Segments) =>
        extension.ToLowerInvariant() switch
        {
            ".mp4" or ".mov" or ".m4v" => "mov_text",

            // Matroska takes what it is given, but only when it is given the
            // original. Coming out of MP4 segments it is being handed mov_text,
            // which Matroska refuses, so that path converts to SubRip instead.
            ".mkv" => viaMp4Segments ? "srt" : "copy",

            ".webm" => "webvtt",
            _ => null
        };

    /// <summary>
    /// Subtitle streams that cannot travel into the chosen container, for
    /// saying so afterwards.
    /// </summary>
    private static int UncarriableSubtitles(IReadOnlyList<MediaStream> streams, string extension)
    {
        var subs = streams.Count(s => s.Kind == "subtitle");
        if (subs == 0) return 0;

        if (SubtitleCodecFor(extension, viaMp4Segments: true) is null) return subs;

        // Picture subtitles are left behind whatever the final container is:
        // the segments in between are MP4, and there is no legal way to put a
        // PGS or VobSub track in one.
        return streams.Count(s => s.Kind == "subtitle" && !TextSubtitleCodecs.Contains(s.Codec));
    }

    private async Task<(double Video, double Audio)> GetStreamDurationsAsync(string filePath)
    {
        try
        {
            var args = "-v error -show_entries stream=codec_type,duration -of csv=p=0 " +
                       $"{Quoted(filePath)}";
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return (0, 0);

            var outputTask = p.StandardOutput.ReadToEndAsync();
            var errorTask = p.StandardError.ReadToEndAsync();
            await Task.WhenAll(outputTask, errorTask);
            await p.WaitForExitAsync();

            if (p.ExitCode != 0) return (0, 0);

            double video = 0, audio = 0;
            foreach (var line in outputTask.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split(',');
                if (parts.Length < 2) continue;
                if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    continue;

                if (parts[0].Trim() == "video") video = d;
                else if (parts[0].Trim() == "audio") audio = d;
            }

            return (video, audio);
        }
        catch
        {
            return (0, 0);
        }
    }

    /// <summary>
    /// Every ffmpeg this service has started and not yet seen exit.
    /// </summary>
    /// <remarks>
    /// Exists so <see cref="KillAll"/> can clean up on shutdown. An encode
    /// outlives the window that started it otherwise: nothing cancels the
    /// operation when the app closes, so ffmpeg carries on writing to a file
    /// nobody is waiting for, holding a handle on it.
    /// </remarks>
    private readonly List<Process> _running = new();

    private bool _suspended;

    /// <summary>
    /// Holds every ffmpeg this service is running where it is, and any it
    /// starts meanwhile, until set back to false.
    /// </summary>
    public bool Suspended
    {
        set
        {
            lock (_running)
            {
                if (_suspended == value) return;
                _suspended = value;
                foreach (var p in _running) Hold(p, value);
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(IntPtr process);

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    private static extern int NtResumeProcess(IntPtr process);

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int kind, ref ProcessBasics basics,
                                                        int size, out int used);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct ProcessBasics
    {
        public IntPtr ExitStatus, Peb, Affinity, Priority, Id, ParentId;
    }

    // The children too: an ffmpeg on the PATH is often a small launcher, and
    // the one doing the work is the process it starts.
    private static void Hold(Process process, bool hold)
    {
        try
        {
            if (process.HasExited) return;
            _ = hold ? NtSuspendProcess(process.Handle) : NtResumeProcess(process.Handle);

            foreach (var other in Process.GetProcessesByName("ffmpeg"))
                using (other)
                    if (IsChildOf(other, process)) Hold(other, hold);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Gone between the check and the call.
        }
    }

    private static bool IsChildOf(Process child, Process parent)
    {
        try
        {
            var basics = new ProcessBasics();
            return NtQueryInformationProcess(child.Handle, 0, ref basics,
                       System.Runtime.InteropServices.Marshal.SizeOf<ProcessBasics>(), out _) == 0
                   && basics.ParentId == parent.Id
                   && child.StartTime >= parent.StartTime;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Kills any ffmpeg still running. Called when the app is shutting down.
    /// </summary>
    /// <remarks>
    /// <c>entireProcessTree</c> because ffmpeg can spawn helpers of its own.
    /// Every failure is swallowed: this runs during teardown, where the
    /// process is about to disappear and there is nobody left to tell.
    /// </remarks>
    public void KillAll()
    {
        List<Process> snapshot;
        lock (_running) snapshot = _running.ToList();

        foreach (var p in snapshot)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
            catch { /* already gone, or never ours to kill */ }
        }

        // The app is closing, so nothing else will tidy up the half-written
        // files these were producing. Given a moment to let go of them first.
        foreach (var p in snapshot)
        {
            try { p.WaitForExit(2000); } catch { /* disposed already */ }
        }

        List<string> partials;
        lock (_partials) partials = _partials.ToList();
        foreach (var partial in partials) DeleteQuietly(partial);
    }

    /// <summary>
    /// Ends one process if it is still running. Safe to call on a process that
    /// has already exited, which is the normal case.
    /// </summary>
    /// <remarks>
    /// For the short-lived helpers — thumbnails, encoder probes —
    /// that are not registered in <see cref="_running"/>. Disposing a
    /// <see cref="Process"/> only releases the handle, so a run abandoned by a
    /// cancellation or a timeout would otherwise stay alive, blocked on a pipe
    /// with nothing left to drain it and holding its input file open.
    ///
    /// <c>entireProcessTree</c> for the same reason as <see cref="KillAll"/>,
    /// and one more: ffmpeg on PATH is often a shim that runs the real binary
    /// as a child, so killing what we started is not enough on its own.
    /// </remarks>
    private static void EndProcess(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { /* exited between the check and the kill, or already gone */ }
    }

    public FFmpegService(string? ffmpegDir = null)
    {
        // Search order:
        // 1. Explicit directory if provided
        // 2. Beside the executable — where a portable install keeps them
        // 3. A "ffmpeg" subfolder of the install
        // 4. PATH (where.exe)
        var searchDirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(ffmpegDir))
            searchDirs.Add(ffmpegDir);

        searchDirs.Add(PortablePaths.AppFolder);
        searchDirs.Add(Path.Combine(PortablePaths.AppFolder, "ffmpeg"));
        searchDirs.Add(AppDomain.CurrentDomain.BaseDirectory);

        _ffmpegPath = Resolve("ffmpeg.exe", searchDirs) ?? "ffmpeg";
        _ffprobePath = Resolve("ffprobe.exe", searchDirs) ?? "ffprobe";
    }

    /// <summary>
    /// Picks the first candidate that actually runs, rather than the first one
    /// that merely exists.
    /// </summary>
    /// <remarks>
    /// Existence is not enough: a copy of ffprobe.exe that fails to load with
    /// STATUS_ENTRYPOINT_NOT_FOUND sits on this machine, and because
    /// <see cref="Which"/> shells out to <c>where</c> — which searches the
    /// <em>current directory</em> before PATH — it got picked up whenever the
    /// app happened to start in that folder. Every duration then silently read
    /// as zero, and Windows raised a hard-error dialog behind the app that
    /// could not be focused or dismissed.
    /// </remarks>
    private static string? Resolve(string name, List<string> searchDirs)
    {
        // Ordered by preference; nulls and duplicates are skipped below.
        // A bundled copy beside the executable wins, so a portable install is
        // self-sufficient and does not depend on what is on the machine's PATH.
        var candidates = new List<string?>
        {
            FindBinary(name, searchDirs),
            Which(name)
        };

        // Then every PATH entry explicitly, so a bad match earlier does not
        // shadow a working install further down.
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            if (!string.IsNullOrWhiteSpace(dir))
                candidates.Add(Path.Combine(dir.Trim(), name));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (!seen.Add(candidate)) continue;
            if (!File.Exists(candidate)) continue;
            if (CanRun(candidate)) return candidate;
        }

        return null;
    }

    /// <summary>True if the binary launches and reports its version.</summary>
    private static bool CanRun(string exePath)
    {
        try
        {
            var psi = new ProcessStartInfo(exePath, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return false;

            // Drain stdout so a full pipe buffer cannot deadlock the wait.
            p.StandardOutput.ReadToEnd();

            if (!p.WaitForExit(5000))
            {
                try { p.Kill(entireProcessTree: true); } catch { /* best effort */ }
                return false;
            }

            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    private static string? FindBinary(string name, IEnumerable<string> dirs)
    {
        foreach (var dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public bool IsAvailable => File.Exists(_ffmpegPath) || !string.IsNullOrEmpty(Which("ffmpeg"));

    /// <summary>Results of <see cref="CanEncodeAsync"/>, which never change within a run.</summary>
    private readonly Dictionary<VideoEncoder, bool> _encoderProbes = new();

    /// <summary>
    /// Whether this machine can actually encode with the given encoder.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asking ffmpeg for its encoder list proves nothing: the GPU encoders are
    /// compiled in unconditionally, so <c>h264_nvenc</c> is listed on a machine
    /// with no NVIDIA card in it at all. The failure only appears when one is
    /// opened, and by then it is in the middle of a job the user asked for.
    /// </para>
    /// <para>
    /// So this encodes a fraction of a second of generated video to the null
    /// muxer and reports whether ffmpeg got through it. That costs a second or
    /// so the first time and is cached thereafter — hardware does not appear
    /// or vanish mid-session.
    /// </para>
    /// </remarks>
    public async Task<bool> CanEncodeAsync(VideoEncoder encoder, CancellationToken ct = default)
    {
        // x264 ships inside the binary; if ffmpeg runs at all, it works.
        if (encoder == VideoEncoder.Software) return true;

        lock (_encoderProbes)
            if (_encoderProbes.TryGetValue(encoder, out var cached)) return cached;

        var codec = VideoEncoders.CodecFor(encoder);
        var args = "-hide_banner -loglevel error -f lavfi " +
                   "-i testsrc=size=320x240:rate=25:duration=0.2 " +
                   $"-c:v {codec} {VideoEncoders.QualityArgsFor(encoder, EncodingQuality.Fast)} -f null -";

        bool ok;
        try
        {
            var psi = new ProcessStartInfo(_ffmpegPath, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return false;

            try
            {
                // Drain both pipes so a full buffer cannot deadlock the wait.
                var outTask = p.StandardOutput.ReadToEndAsync(ct);
                var errTask = p.StandardError.ReadToEndAsync(ct);
                await Task.WhenAll(outTask, errTask);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                await p.WaitForExitAsync(timeout.Token);

                ok = p.ExitCode == 0;
            }
            finally
            {
                EndProcess(p);
            }
        }
        catch
        {
            // A probe that cannot even be run is a "no", not a crash.
            ok = false;
        }

        lock (_encoderProbes) _encoderProbes[encoder] = ok;
        return ok;
    }

    private static string? Which(string cmd)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "where",
                Arguments = cmd,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            var output = p?.StandardOutput.ReadToEnd().Trim();
            p?.WaitForExit();
            return string.IsNullOrWhiteSpace(output) ? null : output.Split('\n')[0].Trim();
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------
    // Convert single file → the configured container
    // ------------------------------------------------------------------

    /// <summary>
    /// Re-encodes <paramref name="inputPath"/> into <paramref name="format"/>.
    /// </summary>
    /// <param name="format">
    /// Target container. Null means MP4, which is what this method did
    /// unconditionally before the output format became configurable.
    /// </param>
    public async Task ConvertVideoAsync(string inputPath, string? outputPath = null,
        VideoFormats.Format? format = null,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        format ??= VideoFormats.Default;
        outputPath ??= Path.ChangeExtension(inputPath, format.Extension);

        // Convert is a re-encode whatever happens, so normalizing costs nothing
        // extra here — unlike a cut, where it is the thing that rules out the
        // stream copy. A folder of files gathered from different sources is
        // exactly the problem the setting exists for, and this operation was
        // not applying it: the same checkbox evened out a merge and did nothing
        // at all to a batch convert.
        //
        // Safe for every format offered, because all of them re-encode the
        // audio — there is no "-c:a copy" here for a filter to conflict with.
        var normalize = NormalizeAudio ? $"-af \"{LoudnormFilter}\" " : string.Empty;

        // A container change where the codecs are already legal in the target
        // is a remux: the same bitstream rewritten into a different wrapper, in
        // seconds, bit for bit. Converting an MKV of H.264 and AAC to MP4 is
        // the common case, and re-encoding it threw away a generation of
        // quality and several minutes to produce the file it started with.
        var streams = await ListStreamsAsync(inputPath, ct);
        var canRemux = !NormalizeAudio && CanRemux(streams, format);

        var codecs = canRemux
            ? MappingFor(streams, format.Extension, viaMp4Segments: false) + "-c:v copy -c:a copy"
            : VideoFormats.ApplyEncoder(format, VideoCodec, QualityArgs);

        var args = $"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} {normalize}" +
                   $"{codecs} {Quoted(outputPath)}";

        // Probe first so the progress bar has something to divide by.
        await RunAsync(args, progress, ct, await GetDurationAsync(inputPath));
    }

    /// <summary>Converts to MP4. Retained for callers that want MP4 regardless of settings.</summary>
    public Task ConvertToMp4Async(string inputPath, string? outputPath = null,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default) =>
        ConvertVideoAsync(inputPath, outputPath, VideoFormats.Default, progress, ct);

    /// <summary>
    /// Writes a whole video with the picture cropped to the given fractions of
    /// the frame.
    /// </summary>
    /// <remarks>
    /// The whole-file counterpart to the crop a cut carries. Same rectangle,
    /// same even-pixel rule — see <see cref="PictureFilters"/> — but written
    /// here and now rather than recorded against a cut for a later merge.
    ///
    /// The sound is copied rather than re-encoded. Nothing asked for it to
    /// change, and a copy is both quicker and lossless; the picture has to be
    /// re-encoded because a crop is a change to every frame.
    /// </remarks>
    public async Task CropVideoAsync(string inputPath, string outputPath,
        double x, double y, double width, double height,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        var crop = $"crop=trunc(in_w*{Frac(width)}/2)*2:trunc(in_h*{Frac(height)}/2)*2:" +
                   $"trunc(in_w*{Frac(x)}/2)*2:trunc(in_h*{Frac(y)}/2)*2";

        var args = $"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} " +
                   $"-vf \"{crop}\" -c:v {VideoCodec} {QualityArgs} -pix_fmt yuv420p " +
                   $"-c:a copy {Quoted(outputPath)}";

        await RunAsync(args, progress, ct, await GetDurationAsync(inputPath));
    }

    // ------------------------------------------------------------------
    // Export a cut as an animation
    // ------------------------------------------------------------------

    /// <summary>
    /// Writes one cut as an animated GIF or WebP, with no sound.
    /// </summary>
    /// <param name="webp">
    /// WebP rather than GIF. Both are offered because they are not
    /// interchangeable: GIF goes anywhere at all, WebP is a fraction of the size
    /// and has real alpha and more than 256 colors.
    /// </param>
    /// <param name="fps">
    /// Frames a second. The single biggest lever on the size of the result,
    /// which is why it is asked rather than assumed.
    /// </param>
    /// <param name="width">
    /// Pixels wide; the height follows the aspect ratio. Zero leaves the frame
    /// at its own width.
    /// </param>
    /// <remarks>
    /// The cut's own flip, rotation, speed and fades are applied, so an
    /// animation of a cut matches the clip of it.
    ///
    /// GIF gets a palette generated from the clip itself in the same pass, via
    /// <c>split</c> — one stream feeds <c>palettegen</c> and the other waits for
    /// the result. GIF has 256 colors to spend and the default web palette
    /// spends them badly on real footage; <c>stats_mode=diff</c> weights them
    /// towards what actually moves, which is what the eye is on.
    ///
    /// The two passes this normally takes would mean a palette file beside the
    /// executable, which a portable app should not scatter — and one pass cannot
    /// be cancelled halfway leaving the other behind.
    /// </remarks>
    public async Task ExportAnimationAsync(string inputPath, string outputPath, Bookmark b,
        bool webp, int fps, int width,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        var start = TimeSpan.FromSeconds(b.StartSeconds).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
        var end = TimeSpan.FromSeconds(b.EndSeconds).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);

        // The cut's own filters first, then the ones this format needs.
        var vf = PictureFilters(b);
        vf.Add($"fps={fps}");
        if (width > 0) vf.Add($"scale={width}:-1:flags=lanczos");

        string args;
        if (webp)
        {
            args = $"-hide_banner -y -ss {start} -to {end} {OpenVideo(inputPath)}-i {Quoted(inputPath)} " +
                   $"-an -vf \"{string.Join(",", vf)}\" " +
                   $"-c:v libwebp_anim -lossless 0 -q:v 75 -compression_level 5 -loop 0 " +
                   $"{Quoted(outputPath)}";
        }
        else
        {
            // Appended to the filter chain rather than given as a separate
            // filter_complex, so the cut's own filters run before the palette is
            // measured — a palette taken before a fade would be built from
            // colors the output never shows.
            var chain = string.Join(",", vf) +
                        ",split[s0][s1];[s0]palettegen=stats_mode=diff[p];" +
                        "[s1][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle";

            args = $"-hide_banner -y -ss {start} -to {end} {OpenVideo(inputPath)}-i {Quoted(inputPath)} " +
                   $"-an -vf \"{chain}\" -loop 0 {Quoted(outputPath)}";
        }

        await RunAsync(args, progress, ct, b.DurationSeconds / b.Speed);
    }

    // ------------------------------------------------------------------
    // Strip audio → MP3
    // ------------------------------------------------------------------
public async Task StripAudioAsync(string inputPath, string? outputPath = null,
    IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
{
    if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
        throw new FileNotFoundException("Input file not found.", inputPath);

    outputPath ??= Path.ChangeExtension(inputPath, ".mp3");

    // Avoid overwriting source if it was already .mp3
    if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
        outputPath = Path.Combine(
            Path.GetDirectoryName(outputPath) ?? ".",
            Path.GetFileNameWithoutExtension(outputPath) + "_audio.mp3");

    // Asked outright, because the alternative is reading it off a failure.
    // The optional map below means a file with no audio does not fail on the
    // map — it goes on to write an output with no streams in it, which the
    // muxer rejects with "Output file does not contain any stream" and an exit
    // code of -22. Nothing in that names the actual problem, and matching the
    // text of it is a promise about wording that ffmpeg never made.
    if (!await HasAudioAsync(inputPath))
        throw new InvalidOperationException(
            $"{Path.GetFileName(inputPath)} has no audio track, so there is nothing to extract.");

    // Optional map so files with no audio don't hard-fail on the map itself
    var args = $"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} " +
               $"-vn -map 0:a:0? " +
               $"-c:a libmp3lame -q:a 0 " +
               $"{Quoted(outputPath)}";

    try
    {
        await RunAsync(args, progress, ct, await GetDurationAsync(inputPath));
    }
    catch (Exception ex) when (ex.Message.Contains("matches no streams") || 
                               ex.Message.Contains("does not contain any stream") ||
                               ex.Message.Contains("Invalid argument"))
    {
        // Clean up empty/partial output if it was created
        if (File.Exists(outputPath))
            File.Delete(outputPath);

        throw new InvalidOperationException(
            "Input file contains no audio stream. Cannot extract audio to MP3.", ex);
    }
}

    /// <summary>
    /// Writes a copy of the video with its audio removed. Keeps the container
    /// and every other stream as they are.
    /// </summary>
    /// <remarks>
    /// <c>-c copy</c>, so nothing is re-encoded: the picture is the same
    /// bitstream it was, and the operation runs at disk speed rather than
    /// encoder speed. Dropping a stream needs no decoding, which is the whole
    /// reason this is not a Convert with the audio turned off.
    ///
    /// <c>-map 0 -map -0:a</c> rather than a bare <c>-an</c>: the default
    /// mapping takes one stream per type and would quietly drop subtitles and
    /// any second video track. This takes everything and then removes the audio
    /// from what it took.
    /// </remarks>
    public async Task RemoveAudioAsync(string inputPath, string? outputPath = null,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        outputPath ??= Path.Combine(
            Path.GetDirectoryName(inputPath) ?? "",
            Path.GetFileNameWithoutExtension(inputPath) + "-silent" + Path.GetExtension(inputPath));

        var args = $"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} " +
                   $"-map 0 -map -0:a -c copy {Quoted(outputPath)}";

        await RunAsync(args, progress, ct, await GetDurationAsync(inputPath));
    }

    // ------------------------------------------------------------------
    // Merge selected bookmarks (with optional flip + speed)
    // ------------------------------------------------------------------
    /// <param name="format">
    /// Container to write. Segments are always cut as H.264/AAC MP4 — that is
    /// what the cutter produces and what copies fastest — so a format whose
    /// mux accepts H.264 concatenates by stream copy, and one that does not
    /// re-encodes once at the concat step. Null means MP4.
    /// </param>
    public Task MergeBookmarksAsync(
        string inputVideo,
        string outputPath,
        IList<Bookmark> bookmarks,
        IProgress<FFmpegProgressEventArgs>? progress = null,
        CancellationToken ct = default,
        VideoFormats.Format? format = null,
        string verb = "Processing")
        => WriteViaPartialAsync(outputPath, new[] { inputVideo },
               partial => MergeBookmarksIntoAsync(inputVideo, partial, Path.GetFileName(outputPath),
                                                  bookmarks, progress, ct, format, verb));

    /// <summary>
    /// Has <paramref name="write"/> produce a temporary file beside the
    /// output, and gives it the real name only once it is complete. A run
    /// that fails or is canceled leaves whatever was already under that name
    /// as it was.
    /// </summary>
    internal async Task WriteViaPartialAsync(string outputPath, IEnumerable<string> inputs,
                                            Func<string, Task> write)
    {
        var target = Path.GetFullPath(outputPath);

        // ffmpeg refuses to write over its own input. Writing elsewhere and
        // renaming afterwards would get around that and replace the source.
        if (inputs.Any(i => string.Equals(Path.GetFullPath(i), target, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(
                $"The output cannot be one of the files being read: {Path.GetFileName(target)}");

        // Short and unrelated to the real name, so a long name cannot push it
        // past what the file system allows. The extension stays: ffmpeg picks
        // the container from it.
        var partial = Path.Combine(Path.GetDirectoryName(target) ?? "",
            ".mve-partial-" + Guid.NewGuid().ToString("N")[..8] + Path.GetExtension(target));

        lock (_partials) _partials.Add(partial);

        var finished = false;
        try
        {
            await write(partial);
            finished = true;

            try { File.Move(partial, target, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The work is done and only the rename failed, so it is kept.
                throw new IOException(
                    $"Could not replace {Path.GetFileName(target)}, which may be open in another program. " +
                    $"The new file was kept as {Path.GetFileName(partial)}.", ex);
            }
        }
        finally
        {
            lock (_partials) _partials.Remove(partial);
            if (!finished) DeleteQuietly(partial);
        }
    }

    /// <summary>Temporary outputs still being written; see <see cref="KillAll"/>.</summary>
    private readonly List<string> _partials = new();

    private static void DeleteQuietly(string path)
    {
        try { File.Delete(path); } catch { /* still held; the name says what it is */ }
    }

    private async Task MergeBookmarksIntoAsync(
        string inputVideo,
        string outputPath,
        string outputName,
        IList<Bookmark> bookmarks,
        IProgress<FFmpegProgressEventArgs>? progress,
        CancellationToken ct,
        VideoFormats.Format? format,
        string verb)
    {        if (bookmarks.Count == 0)
            throw new ArgumentException("No bookmarks provided");

        format ??= VideoFormats.Default;

        var tempDir = Path.Combine(Path.GetTempPath(), "mpc-editor-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);

        try
        {
            var segmentFiles = new List<string>();
            var total = bookmarks.Count;

            // The segments are temporary files, so each step names the file
            // they are all going into.
            // A merge leaves it off its steps: the opening and closing lines
            // are enough there.
            var merging = verb == "Merging";
            var writing = merging ? string.Empty : $"as {outputName}";

            // How much of the bar the cutting gets, leaving the rest for the
            // join. The split is not even, because the two steps are not: a
            // container that takes H.264 as it stands joins by copying the
            // video and re-encoding only the audio, which is quick beside the
            // cutting — while one that cannot encodes the whole output again,
            // and that is the larger half of the work by far.
            var segmentShare = format.CanCopyH264 ? 80.0 : 45.0;

            // Asked once, for the whole run: every segment comes from the same
            // file, so the answer cannot differ between them.
            var streams = await ListStreamsAsync(inputVideo, ct);
            var droppedSubs = UncarriableSubtitles(streams, format.Extension);

            // A turn every cut agrees on, with nothing else asking for the
            // encoder, is four bytes of metadata rather than a re-encode.
            var spin = LosslessRotation(bookmarks, format,
                                        await ExistingRotationAsync(inputVideo, ct));

            for (int i = 0; i < bookmarks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var b = bookmarks[i];
                if (!b.IsValid) continue;

                progress?.Report(new FFmpegProgressEventArgs
                {
                    // What the segment is, not only which number it is. The
                    // log keeps every line, and "2/5" on its own says
                    // nothing once anything else has scrolled past it.
                    Message = $"{verb} segment {i + 1}/{total}",
                    Detail = $"{(merging ? "" : $"as {outputName} ")}from {b.StartDisplay} - {b.EndDisplay} " +
                             $"at {b.EffectiveDurationDisplay}",
                    Current = (int)(i / (double)total * segmentShare),
                    Total = 100,
                    ItemIndex = i
                });

                var segmentPath = Path.Combine(tempDir, $"segment{i + 1:D3}.mp4");
                await CreateSegmentAsync(inputVideo, segmentPath, b, ct, streams,
                                         rotationIsMetadata: spin is not null);
                segmentFiles.Add(segmentPath);
            }

            // Nothing readable to join is a failure worth naming here. The
            // concat demuxer given an empty list, or one pointing at segments
            // that came out zero-length, reports "Output file does not contain
            // any stream" and exits -22 — true, unhelpful, and about the output
            // rather than about the cut that actually produced nothing.
            var empty = segmentFiles
                .Where(f => !File.Exists(f) || new FileInfo(f).Length < 1024)
                .ToList();

            if (segmentFiles.Count == 0)
                throw new InvalidOperationException(
                    "None of the cuts produced anything to merge. Check that each one has " +
                    "both a start and an end, and that neither sits past the end of the video.");

            if (empty.Count > 0)
                throw new InvalidOperationException(
                    $"{empty.Count} of {segmentFiles.Count} cuts came out empty, so there is " +
                    "nothing to join. The usual cause is a cut whose start is at or past the " +
                    "end of the video, or one too short to contain a frame.");

            // Write concat list
            var concatList = Path.Combine(tempDir, "concat.txt");
            await File.WriteAllLinesAsync(concatList,
                segmentFiles.Select(f => $"file '{f.Replace("'", "'\\''")}'"), ct);

            var joining = format.CanCopyH264
                ? "Concatenating segments"
                : $"Encoding to {format.Key.ToUpperInvariant()}";

            progress?.Report(new FFmpegProgressEventArgs
            {
                Message = joining,
                Detail = writing,
                Current = (int)segmentShare,
                Total = 100
            });

            // Segments are already H.264/AAC, whether they were copied or
            // re-encoded for a flip or speed change. A container that accepts
            // those streams therefore needs no second encode; one that does
            // not — WebM, MPEG-2, ASF, AVI — pays for it here, once, rather
            // than per segment.
            //
            // Video is copied either way; audio is re-encoded across the
            // joined timeline even when the container could copy it too, for
            // the same reason ConcatFilesAsync re-encodes audio: AAC codes
            // 1024 samples per frame, so a segment's audio track almost never
            // lands on exactly its video track's duration, and copying both
            // carries that rounding error into the next segment's start. One
            // join barely shows it; a dozen joins compound it into audible
            // drift. Re-encoding the audio once, over the whole file, removes
            // the per-segment rounding instead of stacking it — and does so
            // whether or not Precise cutting is on, since precise cutting only
            // fixes where a segment starts, not this.
            var outputArgs = format.CanCopyH264
                ? "-c:v copy -c:a aac -ar 48000 -ac 2"
                : VideoFormats.ApplyEncoder(format, VideoCodec, QualityArgs);

            // The join needs the mapping as much as the cutting did. Default
            // selection applies here too, so segments carrying three audio
            // tracks were joined into an output carrying one — the extra work
            // upstream thrown away at the last step.
            //
            // Read off a segment rather than the source: the segments are what
            // this is reading, and their subtitles are already mov_text.
            var joinMapping = segmentFiles.Count > 0
                ? MappingFor(await ListStreamsAsync(segmentFiles[0], ct), format.Extension)
                : string.Empty;

            // Before -i, because it says how to read the input rather than
            // what to do with it. With -c:v copy that reading is what gets
            // written back out, which is the whole trick.
            var spinArg = spin is { } degrees ? $"-display_rotation:v:0 {degrees} " : string.Empty;

            var concatArgs = $"-hide_banner -y {spinArg}-f concat -safe 0 -i {Quoted(concatList)} " +
                             $"{joinMapping}{outputArgs} {Quoted(outputPath)}";

            // What was asked for, at the speed each clip will actually play.
            // Computed before the join rather than after it, because it is
            // also how long the join has to work through — which is what
            // turns ffmpeg's running time into a percentage.
            var expected = bookmarks
                .Where(b => b.IsValid)
                .Sum(b => (b.EndSeconds - b.StartSeconds) / (Math.Abs(b.Speed) < 0.01 ? 1.0 : b.Speed));

            // The join reports into the share of the bar the segments left
            // for it. Run blind, it sat at 100% saying "Concatenating" for
            // however long the join took — which on a re-encoding container
            // is most of the operation, and which reads as a hang.
            //
            // RunAsync measures the join against the output's own length and
            // reports 0–100 of itself; this maps that onto what is left.
            var joinProgress = progress is null ? null : new Progress<FFmpegProgressEventArgs>(e =>
            {
                var withinJoin = e.Total > 0 ? e.Current / (double)e.Total : 0;

                progress.Report(new FFmpegProgressEventArgs
                {
                    // ffmpeg's own wording is about encoding a timeline, which
                    // says nothing here: the segments are already cut and this
                    // is the step that joins them.
                    Message = joining,
                    Detail = writing,
                    Current = (int)(segmentShare + withinJoin * (100 - segmentShare)),
                    Total = 100
                });
            });

            await RunAsync(concatArgs, joinProgress, ct, expected);

            progress?.Report(new FFmpegProgressEventArgs
            {
                Message = CheckingOutput,
                Current = 100,
                Total = 100
            });

            await VerifyOutputAsync(outputPath, expected, ct);
            await VerifyAudioSyncAsync(outputPath);

            // Said rather than silently done. Subtitles that are pictures have
            // no legal home in MP4, so they are left behind on purpose — but
            // leaving them behind without a word is how this lost whole tracks
            // for years. Appended, because the length check above may already
            // have something to say.
            if (droppedSubs > 0)
            {
                var what = droppedSubs == 1 ? "subtitle track" : "subtitle tracks";
                var note = $"{droppedSubs} picture-based {what} could not be carried into " +
                           $"{format.Extension.TrimStart('.').ToUpperInvariant()} and " +
                           $"{(droppedSubs == 1 ? "was" : "were")} left out. " +
                           "Matroska keeps them as they are.";

                LastOutputWarning = LastOutputWarning is null ? note : LastOutputWarning + " " + note;
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>
    /// The picture filters a cut asks for, in the order they have to run.
    /// </summary>
    /// <remarks>
    /// Shared by the cut path and the animated-export path so the two cannot
    /// drift: a GIF of a cut that is flipped, turned, sped up and faded looks
    /// like the clip of it.
    ///
    /// Order is load-bearing. Transpose swaps width and height, so it goes
    /// before anything that cares about the frame's shape. The fades go last
    /// because <c>fade</c> takes timestamps and <c>setpts</c> has already
    /// rewritten them — a one-second fade on a half-speed cut then means one
    /// second of the clip as written, which is what the row says.
    /// </remarks>
    /// <param name="rotationIsMetadata">
    /// True when the turn is being written as a display matrix instead, so the
    /// filter must not also apply it — see <see cref="LosslessRotation"/>.
    /// </param>
    private static List<string> PictureFilters(Bookmark b, bool rotationIsMetadata = false)
    {
        var vf = new List<string>();

        if (b.IsFlipped) vf.Add("vflip");

        if (b.Rotation != Rotation.None && !rotationIsMetadata)
            vf.Add(b.Rotation switch
            {
                Rotation.Clockwise => "transpose=1",
                Rotation.Counterclockwise => "transpose=2",
                // No single transpose for a half turn; two quarter turns the
                // same way is the standard spelling of it.
                _ => "transpose=1,transpose=1"
            });

        // After the turn, because the rectangle was drawn on a preview that had
        // already been turned — the fractions mean what they meant on screen.
        //
        // Expressed against in_w / in_h rather than in pixels: crop's input is
        // whatever the filter before it produced, so the fractions survive a
        // transpose swapping the frame's sides, and the same cut list works on
        // a re-encode at another size.
        //
        // Every number is forced even. H.264 in 4:2:0 cannot encode an odd
        // width or height — chroma is sampled in 2×2 blocks — and a crop an odd
        // number of pixels wide fails the whole segment.
        if (b.HasCrop)
            vf.Add($"crop=trunc(in_w*{Frac(b.CropWidth)}/2)*2:trunc(in_h*{Frac(b.CropHeight)}/2)*2:" +
                   $"trunc(in_w*{Frac(b.CropX)}/2)*2:trunc(in_h*{Frac(b.CropY)}/2)*2");

        if (Math.Abs(b.Speed - 1.0) > 0.01)
            vf.Add($"setpts=PTS/{b.Speed.ToString(CultureInfo.InvariantCulture)}");

        foreach (var fade in FadeFilters(b, video: true)) vf.Add(fade);

        return vf;
    }

    /// <summary>
    /// The audio filters a cut asks for, in order. Mute, then tempo, then
    /// loudness, then the fades.
    /// </summary>
    /// <remarks>
    /// Loudness after the tempo change, so it measures what will actually be
    /// heard rather than what was there before. The fades after loudness,
    /// because a fade is the shape of the ending rather than part of the
    /// material being levelled — normalizing afterwards would read the silent
    /// tail as programme and lift the whole clip to compensate.
    /// </remarks>
    private List<string> SoundFilters(Bookmark b)
    {
        var af = new List<string>();

        // Silenced rather than dropped. "-an" would leave this segment with no
        // audio stream while its neighbours kept theirs, and the concat demuxer
        // requires every segment to have the same streams in the same order —
        // a merge of a muted clip and an unmuted one would fail outright, or
        // produce a file that loses audio from the first mute onward.
        if (b.IsMuted) af.Add("volume=0");

        if (Math.Abs(b.Speed - 1.0) > 0.01)
        {
            // atempo only accepts 0.5–2.0, so anything outside that is reached
            // by chaining it.
            var speed = b.Speed;
            while (speed > 2.0) { af.Add("atempo=2.0"); speed /= 2.0; }
            while (speed < 0.5) { af.Add("atempo=0.5"); speed /= 0.5; }
            af.Add($"atempo={speed.ToString(CultureInfo.InvariantCulture)}");
        }

        if (NormalizeAudio) af.Add(LoudnormFilter);

        foreach (var fade in FadeFilters(b, video: false)) af.Add(fade);

        return af;
    }

    /// <summary>
    /// The fade filters for one chain, or nothing when the cut does not fade.
    /// </summary>
    /// <remarks>
    /// Capped at half the clip here rather than on the bookmark: a bookmark's
    /// times move, and a value clamped where it was entered could not grow back
    /// when the cut was lengthened again. Half at each end means a fade in and a
    /// fade out can meet in the middle but never cross — crossing makes the tail
    /// brighten as it ends.
    /// </remarks>
    private static IEnumerable<string> FadeFilters(Bookmark b, bool video)
    {
        if (!b.HasFade) yield break;

        // The clip as written, which is what the fades are measured in.
        var length = b.DurationSeconds / b.Speed;
        var name = video ? "fade" : "afade";

        var fadeIn = Math.Min(b.FadeInSeconds, length / 2);
        if (fadeIn > 0) yield return $"{name}=t=in:st=0:d={Fmt(fadeIn)}";

        var fadeOut = Math.Min(b.FadeOutSeconds, length / 2);
        if (fadeOut > 0)
            yield return $"{name}=t=out:st={Fmt(Math.Max(0, length - fadeOut))}:d={Fmt(fadeOut)}";
    }

    private async Task CreateSegmentAsync(string input, string output, Bookmark b,
        CancellationToken ct, IReadOnlyList<MediaStream>? streams = null,
        bool rotationIsMetadata = false)
    {
        var start = TimeSpan.FromSeconds(b.StartSeconds).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
        var end   = TimeSpan.FromSeconds(b.EndSeconds).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);

        var vf = PictureFilters(b, rotationIsMetadata);
        var af = SoundFilters(b);

        // A stream copy can only begin at a keyframe, so an exact cut has to be
        // re-encoded whether or not any filter asked for it. Normalizing
        // loudness means touching the audio, which rules out a copy for the same
        // reason — as does muting, which is the one thing that puts a filter on
        // the audio chain without putting one on the picture.
        bool reencode = PreciseCuts || NormalizeAudio || b.IsMuted || vf.Count > 0;

        // Only the start was the reason to re-encode, so only the start needs
        // it. Anything else asking for the encoder needs every frame, and the
        // whole segment goes the precise way below.
        var smart = PreciseCuts && SmartCuts;
        var accuracyOnly = smart && !NormalizeAudio && !b.IsMuted && vf.Count == 0;

        if (accuracyOnly && await TrySmartSegmentAsync(input, output, b, streams, ct))
            return;

        var sb = new StringBuilder();
        sb.Append($"-hide_banner -y -ss {start} -to {end} " +
                  $"{OpenVideo(input)}-i {Quoted(input)} ");

        if (vf.Count > 0)
            sb.Append($"-vf \"{string.Join(",", vf)}\" ");
        if (af.Count > 0)
            sb.Append($"-af \"{string.Join(",", af)}\" ");

        // Segments are .mp4 whatever the final container is, so the subtitles
        // have to be mov_text from here on. Blank when nothing was probed, and
        // then this behaves exactly as it always did.
        var mapping = streams is null ? string.Empty : MappingFor(streams, ".mp4");
        sb.Append(mapping);

        if (reencode)
        {
            // Segments stay H.264/AAC whatever the final container is — the
            // concat step converts once at the end if it has to, which is
            // cheaper than encoding every segment into the target codec.
            sb.Append($"-c:v {VideoCodec} {QualityArgs} -pix_fmt yuv420p ");
            sb.Append("-c:a aac -b:a 192k -ar 48000 -ac 2 ");

            // Beside smart segments, this one has to carry its parameter sets
            // in the stream as they do, and keep the same clock — see
            // SmartCuts for what goes wrong at the join otherwise.
            if (smart) sb.Append(SmartSegmentVideoArgs);
        }
        else if (mapping.Length > 0)
        {
            // Not a blanket -c copy: the subtitle codec is already named by the
            // mapping, and a later -c copy would override it and try to push
            // subrip into MP4, which fails the mux.
            sb.Append("-c:v copy -c:a copy ");
        }
        else
        {
            sb.Append("-c copy ");
        }

        sb.Append($"{Quoted(output)}");

        await RunAsync(sb.ToString(), null, ct);
    }

    /// <summary>
    /// What every segment written in smart mode shares: parameter sets in the
    /// stream, and a 90 kHz clock.
    /// </summary>
    private const string SmartSegmentVideoArgs = "-flags:v -global_header -video_track_timescale 90000 ";

    /// <summary>
    /// The facts a smart cut needs about a source's picture.
    /// </summary>
    private readonly record struct SmartCutSource(string Codec, string PixelFormat, string Profile);

    /// <summary>
    /// Writes one segment by re-encoding from its start to the next keyframe
    /// and copying the rest.
    /// </summary>
    /// <returns>
    /// False when this source or this cut cannot be done that way — not H.264,
    /// no keyframe close enough, or any step failing — and the caller then
    /// re-encodes the segment in full. A smart cut that goes wrong costs the
    /// time it took, never the clip.
    /// </returns>
    private async Task<bool> TrySmartSegmentAsync(string input, string output, Bookmark b,
        IReadOnlyList<MediaStream>? streams, CancellationToken ct)
    {
        // Half a millisecond: far below a frame at any real rate, and enough
        // to absorb the rounding between ffprobe's printed times and ours.
        const double Eps = 0.0005;

        var folder = Path.GetDirectoryName(output) ?? Path.GetTempPath();
        var stem = Path.Combine(folder, Path.GetFileNameWithoutExtension(output));
        var head = stem + "-head.ts";
        var tail = stem + "-tail.ts";
        var list = stem + "-parts.txt";

        try
        {
            // The head has to be re-encoded into something the copied tail
            // can follow, which x264 can only promise for H.264 in plain
            // 8-bit 4:2:0. Anything else is cut the precise way.
            var source = await SmartCutSourceAsync(input, ct);
            if (source is not { Codec: "h264", PixelFormat: "yuv420p" } picture) return false;

            var start = b.StartSeconds;
            var end = b.EndSeconds;

            var origin = await StreamStartTimeAsync(input, ct);
            var frames = (await VideoPacketsAsync(input, start + origin,
                              Math.Min(end, start + SmartCutSearchSeconds) + origin + 1.0, ct))
                .Select(p => (Time: p.Time - origin, p.Key))
                .Where(p => p.Time >= start - Eps)
                .OrderBy(p => p.Time)
                .ToList();

            if (frames.Count == 0) return false;

            // The first frame a precise cut would have shown, and the first
            // keyframe from there on that still falls inside the cut.
            var first = frames[0].Time;
            var keyIndex = frames.FindIndex(p => p.Key && p.Time < end - Eps);
            if (keyIndex < 0) return false;

            var key = frames[keyIndex].Time;
            var headFrames = frames.Count(p => p.Time < key - Eps);

            var parts = new List<string>();

            if (headFrames > 0)
            {
                // Counted in frames rather than measured in seconds, so the
                // head stops on the frame before the keyframe and neither
                // repeats nor drops the one the tail starts with. Read the same
                // way the precise path reads, so it starts on the same frame.
                var profile = picture.Profile.ToLowerInvariant() switch
                {
                    "high" => "-profile:v high ",
                    "main" => "-profile:v main ",
                    "baseline" or "constrained baseline" => "-profile:v baseline ",
                    _ => string.Empty
                };

                await RunAsync($"-hide_banner -y -ss {Secs(start)} {OpenVideo(input)}-i {Quoted(input)} " +
                               $"-map 0:v:0 -an -sn -dn -frames:v {headFrames} " +
                               $"-c:v libx264 -preset medium -crf 16 -pix_fmt yuv420p {profile}" +
                               $"-fps_mode passthrough -f mpegts {Quoted(head)}", null, ct);
                parts.Add(head);
            }

            // Asked for a hair past the keyframe: a copy starts from the
            // keyframe at or before the time given, and a time rounded a
            // fraction below it would start from the one before. A second
            // over the end is trimmed off when the parts are wrapped below.
            await RunAsync($"-hide_banner -y -ss {Secs(key + Eps)} {OpenVideoKeepingTimestamps(input)}" +
                           $"-i {Quoted(input)} -t {Secs(end - key + 1.0)} " +
                           "-map 0:v:0 -an -sn -dn -c:v copy -avoid_negative_ts make_zero " +
                           $"-f mpegts {Quoted(tail)}", null, ct);
            parts.Add(tail);

            await File.WriteAllLinesAsync(list,
                parts.Select(f => $"file '{f.Replace("'", "'\\''")}'"), ct);

            // The picture from the parts, everything else from the source.
            // Audio is encoded exactly as a precise segment's is, so smart and
            // precise segments can sit side by side in one merge.
            var mapping = streams is null ? string.Empty : MappingFor(streams, ".mp4");
            mapping = mapping.Length == 0
                ? "-map 0:v:0 -map 1:a? "
                : "-map 0:v:0 " + mapping.Replace("-map 0:v:0 ", string.Empty).Replace("-map 0:", "-map 1:");

            await RunAsync($"-hide_banner -y -f concat -safe 0 -i {Quoted(list)} " +
                           $"-ss {Secs(start)} {OpenVideo(input)}-i {Quoted(input)} " +
                           $"{mapping}-t {Secs(end - first)} " +
                           "-c:v copy -c:a aac -b:a 192k -ar 48000 -ac 2 " +
                           $"{SmartSegmentVideoArgs}{Quoted(output)}", null, ct);

            return File.Exists(output) && new FileInfo(output).Length > 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
        finally
        {
            foreach (var f in new[] { head, tail, list })
                try { File.Delete(f); } catch { /* the merge's folder goes anyway */ }
        }
    }

    /// <summary>Seconds to six places, for times that must not round onto a neighbour.</summary>
    private static string Secs(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>
    /// Codec, pixel format and profile of the first video stream, or null when
    /// they cannot be read.
    /// </summary>
    private async Task<SmartCutSource?> SmartCutSourceAsync(string input, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = "-v error -select_streams v:0 -show_entries stream=codec_name,pix_fmt,profile " +
                            $"-of default=noprint_wrappers=1 {Quoted(input)}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p is null) return null;

            var text = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);

            string codec = "", pix = "", profile = "";
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = line.IndexOf('=');
                if (eq < 0) continue;
                var value = line[(eq + 1)..].Trim();
                switch (line[..eq].Trim())
                {
                    case "codec_name": codec = value; break;
                    case "pix_fmt": pix = value; break;
                    case "profile": profile = value; break;
                }
            }

            return codec.Length == 0 ? null : new SmartCutSource(codec, pix, profile);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    /// <summary>
    /// Presentation time and keyframe flag of every video packet in a span,
    /// on the file's own clock.
    /// </summary>
    /// <remarks>
    /// Packets rather than frames: nothing is decoded, so reading even thirty
    /// seconds of a 4K file is quick. Read with the edit list ignored, the
    /// same as every cut reads the file, so the times agree with the marks.
    /// </remarks>
    private async Task<List<(double Time, bool Key)>> VideoPacketsAsync(
        string input, double from, double to, CancellationToken ct)
    {
        var packets = new List<(double, bool)>();

        var psi = new ProcessStartInfo
        {
            FileName = _ffprobePath,
            Arguments = $"-v error {OpenVideoKeepingTimestamps(input)}-select_streams v:0 " +
                        $"-read_intervals {Secs(Math.Max(0, from))}%{Secs(to)} " +
                        $"-show_entries packet=pts_time,flags -of csv=p=0 {Quoted(input)}",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var p = Process.Start(psi);
        if (p is null) return packets;

        var text = await p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);

        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Trim().Split(',');
            if (fields.Length < 2) continue;
            if (!double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var time))
                continue;

            packets.Add((time, fields[1].Contains('K')));
        }

        return packets;
    }

    // ------------------------------------------------------------------
    // Compress to a target size
    // ------------------------------------------------------------------

    /// <summary>
    /// How a file will be squeezed into a size: the two bitrates, and the
    /// height the picture is brought down to, if it is.
    /// </summary>
    /// <param name="MaxHeight">Null when the picture keeps its own size.</param>
    public readonly record struct CompressPlan(int VideoKbps, int AudioKbps, int? MaxHeight);

    /// <summary>
    /// Works out the bitrates that land a video of this length in this many
    /// bytes, or says why nothing can.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Six percent comes off the top for the container. MP4's indexes and
    /// headers are small but not nothing, and a target is a limit somebody
    /// has to fit under — an upload refused for being 10.1 MB is the failure
    /// this exists to prevent.
    /// </para>
    /// <para>
    /// The audio gives way first as the budget shrinks, because voices stay
    /// clear at 64 kbps long after a picture at the same saving has turned to
    /// blocks. Then the picture comes down in size: fewer pixels at a decent
    /// bitrate look far better than full size at a starved one, and the
    /// thresholds are roughly where H.264 stops holding each size together.
    /// </para>
    /// </remarks>
    public static CompressPlan PlanCompression(double durationSeconds, long targetBytes,
        bool hasAudio, int sourceHeight)
    {
        if (durationSeconds <= 0)
            throw new InvalidOperationException("The video's length could not be read, so there is nothing to divide the size by.");

        var totalKbps = targetBytes * 8.0 / 1000.0 / durationSeconds * 0.94;

        var audio = !hasAudio ? 0
                  : totalKbps >= 1000 ? 128
                  : totalKbps >= 400 ? 96
                  : 64;

        var video = (int)Math.Floor(totalKbps - audio);

        // Below this there is no picture worth sending, at any size.
        const int FloorKbps = 60;
        if (video < FloorKbps)
        {
            var neededMb = Math.Ceiling((FloorKbps + audio) * 1000.0 / 8.0 * durationSeconds / 0.94 / 1024 / 1024);
            throw new InvalidOperationException(
                $"{targetBytes / 1024.0 / 1024.0:0.#} MB is too small for {Bookmark.FormatTime(durationSeconds)} of video. " +
                $"It would need at least {neededMb:0} MB.");
        }

        int? cap = video >= 2500 ? null
                 : video >= 1300 ? 1080
                 : video >= 700 ? 720
                 : video >= 350 ? 480
                 : 360;

        if (cap is { } c && sourceHeight > 0 && sourceHeight <= c) cap = null;

        return new CompressPlan(video, audio, cap);
    }

    /// <summary>
    /// Re-encodes a video to come in at, or just under, a given size.
    /// </summary>
    /// <remarks>
    /// Two passes, because one cannot hit a size: a single pass at a bitrate
    /// spends it evenly, and a video is not evenly hard to encode. The first
    /// pass measures where the detail is and the second spends the budget
    /// there. Always x264 — the GPU encoders have no second pass to give.
    ///
    /// The first audio track only, and no subtitles: every extra track is
    /// bytes the picture does not get, and a file being made small to send
    /// is not one anybody needs a commentary track in.
    /// </remarks>
    public async Task<CompressPlan> CompressToSizeAsync(string inputPath, string outputPath, long targetBytes,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        var duration = await GetDurationAsync(inputPath);
        var hasAudio = await HasAudioAsync(inputPath);
        var (_, height) = await GetVideoSizeAsync(inputPath);

        var plan = PlanCompression(duration, targetBytes, hasAudio, height);

        var scale = plan.MaxHeight is { } h ? $"-vf \"scale=-2:{h}\" " : string.Empty;
        // Passthrough on both passes. Left to itself ffmpeg treats the two
        // outputs differently: the null muxer takes frames as they come, MP4
        // pads a variable-rate source out to a constant rate with duplicates.
        // The second pass then has frames the first never measured, x264
        // warns, and on a long enough file it fails outright.
        var video = $"-fps_mode passthrough -c:v libx264 -preset medium -b:v {plan.VideoKbps}k -pix_fmt yuv420p ";

        var log = Path.Combine(Path.GetTempPath(), "mpc-compress-" + Guid.NewGuid().ToString("N")[..8]);

        IProgress<FFmpegProgressEventArgs>? Pass(int number) => progress is null ? null
            : new Progress<FFmpegProgressEventArgs>(e => progress.Report(new FFmpegProgressEventArgs
            {
                Message = $"Pass {number} of 2",
                Current = (int)((number - 1) * 50 + e.Percent / 2),
                Total = 100
            }));

        try
        {
            await RunAsync($"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} -map 0:v:0 {scale}" +
                           $"{video}-pass 1 -passlogfile {Quoted(log)} -an -f null NUL",
                           Pass(1), ct, duration);

            var audio = plan.AudioKbps > 0 ? $"-map 0:a:0? -c:a aac -b:a {plan.AudioKbps}k -ac 2 " : "-an ";

            await RunAsync($"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} -map 0:v:0 {scale}" +
                           $"{video}-pass 2 -passlogfile {Quoted(log)} {audio}-movflags +faststart " +
                           $"{Quoted(outputPath)}",
                           Pass(2), ct, duration);
        }
        finally
        {
            // x264 leaves a log and its macroblock-tree beside it.
            foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(log) + "*"))
                try { File.Delete(f); } catch { /* temp; Windows will have it eventually */ }
        }

        return plan;
    }

    // ------------------------------------------------------------------
    // Watermark
    // ------------------------------------------------------------------

    /// <summary>Where a watermark sits on the picture.</summary>
    public enum WatermarkPosition { TopLeft, TopRight, BottomLeft, BottomRight, Center }

    /// <summary>
    /// A watermark: either words or a picture, never both.
    /// </summary>
    /// <param name="SizePercent">
    /// Text height as a percentage of the picture's height, or an image's
    /// width as a percentage of the picture's width. Relative, so one setting
    /// suits a batch of files at different sizes.
    /// </param>
    /// <param name="Opacity">0 to 1.</param>
    public sealed record WatermarkSpec(string? Text, string? ImagePath, WatermarkPosition Position,
        double SizePercent, double Opacity);

    /// <summary>
    /// Writes a copy of a video with text or an image laid over every frame.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The text is handed to drawtext in a file rather than on the command
    /// line. Words typed by a person can carry every character drawtext and
    /// the filtergraph parser treat as syntax — colons, quotes, percent signs,
    /// backslashes — and a file is read as it stands.
    /// </para>
    /// <para>
    /// Kept clear of the edge by three percent of the picture's height on
    /// every side, so a corner mark is not cropped by a player that overscans
    /// and does not sit on the rounded corner of a phone screen.
    /// </para>
    /// </remarks>
    public async Task AddWatermarkAsync(string inputPath, string outputPath, WatermarkSpec spec,
        VideoFormats.Format format, IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        var opacity = Math.Clamp(spec.Opacity, 0, 1);
        var streams = await ListStreamsAsync(inputPath, ct);
        var encode = VideoFormats.ApplyEncoder(format, VideoCodec, QualityArgs);

        var textFile = string.Empty;
        string args;

        try
        {
            if (!string.IsNullOrWhiteSpace(spec.Text))
            {
                textFile = Path.Combine(Path.GetTempPath(), "mpc-watermark-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
                await File.WriteAllTextAsync(textFile, spec.Text.Trim(), new UTF8Encoding(false), ct);

                var (x, y) = spec.Position switch
                {
                    WatermarkPosition.TopLeft => ("h*0.03", "h*0.03"),
                    WatermarkPosition.TopRight => ("w-tw-h*0.03", "h*0.03"),
                    WatermarkPosition.BottomLeft => ("h*0.03", "h-th-h*0.03"),
                    WatermarkPosition.BottomRight => ("w-tw-h*0.03", "h-th-h*0.03"),
                    _ => ("(w-tw)/2", "(h-th)/2")
                };

                var size = Fmt(Math.Clamp(spec.SizePercent, 1, 50) / 100.0);
                var draw = $"drawtext=fontfile='{FilterPath(WatermarkFont())}':textfile='{FilterPath(textFile)}':expansion=none" +
                           $":fontsize=h*{size}:fontcolor=white@{Fmt(opacity)}" +
                           $":shadowcolor=black@{Fmt(opacity * 0.6)}:shadowx=2:shadowy=2:x={x}:y={y}";

                args = $"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} " +
                       $"{MappingFor(streams, format.Extension, viaMp4Segments: false)}" +
                       $"-vf \"{draw}\" {encode} {Quoted(outputPath)}";
            }
            else if (!string.IsNullOrWhiteSpace(spec.ImagePath) && File.Exists(spec.ImagePath))
            {
                var (width, _) = await GetVideoSizeAsync(inputPath);
                if (width <= 0) throw new InvalidOperationException("The video's size could not be read.");

                // Even, because a picture an odd number of pixels wide can
                // trip the encoder after the overlay is composited.
                var markWidth = Math.Max(2, (int)Math.Round(width * Math.Clamp(spec.SizePercent, 1, 100) / 100.0 / 2) * 2);

                var (x, y) = spec.Position switch
                {
                    WatermarkPosition.TopLeft => ("H*0.03", "H*0.03"),
                    WatermarkPosition.TopRight => ("W-w-H*0.03", "H*0.03"),
                    WatermarkPosition.BottomLeft => ("H*0.03", "H-h-H*0.03"),
                    WatermarkPosition.BottomRight => ("W-w-H*0.03", "H-h-H*0.03"),
                    _ => ("(W-w)/2", "(H-h)/2")
                };

                // Everything but the picture, from the source as it stands.
                var rest = MappingFor(streams, format.Extension, viaMp4Segments: false)
                    .Replace("-map 0:v:0 ", string.Empty);
                if (rest.Length == 0) rest = "-map 0:a? ";

                var graph = $"[1:v]scale={markWidth}:-1,format=rgba,colorchannelmixer=aa={Fmt(opacity)}[mark];" +
                            $"[0:v][mark]overlay={x}:{y}:format=auto[out]";

                args = $"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} -i {Quoted(spec.ImagePath)} " +
                       $"-filter_complex \"{graph}\" -map \"[out]\" {rest}{encode} {Quoted(outputPath)}";
            }
            else
            {
                throw new InvalidOperationException("There is no watermark to add: no text was typed and no image was chosen.");
            }

            await RunAsync(args, progress, ct, await GetDurationAsync(inputPath));
        }
        finally
        {
            if (textFile.Length > 0) try { File.Delete(textFile); } catch { /* temp */ }
        }
    }

    /// <summary>
    /// A bold sans-serif that every Windows has, for drawtext to draw with.
    /// </summary>
    private static string WatermarkFont()
    {
        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var name in new[] { "segoeuib.ttf", "arialbd.ttf", "segoeui.ttf", "arial.ttf" })
        {
            var path = Path.Combine(fonts, name);
            if (File.Exists(path)) return path;
        }

        throw new InvalidOperationException("No usable font was found in the Windows fonts folder.");
    }

    /// <summary>
    /// A path written as a filter option inside single quotes.
    /// </summary>
    /// <remarks>
    /// Forward slashes, and the drive's colon escaped — the option parser
    /// splits on colons even inside the quotes the graph parser has already
    /// removed. A quote in the path cannot be carried at all.
    /// </remarks>
    private static string FilterPath(string path)
    {
        if (path.Contains('\''))
            throw new InvalidOperationException($"This path has an apostrophe in it, which ffmpeg's filters cannot read: {path}");

        return path.Replace('\\', '/').Replace(":", "\\:");
    }

    // ------------------------------------------------------------------
    // Strip metadata
    // ------------------------------------------------------------------

    /// <summary>
    /// Writes a copy of a video with its tags removed and its streams copied
    /// untouched.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What goes: the file's tags — title, comment, creation time, the
    /// encoder's name, and the location a phone writes into every video it
    /// records — and every stream's tags with them. Data tracks go too, which
    /// is where cameras like GoPro keep a second-by-second GPS log, and cover
    /// art, which is a picture somebody chose and may say as much as a tag.
    /// </para>
    /// <para>
    /// What stays: picture, sound, subtitles, Matroska's font attachments
    /// (without them styled subtitles fall back to a default face), and the
    /// display rotation — that is side data on the stream rather than a tag,
    /// and dropping it would turn every portrait phone video on its side.
    /// Chapters stay; they are structure, not a description of the owner.
    /// </para>
    /// </remarks>
    public async Task StripVideoMetadataAsync(string inputPath, string outputPath,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        var args = $"-hide_banner -y {OpenVideoKeepingTimestamps(inputPath)}-i {Quoted(inputPath)} " +
                   "-map 0:V? -map 0:a? -map 0:s? -map 0:t? -c copy " +
                   "-map_metadata -1 -map_metadata:s -1 -fflags +bitexact " +
                   $"{Quoted(outputPath)}";

        await RunAsync(args, progress, ct, await GetDurationAsync(inputPath));
    }

    // ------------------------------------------------------------------
    // Simple multi-file concat (bulk merge)
    // ------------------------------------------------------------------
    public Task ConcatFilesAsync(IEnumerable<string> inputFiles, string outputPath,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        var files = inputFiles.ToList();
        return WriteViaPartialAsync(outputPath, files,
            partial => ConcatFilesIntoAsync(files, partial, Path.GetFileName(outputPath), progress, ct));
    }

    private async Task ConcatFilesIntoAsync(List<string> files, string outputPath, string outputName,
        IProgress<FFmpegProgressEventArgs>? progress, CancellationToken ct)
    {
        if (files.Count < 2)
            throw new ArgumentException("Need at least two files");

        var tempDir = Path.Combine(Path.GetTempPath(), "mpc-bulk-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);

        // Segments are brought to one frame rate and one frame size before the
        // join, because the concat demuxer neither re-times nor rescales what
        // it is given: mixing 30fps with 60fps produced one file holding both,
        // under a container declaring a single rate, and MPC-HC stalls at that
        // discontinuity. Mixing sizes was worse — the container reported the
        // first clip's dimensions while later frames were a different size.
        //
        // Both are skipped when the inputs already agree, which is the common
        // case and was costing real time for nothing: normalising is a re-scale
        // and a re-time per clip, and a merge of matching clips needs neither.
        var rates = new List<(string Text, double Value)>();
        var sizes = new List<(int Width, int Height)>();
        foreach (var file in files)
        {
            rates.Add(await GetFrameRateRationalAsync(file));
            sizes.Add(await GetVideoSizeAsync(file));
        }

        // The highest rate among the inputs — deliberately not the most common
        // one, which is how the frame size below is chosen.
        //
        // The two are picked differently because the trade differs. Raising a
        // clip's rate duplicates frames and loses nothing, while lowering one
        // discards motion that cannot come back, and the cost of choosing the
        // highest is mild: rate scales encoding time linearly, so 30 to 60 is
        // twice the work. Size scales with pixel count, so 640x360 to 1920x1080
        // is nine times, and the upscale invents no detail in exchange. Paying
        // double to keep every clip's motion is worth it; paying ninefold to
        // enlarge a clip that has no more detail to show is not.
        //
        // Capped, because the rate this is read from can be a fiction.
        // ffprobe's r_frame_rate is the lowest rate that can represent every
        // timestamp exactly, not the rate the clip plays at — a file with one
        // irregular timestamp can report hundreds. Encoding cost is linear in
        // the rate, so an unchecked outlier turns a one-minute merge into a
        // twenty-minute one. Anything above the cap is not a frame rate anybody
        // shot at, and is ignored.
        var usableRates = rates.Where(r => r.Value > 0 && r.Value <= MaxPlausibleFrameRate).ToList();
        var targetRate = usableRates.Count > 0
            ? usableRates.OrderByDescending(r => r.Value).First()
            : ("", 0.0);

        // Nothing to do when every clip already runs at that rate.
        var ratesAgree = rates.All(r => r.Value > 0 && Math.Abs(r.Value - targetRate.Item2) < 0.01);

        // -fps_mode cfr is the half that actually removes the discontinuity:
        // -r alone sets the nominal rate while leaving source timestamps in
        // place, and it is the timestamps the player trips over.
        var rateArgs = string.IsNullOrEmpty(targetRate.Item1) || ratesAgree
            ? string.Empty
            : $"-r {targetRate.Item1} -fps_mode cfr ";

        // The size most of the clips already are, falling back to the largest
        // when no size has a majority. See the frame rate above for why this
        // one votes and that one does not.
        //
        // Targeting the largest meant a single high-resolution clip dragged
        // every other clip up to meet it, at nine times the encoding work for a
        // 640x360 clip going to 1920x1080 — and the upscale invents no detail
        // the source did not have. Letting the majority win converts the odd
        // clip instead of converting everything to accommodate it.
        //
        // Always an actual input's dimensions, never a computed box: taking the
        // widest width with the tallest height would turn a landscape clip
        // merged with a portrait one into a square that neither clip is.
        var (targetWidth, targetHeight) = sizes
            .Where(s => s.Width > 0 && s.Height > 0)
            .GroupBy(s => s)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => (long)g.Key.Width * g.Key.Height)
            .Select(g => g.Key)
            .FirstOrDefault();

        // An unreadable size counts as disagreement: normalising a clip that
        // might already match is a wasted rescale, but skipping one that does
        // not is the broken output this exists to prevent.
        var sizesAgree = sizes.All(s => s.Width == targetWidth && s.Height == targetHeight);

        // Fit inside the target and fill the remainder with black, rather than
        // stretching to it: a 4:3 clip joined to a 16:9 one keeps its geometry
        // and gains bars, which is the conventional and reversible answer.
        // Distorting faces to avoid black edges is not a trade worth making.
        //
        // setsar=1 is part of the fix, not decoration. Two files can share a
        // pixel size and still declare different sample aspect ratios, and the
        // concat would carry only the first — silently stretching the rest. So
        // this is skipped only when every clip is already the same size, not
        // merely when scaling would be a no-op.
        var scaleArgs = targetWidth > 0 && targetHeight > 0 && !sizesAgree
            ? $"-vf \"scale={targetWidth}:{targetHeight}:force_original_aspect_ratio=decrease," +
              $"pad={targetWidth}:{targetHeight}:(ow-iw)/2:(oh-ih)/2,setsar=1\" "
            : string.Empty;

        try
        {
            // Re-encode each to a common format first (safer for mixed sources)
            var segments = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                // Named and counted, as the per-segment line of a bookmark
                // merge is. The panel carries its own "4/10" and does not
                // need this — but the console keeps every line, and
                // "Preparing" four times over says nothing about what was
                // prepared or in what order.
                progress?.Report(new FFmpegProgressEventArgs
                {
                    Message = $"Merging file {i + 1}/{files.Count}",
                    Detail = $"\"{Path.GetFileName(files[i])}\" at " +
                             Models.Bookmark.FormatDuration(await GetDurationAsync(files[i])),
                    Current = i,
                    Total = files.Count + 1,
                    File = Path.GetFileName(files[i])
                });

                var seg = Path.Combine(tempDir, $"s{i:D3}.mp4");
                // Deliberately the Fast profile whatever Settings says: these
                // are throwaway intermediates that the concat step copies, so
                // effort spent here buys nothing. Routed through the chosen
                // encoder all the same, since x264's presets mean nothing to a
                // GPU encoder.
                var args = $"-hide_banner -y {OpenVideoKeepingTimestamps(files[i])}-i {Quoted(files[i])} " +
                           $"-c:v {VideoCodec} {VideoEncoders.QualityArgsFor(Encoder, EncodingQuality.Fast)} " +
                           $"{scaleArgs}{rateArgs}-pix_fmt yuv420p -c:a aac -ar 48000 -ac 2 {Quoted(seg)}";
                await RunAsync(args, null, ct);
                segments.Add(seg);
            }

            var listFile = Path.Combine(tempDir, "list.txt");
            await File.WriteAllLinesAsync(listFile,
                segments.Select(s => $"file '{s.Replace("'", "'\\''")}'"), ct);

            progress?.Report(new FFmpegProgressEventArgs
            {
                Message = "Concatenating files",
                Current = files.Count,
                Total = files.Count + 1,
                File = outputName
            });

            // Video is copied; audio is re-encoded across the joined timeline.
            //
            // Copying both left a timestamp overlap at every seam. AAC codes
            // 1024 samples at a time, so a segment whose video runs exactly
            // 2.000s carries 96256 samples of audio rather than 96000 — the
            // encoder cannot emit a partial frame. Each segment's audio
            // therefore outlasts its own video, the next one starts before it
            // has finished, and ffmpeg reported non-monotonic DTS once per
            // join. Re-encoding removes the per-segment padding by producing
            // one continuous stream, and the warnings with it.
            //
            // Only the audio: the video is already normalised and stream-copied,
            // which is what keeps the join cheap. Audio is a rounding error
            // beside the per-input video encodes that have already run.
            var concatArgs = $"-hide_banner -y -f concat -safe 0 -i {Quoted(listFile)} " +
                             $"-c:v copy -c:a aac -ar 48000 -ac 2 {Quoted(outputPath)}";
            await RunAsync(concatArgs, null, ct);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    // ------------------------------------------------------------------
    // Core process runner
    // ------------------------------------------------------------------
    /// <param name="totalSeconds">
    /// Duration of the material being written, used to turn ffmpeg's
    /// <c>time=</c> output into a real percentage. Pass 0 when unknown — the
    /// caller then gets progress messages with no percentage rather than a
    /// bar that sits at 0% for the whole job.
    /// </param>
    /// <summary>
    /// Turns a failed ffmpeg run into something a person can act on.
    /// </summary>
    /// <remarks>
    /// Names the encoder when a GPU one is selected. A hardware encoder that
    /// opened successfully during the settings probe can still fail on real
    /// content — an unusual resolution, a bit depth the chip does not do — and
    /// the encoder is then the first thing worth changing. Nothing else in the
    /// message would point at it.
    /// </remarks>
    private string DescribeFailure(int exitCode, Queue<string> recentErrors, string arguments)
    {
        string[] lines;
        lock (recentErrors) lines = recentErrors.ToArray();

        var detail = lines.Length > 0
            ? Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, lines)
            : string.Empty;

        // Only when the GPU encoder was actually in this command. Some jobs
        // are always x264 whatever the setting — Compress to size, smart-cut
        // heads — and blaming the GPU for those sends somebody to the wrong
        // setting.
        var hint = Encoder != VideoEncoder.Software && arguments.Contains(VideoEncoders.CodecFor(Encoder))
            ? Environment.NewLine + Environment.NewLine +
              $"This used the {VideoEncoders.DisplayName(Encoder)} encoder. If it keeps failing, " +
              "switch the H.264 encoder back to Software in Settings ▸ Encoding — it works on any machine."
            : string.Empty;

        return $"FFmpeg exited with code {exitCode}.{detail}{hint}";
    }

    private async Task RunAsync(string arguments, IProgress<FFmpegProgressEventArgs>? progress,
                                CancellationToken ct, double totalSeconds = 0)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        var tcs = new TaskCompletionSource<int>();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null) LogReceived?.Invoke(this, e.Data);
        };

        // ffmpeg says why it failed on stderr, and this used to read that
        // stream purely to scrape a progress percentage out of it — so a
        // failed job reported nothing but its exit code. "FFmpeg exited with
        // code -1313558101" is not something anyone can act on. Keeping the
        // last few lines costs nothing and turns that into an actual reason.
        var recentErrors = new Queue<string>();

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            LogReceived?.Invoke(this, e.Data);

            if (e.Data.Trim().Length > 0)
            {
                lock (recentErrors)
                {
                    recentErrors.Enqueue(e.Data.Trim());
                    while (recentErrors.Count > 6) recentErrors.Dequeue();
                }
            }

            if (progress == null) return;

            // ffmpeg reports "time=HH:MM:SS.ss" on stderr as it encodes.
            // Against a known total that is a real percentage; without one
            // there is nothing to divide by, which is why the bar used to
            // stay at 0% for an entire convert.
            var m = Regex.Match(e.Data, @"time=(\d+):(\d{2}):(\d{2}(?:\.\d+)?)");
            if (!m.Success) return;

            var done = int.Parse(m.Groups[1].Value) * 3600
                     + int.Parse(m.Groups[2].Value) * 60
                     + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);

            if (totalSeconds > 0)
            {
                // Report in whole percent — Current/Total drive Percent.
                var pct = (int)Math.Clamp(done / totalSeconds * 100, 0, 100);
                progress.Report(new FFmpegProgressEventArgs
                {
                    Message = $"Encoding {Bookmark.FormatTime(done)} of {Bookmark.FormatTime(totalSeconds)}",
                    Current = pct,
                    Total = 100
                });
            }
            else
            {
                progress.Report(new FFmpegProgressEventArgs
                {
                    Message = $"Encoding {Bookmark.FormatTime(done)}"
                });
            }
        };

        process.Exited += (_, _) => tcs.TrySetResult(process.ExitCode);

        if (!process.Start())
            throw new InvalidOperationException("Failed to start FFmpeg");

        // Registered after a successful start and removed in the finally
        // below, so the list only ever holds processes that are actually ours
        // and actually running.
        lock (_running)
        {
            _running.Add(process);
            if (_suspended) Hold(process, true);
        }

        try
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await using var reg = ct.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
                tcs.TrySetCanceled(ct);
            });

            var exitCode = await tcs.Task;

            // The Exited event fires before the redirected output readers have
            // drained and before the handles ffmpeg held on its input and
            // output files are necessarily released. The parameterless
            // WaitForExit is the documented way to block for exactly that —
            // without it, deleting the source immediately after an operation
            // could fail with a sharing violation on a process that had, as
            // far as the event was concerned, already finished.
            try { process.WaitForExit(); } catch { /* already reaped */ }

            if (exitCode != 0)
                throw new Exception(DescribeFailure(exitCode, recentErrors, arguments));
        }
        finally
        {
            lock (_running) _running.Remove(process);
        }
    }

    /// <summary>
    /// Scans a video and proposes clip ranges from silence, black frames or
    /// scene cuts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Turns marking from "find every boundary yourself" into "correct the
    /// ones it found". The proposals are never applied here — the caller shows
    /// them and the user decides, because detection on real footage is a good
    /// first guess and nothing more.
    /// </para>
    /// <para>
    /// A full decode is unavoidable: these filters have to see every frame or
    /// sample. On a long video that takes a while, so it reports progress and
    /// honours cancellation.
    /// </para>
    /// </remarks>
    public async Task<List<DetectedRange>> DetectRangesAsync(
        string inputPath, DetectionSettings settings,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        if (!File.Exists(inputPath)) return new List<DetectedRange>();

        var duration = await GetDurationAsync(inputPath);

        // -an / -vn where the other stream is irrelevant: decoding video for a
        // silence scan is most of the cost for none of the answer.
        var filter = settings.Mode switch
        {
            DetectionMode.BlackFrames =>
                $"-vn:__none__ -an -vf blackdetect=d={Fmt(settings.MinBoundarySeconds)}:pic_th={Fmt(settings.Threshold)}",
            DetectionMode.SceneChanges =>
                $"-an -vf select='gt(scene\\,{Fmt(settings.Threshold)})',showinfo",
            _ =>
                $"-vn -af silencedetect=noise={Fmt(settings.Threshold)}dB:d={Fmt(settings.MinBoundarySeconds)}"
        };

        // blackdetect needs the video; the placeholder above only existed to
        // keep the switch arms parallel.
        filter = filter.Replace("-vn:__none__ ", string.Empty);

        var args = $"-hide_banner -nostats {OpenVideo(inputPath)}-i {Quoted(inputPath)} {filter} -f null -";
        var log = await RunCaptureAsync(args, duration, progress, ct);

        var ranges = settings.Mode switch
        {
            DetectionMode.SceneChanges => FromCutPoints(log, duration),
            DetectionMode.BlackFrames  => Complement(ParsePairs(log, @"black_start:([\d.]+)\s+black_end:([\d.]+)"), duration),
            _                          => Complement(ParseSilences(log), duration)
        };

        return ranges
            .Where(r => r.Duration >= settings.MinClipSeconds)
            .ToList();
    }

    private static string Fmt(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// A file path as one argument of a command line.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The commands here are assembled as one string rather than through
    /// <c>ArgumentList</c>, because most of what is in them is flags and
    /// filtergraphs — <c>-vf "scale=…,crop=…"</c> — which carry their own
    /// commas, colons and escaping. Handing those to ArgumentList would
    /// mean unpicking the quoting of every filter in the program.
    /// </para>
    /// <para>
    /// A path is the only part of such a command that comes from outside,
    /// so it is the only part that has to be proved harmless. Windows has
    /// no legal filename containing a quote, so a path holding one did
    /// not come from the filesystem — and left alone it would close this
    /// argument early and leave the remainder of itself to be read as
    /// further switches. Refusing is right: there is no file it could
    /// have meant.
    /// </para>
    /// </remarks>
    internal static string Quoted(string path)
    {
        if (path is null) throw new ArgumentNullException(nameof(path));

        if (path.Contains('"'))
            throw new ArgumentException(
                "A file path cannot contain a quotation mark.", nameof(path));

        return "\"" + path + "\"";
    }

    /// <summary>
    /// A fraction of a frame, at five decimals — a tenth of a pixel on a 4K
    /// width, where <see cref="Fmt"/>'s three would round to two whole pixels.
    /// </summary>
    private static string Frac(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

    /// <summary>
    /// Runs ffmpeg purely to read its log, returning everything it wrote to
    /// stderr. Unlike <see cref="RunAsync"/> a non-zero exit is not fatal —
    /// a detection pass that ends early still yields usable findings.
    /// </summary>
    private async Task<string> RunCaptureAsync(
        string arguments, double totalSeconds,
        IProgress<FFmpegProgressEventArgs>? progress, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var log = new StringBuilder();
        var tcs = new TaskCompletionSource<int>();

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (log) log.AppendLine(e.Data);

            if (progress == null || totalSeconds <= 0) return;
            var m = Regex.Match(e.Data, @"time=(\d+):(\d{2}):(\d{2}(?:\.\d+)?)");
            if (!m.Success) return;

            var done = int.Parse(m.Groups[1].Value) * 3600
                     + int.Parse(m.Groups[2].Value) * 60
                     + double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            progress.Report(new FFmpegProgressEventArgs
            {
                Message = $"Scanning {Bookmark.FormatTime(done)} of {Bookmark.FormatTime(totalSeconds)}",
                Current = (int)Math.Clamp(done / totalSeconds * 100, 0, 100),
                Total = 100
            });
        };

        process.Exited += (_, _) => tcs.TrySetResult(process.ExitCode);
        if (!process.Start()) return string.Empty;
        lock (_running)
        {
            _running.Add(process);
            if (_suspended) Hold(process, true);
        }

        try
        {
            process.BeginErrorReadLine();
            await using var reg = ct.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
                tcs.TrySetCanceled(ct);
            });
            await tcs.Task;
            try { process.WaitForExit(); } catch { }
        }
        finally
        {
            lock (_running) _running.Remove(process);
        }

        lock (log) return log.ToString();
    }

    /// <summary>Parses silencedetect's two-line start/end reporting.</summary>
    private static List<(double Start, double End)> ParseSilences(string log)
    {
        var gaps = new List<(double, double)>();
        double? open = null;

        foreach (Match m in Regex.Matches(log, @"silence_(start|end):\s*(-?[\d.]+)"))
        {
            var value = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (m.Groups[1].Value == "start") open = value;
            else if (open.HasValue) { gaps.Add((open.Value, value)); open = null; }
        }

        return gaps;
    }

    private static List<(double Start, double End)> ParsePairs(string log, string pattern)
        => Regex.Matches(log, pattern)
            .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                          double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)))
            .ToList();

    /// <summary>
    /// Inverts a list of gaps into the stretches between them — the content, as
    /// opposed to the joins.
    /// </summary>
    private static List<DetectedRange> Complement(List<(double Start, double End)> gaps, double duration)
    {
        var result = new List<DetectedRange>();
        var cursor = 0.0;

        foreach (var (start, end) in gaps.OrderBy(g => g.Start))
        {
            if (start > cursor) result.Add(new DetectedRange(cursor, Math.Min(start, duration > 0 ? duration : start)));
            cursor = Math.Max(cursor, end);
        }

        if (duration > cursor) result.Add(new DetectedRange(cursor, duration));
        return result;
    }

    /// <summary>Turns scene-cut timestamps into the spans between them.</summary>
    private static List<DetectedRange> FromCutPoints(string log, double duration)
    {
        var cuts = Regex.Matches(log, @"pts_time:([\d.]+)")
            .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .Distinct()
            .OrderBy(t => t)
            .ToList();

        var result = new List<DetectedRange>();
        var cursor = 0.0;
        foreach (var cut in cuts)
        {
            if (cut > cursor) result.Add(new DetectedRange(cursor, cut));
            cursor = cut;
        }
        if (duration > cursor) result.Add(new DetectedRange(cursor, duration));
        return result;
    }

    /// <summary>
    /// Writes the video unchanged, with the bookmarks attached as chapters.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The alternative to cutting: one file that a player can navigate, rather
    /// than N files on disk. The bookmarks are already timestamp pairs, so
    /// nothing about the model changes — only what is done with it.
    /// </para>
    /// <para>
    /// The video and audio are stream-copied, so this is quick and lossless
    /// regardless of the cut-accuracy setting; only the metadata is rewritten.
    /// MKV and MP4 both carry chapters, though some players read MKV's more
    /// reliably.
    /// </para>
    /// </remarks>
    public async Task ExportChaptersAsync(
        string inputPath, string outputPath, IList<Bookmark> bookmarks,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        // In time order, not list order. A bookmark set from the player is
        // appended and only sorted when the file is written, so the list can hold
        // them out of sequence — and chapter metadata has to ascend.
        var usable = bookmarks.Where(b => b.IsValid).OrderBy(b => b.StartSeconds).ToList();
        if (usable.Count == 0) throw new ArgumentException("No complete bookmarks to write as chapters");

        var metaPath = Path.Combine(Path.GetTempPath(), "mpc-chapters-" + Guid.NewGuid().ToString("N")[..8] + ".txt");

        try
        {
            var sb = new StringBuilder();
            sb.AppendLine(";FFMETADATA1");

            int number = 1;
            foreach (var b in usable)
            {
                // Milliseconds, which is what TIMEBASE declares below.
                var startMs = (long)Math.Round(b.StartSeconds * 1000);
                var endMs = (long)Math.Round(b.EndSeconds * 1000);
                if (endMs <= startMs) continue;

                sb.AppendLine("[CHAPTER]");
                sb.AppendLine("TIMEBASE=1/1000");
                sb.AppendLine($"START={startMs}");
                sb.AppendLine($"END={endMs}");

                // The clip's own name when it has one. Falls back to the number
                // and start time, which is all that was available before names
                // existed and is still what an unnamed list produces — with
                // "use chapter names" off, every clip is unnamed by design.
                sb.AppendLine(b.HasLabel
                    ? $"title={b.Label}"
                    : $"title=Chapter {number} ({Bookmark.FormatTime(b.StartSeconds)})");
                number++;
            }

            await File.WriteAllTextAsync(metaPath, sb.ToString(), new UTF8Encoding(false), ct);

            progress?.Report(new FFmpegProgressEventArgs { Message = $"Writing {number - 1} chapters…" });

            var args = $"-hide_banner -y {OpenVideoKeepingTimestamps(inputPath)}-i {Quoted(inputPath)} -i {Quoted(metaPath)} " +
                       $"-map_metadata 1 -map_chapters 1 -c copy {Quoted(outputPath)}";
            await RunAsync(args, progress, ct);
        }
        finally
        {
            try { File.Delete(metaPath); } catch { /* temp file */ }
        }
    }

    /// <summary>
    /// Grabs a single frame at <paramref name="seconds"/> as PNG bytes, scaled
    /// to <paramref name="height"/> pixels tall. Returns <c>null</c> if the
    /// frame could not be read.
    /// </summary>
    /// <param name="height">
    /// Pixels tall, or zero or less for the frame at its own size. Saving a
    /// still wants the whole frame; the panel's thumbnails want 76 pixels of
    /// it, and asking for that is what the default is for.
    /// </param>
    /// <remarks>
    /// <para>
    /// Piped out of ffmpeg's stdout rather than written to a file: a thumbnail
    /// is a throwaway, and a portable app that scatters temp images beside
    /// itself — or leaves them behind when it is killed — is worse than one
    /// that keeps them in memory for as long as they are on screen.
    /// </para>
    /// <para>
    /// <c>-ss</c> before <c>-i</c> so ffmpeg seeks rather than decoding from
    /// the start; because the frame is then re-encoded to PNG it still lands on
    /// the exact timestamp, unlike a stream copy.
    /// </para>
    /// </remarks>
    /// <param name="orientLike">
    /// A cut whose flip and rotation the frame should be given, so the picture
    /// is the one that cut will produce rather than the one in the file. Null
    /// for the frame as it sits.
    /// </param>
    /// <param name="snapToFrame">
    /// Take the frame the time falls <em>inside</em> rather than the next one
    /// to begin. Costs one ffprobe, so it is for the single frame somebody
    /// asked for by eye rather than for a wall of thumbnails.
    /// </param>
    public async Task<byte[]?> ExtractFrameAsync(
        string videoPath, double seconds, int height = 76,
        Bookmark? orientLike = null, CancellationToken ct = default,
        bool snapToFrame = false)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath)) return null;
        if (seconds < 0) seconds = 0;

        // Only the two that move the picture about. Speed, fades and crop are
        // deliberately left off: this frame is what a crop is drawn on, and a
        // frame that arrived already cropped could not be uncropped by drawing
        // a bigger box on it.
        var filters = new List<string>();
        if (orientLike is { IsFlipped: true }) filters.Add("vflip");
        if (orientLike is { Rotation: not Rotation.None })
            filters.Add(orientLike.Rotation switch
            {
                Rotation.Clockwise => "transpose=1",
                Rotation.Counterclockwise => "transpose=2",
                _ => "transpose=1,transpose=1"
            });

        if (height > 0) filters.Add($"scale=-2:{height}");

        if (snapToFrame)
            seconds = await FrameStartAtAsync(videoPath, seconds, ct).ConfigureAwait(false);

        // Six decimals, and rounded down. Three was a millisecond, which is
        // coarser than a frame at any rate — and rounding to nearest could
        // round a time *up* past the frame it was asked for, which is the
        // same off-by-one this whole seek is trying to avoid.
        var timestamp = Math.Floor(seconds * 1_000_000) / 1_000_000;
        var stamp = timestamp.ToString("0.######", CultureInfo.InvariantCulture);
        var vf = filters.Count > 0 ? $"-vf \"{string.Join(",", filters)}\" " : string.Empty;
        var args = $"-hide_banner -loglevel error -ss {stamp} {OpenVideo(videoPath)}-i {Quoted(videoPath)} " +
                   $"-frames:v 1 {vf}-f image2pipe -c:v png -";

        return await PipePngAsync(args, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// What the stream calls its first instant. Zero for most files, and not
    /// zero for a capture that opens part-way into a timeline.
    /// </summary>
    private async Task<double> StreamStartTimeAsync(string videoPath, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = $"-v error {OpenVideoKeepingTimestamps(videoPath)}-select_streams v:0 -show_entries stream=start_time " +
                            $"-of default=noprint_wrappers=1:nokey=1 {Quoted(videoPath)}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p is null) return 0;

            var text = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);

            return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var at)
                   && at > 0
                ? at
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// The start of the frame that is on screen at <paramref name="seconds"/>.
    /// </summary>
    /// <remarks>
    /// <c>-ss T</c> hands back the first frame at or after T, and the player is
    /// showing the last frame at or before it. Those are the same frame only
    /// when T lands exactly on a frame boundary, which a position read off a
    /// running player almost never does — so a still came back one frame ahead
    /// of the picture it was taken from.
    ///
    /// The frame times are read from the file rather than worked out from the
    /// frame rate. There is no frame rate to work them out from: ffprobe's
    /// r_frame_rate is the lowest rate that can represent every timestamp
    /// exactly rather than the rate anything plays at, and a variable-rate file
    /// — a screen capture, a phone video — has no grid at all. Measured against
    /// one whose frames land on 0, .04, .08, .12, .20, .36, .44, .60, .80, a
    /// grid built on its claimed 25fps put the still at 1.160 for a position of
    /// 0.90: a quarter of a second into the future, from a fix meant to move it
    /// back by one frame.
    ///
    /// One ffprobe over a second or two either side, not a pass over the file:
    /// -read_intervals seeks in and reads a span, so the cost does not grow
    /// with the length of the video.
    ///
    /// Returns the time unchanged when nothing can be read, which is the old
    /// behaviour — a frame near the right one beats no frame at all.
    /// </remarks>
    public async Task<double> FrameStartAtAsync(string videoPath, double seconds, CancellationToken ct = default)
    {
        // Far enough back to contain the frame in progress even when frames are
        // sparse, and short enough that reading it is not noticeable.
        const double LookBehindSeconds = 2.0;
        const double LookAheadSeconds = 1.0;

        // The player counts from the start of playback; the file's timestamps
        // count from whatever the stream says it starts at, which is not
        // always zero — a capture can open at 10.000 and run up from there.
        // Comparing the two directly finds no frame at or before the moment
        // wanted and quietly gives up, so the offset is added going in and
        // taken off coming out.
        var origin = await StreamStartTimeAsync(videoPath, ct).ConfigureAwait(false);
        var wanted = seconds + origin;

        var from = Math.Max(0, wanted - LookBehindSeconds);

        // A generous margin past the moment wanted, because -read_intervals
        // stops reading well before the end it is given: asked for 0 to 0.8 of
        // a 25fps clip it returns nothing past 0.640, so a tight margin leaves
        // out the very frame being looked for and the one before it is taken
        // instead. Reading a little too far costs nothing — the extra frames
        // are past the moment wanted and ignored below.
        var to = wanted + LookAheadSeconds;

        var args = $"-v error {OpenVideoKeepingTimestamps(videoPath)}-select_streams v:0 " +
                   $"-read_intervals {from.ToString("0.###", CultureInfo.InvariantCulture)}" +
                   $"%{to.ToString("0.###", CultureInfo.InvariantCulture)} " +
                   $"-show_entries frame=best_effort_timestamp_time " +
                   $"-of csv=p=0 {Quoted(videoPath)}";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p is null) return seconds;

            var output = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            if (p.ExitCode != 0) return seconds;

            // The first frame to begin at or after the moment asked for.
            //
            // Which is what a plain seek already does, and the reason this
            // does it too is the filename: the name has to say which frame
            // was saved, and that means knowing its time rather than the
            // position that led to it.
            //
            // The rule was arrived at by measurement, having been wrong twice.
            // The clock MPC-HC reports is not the clock it draws from: paused,
            // it has already presented a frame while its position still reads
            // short of that frame's own time — by 12ms on one file, 41ms on
            // another, and never by more than the gap between two frames.
            // After a seek there is no lag at all; asked for 10.000 it answers
            // exactly 10.000.
            //
            // So the displayed frame is always the next one to begin at or
            // after the reported position, and never the last one to have
            // begun before it. Taking the last gave a frame behind the picture
            // whenever the clock lagged; taking the nearest did too, whenever
            // it lagged by more than half a frame, which 41ms of a 50ms frame
            // does.
            var best = double.NaN;

            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                // csv=p=0 still writes a trailing comma for a single field.
                var text = line.Trim().TrimEnd(',');

                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var at))
                    continue;

                // The epsilon is for a position already sitting on a frame,
                // carrying a rounding error from its trip through the player
                // and the web interface. Without it a timestamp a millionth of
                // a second light would skip to the frame after the one shown.
                if (at >= wanted - 1e-6 && (double.IsNaN(best) || at < best))
                    best = at;
            }

            // Past the last frame — the end of the file. The final frame is
            // the one on screen there, and it is better than giving up.
            if (double.IsNaN(best))
            {
                foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var text = line.Trim().TrimEnd(',');

                    if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var at) &&
                        (double.IsNaN(best) || at > best))
                        best = at;
                }
            }

            return double.IsNaN(best) ? seconds : Math.Max(0, best - origin);
        }
        catch
        {
            return seconds;
        }
    }

    /// <summary>
    /// Takes a frame every <paramref name="everySeconds"/> through a video and
    /// writes them out — one picture each, or laid out on sheets.
    /// </summary>
    /// <param name="pattern">
    /// The output path with a printf counter in it, e.g.
    /// <c>C:\clips\holiday-thumb-%03d.png</c>. ffmpeg fills the counter in, so
    /// the number of files does not have to be known in advance.
    /// </param>
    /// <param name="everySeconds">How far apart the frames are taken.</param>
    /// <param name="width">
    /// Pixels wide per thumbnail; the height follows the aspect ratio.
    /// </param>
    /// <param name="columns">
    /// Thumbnails across a sheet, or zero for one picture per frame.
    /// </param>
    /// <param name="rows">Thumbnails down a sheet. Ignored when not tiling.</param>
    /// <remarks>
    /// <c>fps=1/N</c> rather than a seek per frame: one decode pass produces
    /// every thumbnail, where N separate seeks would re-open the file N times
    /// and take far longer on a long video.
    ///
    /// The sheet is <c>tile</c>, which fills a grid and starts another picture
    /// when it runs out of cells — so a video long enough to overflow one sheet
    /// writes a second rather than losing the rest. That is also why the
    /// counter belongs in the pattern either way.
    ///
    /// <c>-fps_mode passthrough</c> because the <c>fps</c> filter has already
    /// decided which frames there are; letting the encoder resample them again
    /// is how a run ends up with duplicates of the same picture.
    ///
    /// The second output goes nowhere, and exists so the run has progress to
    /// report. ffmpeg's <c>time=</c> is the position of the last packet it
    /// wrote, and this writes one picture per interval — or per sheet, which on
    /// a tiled run is once at the very end. So a quarter of an hour of video
    /// reported <c>time=N/A</c> throughout and the panel sat at 0% until it was
    /// finished. The null muxer takes the decoded frames at their own rate, so
    /// <c>time=</c> tracks how far through the file the decoder is, which is
    /// what the bar is meant to be showing. It encodes nothing and costs
    /// nothing measurable.
    /// </remarks>
    public async Task SaveThumbnailsAsync(string inputPath, string pattern,
        double everySeconds, int width, int columns, int rows,
        IProgress<FFmpegProgressEventArgs>? progress = null, CancellationToken ct = default)
    {
        if (everySeconds <= 0) throw new ArgumentOutOfRangeException(nameof(everySeconds));

        // The reciprocal as a fraction, not a decimal: "every 7 seconds" is
        // 1/7, and 0.142857 is the same thing rounded.
        var rate = $"1/{everySeconds.ToString("0.###", CultureInfo.InvariantCulture)}";

        var vf = new List<string> { $"fps={rate}" };
        if (width > 0) vf.Add($"scale={width}:-2:flags=lanczos");
        if (columns > 0 && rows > 0) vf.Add($"tile={columns}x{rows}");

        var args = $"-hide_banner -y {OpenVideo(inputPath)}-i {Quoted(inputPath)} " +
                   $"-an -vf \"{string.Join(",", vf)}\" -fps_mode passthrough " +
                   $"{Quoted(pattern)} " +
                   $"-map 0:v:0 -c:v wrapped_avframe -f null -";

        await RunAsync(args, progress, ct, await GetDurationAsync(inputPath));
    }

    /// <summary>
    /// Draws the whole audio track as a single waveform image, as PNG bytes.
    /// </summary>
    /// <param name="videoPath">The video to read the audio from.</param>
    /// <param name="width">
    /// Pixels wide. Rendered well past the width of the bar it is drawn in, so
    /// the picture survives the window being widened without being generated
    /// again.
    /// </param>
    /// <remarks>
    /// Mid grey by default rather than a theme color, because the color is
    /// baked into the pixels — taking it from the palette would mean decoding
    /// the audio again every time the theme changed. A direct choice is a
    /// different trade: it only changes when asked to, so paying for one
    /// re-render then is the whole cost, not a recurring one paid on every
    /// theme switch.
    ///
    /// Mixed to mono at 8 kHz, which a picture this narrow cannot tell from
    /// the original. ffmpeg only streams the samples; the picture is drawn
    /// here from their peaks. Its own <c>showwavespic</c> held every sample
    /// until the file ended, which on a three-hour 5.1 track was 6.8 GB.
    ///
    /// <c>agate</c> ahead of the picture, so a scale curve can be applied
    /// safely afterward. Applying <c>scale=sqrt</c> directly used to push
    /// ordinary room tone up alongside real content, since sqrt(x) exceeds x
    /// everywhere between 0 and 1 whether that x was ever meant to be seen or
    /// not — the whole track drew as one continuous band with nothing to
    /// tell a pause from a word. Gating first removes what is actually quiet,
    /// so sqrt(0) is still 0 and pauses stay pauses; what it is now free to
    /// do is lift ordinary speech off the baseline without that lift also
    /// reviving the noise floor, so a laugh or a shout is not the only thing
    /// tall enough to read. Drawing peaks keeps that content's own
    /// jagged detail instead of averaging it smooth.
    ///
    /// Decoding the audio is most of the wait, and one ffmpeg does it on about
    /// one core, so a long video is split into stretches drawn at once and
    /// joined. On a three-hour file and twelve cores, eight pieces took 3
    /// seconds where one took 14.
    ///
    /// This decodes the entire audio track, so it is slow on a long file and
    /// belongs off the UI thread and behind a cache. It is also why it went away
    /// in 5.1: nothing was drawing the result.
    /// </remarks>
    public async Task<byte[]?> RenderWaveformAsync(
        string videoPath, string color = "#8C8C8C", int width = 1600, int height = 60, CancellationToken ct = default,
        int? pieces = null)
    {
        if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath)) return null;

        var duration = await GetDurationAsync(videoPath).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        var count = pieces ?? (duration >= WaveformSplitSeconds ? Math.Clamp(Environment.ProcessorCount, 1, 8) : 1);
        if (duration <= 0) count = 1;

        var slice = duration / count;

        string Args(int piece)
        {
            // A piece is padded out to its full length, so that audio ending
            // early does not pull the pieces after it out of place.
            var seek = count == 1 ? "" : string.Create(CultureInfo.InvariantCulture,
                $"-ss {piece * slice:F3} -t {slice:F3} ");
            var pad = count == 1 ? "" : string.Create(CultureInfo.InvariantCulture,
                $"apad=whole_dur={slice:F3},");

            return $"-hide_banner -loglevel error -nostats {OpenVideo(videoPath)}{seek}-vn -i {Quoted(videoPath)} " +
                   $"-map 0:a:0 -af \"aformat=channel_layouts=mono,aresample=8000,{pad}" +
                   $"agate=threshold=0.005:ratio=2.5:range=0.1:attack=5:release=300:detection=peak\" " +
                   $"-f s16le -c:a pcm_s16le -";
        }

        var parts = await Task.WhenAll(Enumerable.Range(0, count).Select(i => ReadPeaksAsync(Args(i), ct)))
            .ConfigureAwait(false);

        // No audio at all, or a piece that failed: no picture is better than
        // one with a hole in it that reads as silence.
        if (parts.Any(p => p is null)) return null;

        var peaks = parts.SelectMany(p => p!).ToArray();
        return peaks.Length == 0 ? null : DrawWaveform(peaks, color, width, height);
    }

    /// <summary>
    /// Videos at least this long have their waveform read in pieces.
    /// </summary>
    private const double WaveformSplitSeconds = 600;

    /// <summary>Samples behind each kept peak: a hundredth of a second.</summary>
    private const int SamplesPerPeak = 80;

    /// <summary>
    /// Runs ffmpeg and keeps only the loudest sample of each short block of the
    /// mono 16-bit audio it writes out. Null if it failed or wrote nothing.
    /// </summary>
    private async Task<List<ushort>?> ReadPeaksAsync(string args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(_ffmpegPath, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            try
            {
                var errors = process.StandardError.ReadToEndAsync(ct);
                var output = process.StandardOutput.BaseStream;

                var peaks = new List<ushort>();
                var buffer = new byte[64 * 1024];
                int held = 0, samples = 0, peak = 0, read;

                while ((read = await output.ReadAsync(buffer.AsMemory(held), ct).ConfigureAwait(false)) > 0)
                {
                    read += held;
                    for (var i = 0; i + 1 < read; i += 2)
                    {
                        peak = Math.Max(peak, Math.Abs((int)(short)(buffer[i] | buffer[i + 1] << 8)));
                        if (++samples < SamplesPerPeak) continue;

                        peaks.Add((ushort)peak);
                        samples = peak = 0;
                    }

                    // A read can end half-way through a sample.
                    held = read % 2;
                    if (held == 1) buffer[0] = buffer[read - 1];
                }

                if (samples > 0) peaks.Add((ushort)peak);

                await errors.ConfigureAwait(false);
                await process.WaitForExitAsync(ct).ConfigureAwait(false);

                return process.ExitCode == 0 && peaks.Count > 0 ? peaks : null;
            }
            finally
            {
                EndProcess(process);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    /// <summary>
    /// A PNG of the peaks, spread evenly across the width: one centred bar a
    /// column, its height the square root of the loudest sample in it.
    /// </summary>
    private static byte[] DrawWaveform(ushort[] peaks, string color, int width, int height)
    {
        var rgb = Convert.ToInt32(ToFfmpegColor(color)[2..], 16);
        var pixels = new byte[width * 4 * height];

        for (var x = 0; x < width; x++)
        {
            var from = (int)((long)x * peaks.Length / width);
            var to = Math.Max(from + 1, (int)((long)(x + 1) * peaks.Length / width));

            var peak = 0;
            for (var i = from; i < to; i++) peak = Math.Max(peak, peaks[i]);

            var bar = (int)Math.Round(Math.Sqrt(Math.Min(1.0, peak / 32767.0)) * height);
            for (var y = (height - bar) / 2; y < (height - bar) / 2 + bar; y++)
            {
                var at = (y * width + x) * 4;
                pixels[at] = (byte)rgb;
                pixels[at + 1] = (byte)(rgb >> 8);
                pixels[at + 2] = (byte)(rgb >> 16);
                pixels[at + 3] = 255;
            }
        }

        var picture = System.Windows.Media.Imaging.BitmapSource.Create(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));

        using var png = new MemoryStream();
        encoder.Save(png);
        return png.ToArray();
    }

    /// <summary>
    /// "#RRGGBB" to "0xRRGGBB".
    /// Falls back to the usual mid grey for anything that is not exactly
    /// that shape — this reaches the command line, so a value that merely
    /// looks close is not safe to trust.
    /// </summary>
    private static string ToFfmpegColor(string hex) =>
        Regex.IsMatch(hex, "^#[0-9A-Fa-f]{6}$") ? "0x" + hex[1..] : "0x8C8C8C";

    /// <summary>
    /// Runs ffmpeg and returns what it wrote to stdout, or null if it wrote
    /// nothing usable.
    /// </summary>
    /// <remarks>
    /// Used by the frame grab: it pipes a single PNG out rather than writing a
    /// file, because it is a throwaway and a portable
    /// app should not scatter images beside itself — or leave them behind when
    /// it is killed.
    /// </remarks>
    private async Task<byte[]?> PipePngAsync(string args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(_ffmpegPath, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            // Disposing a Process closes a handle; it does not end the program.
            // Every path out of here that is not a clean exit — a cancellation,
            // the timeout below, a decode failure — has to end ffmpeg by hand,
            // or it sits forever blocked on a pipe nobody is draining and keeps
            // the source video open. Renders are cancelled constantly as the
            // selection moves down the list, so the strays accumulate.
            try
            {
                using var buffer = new MemoryStream();
                // Both pipes drained together — leaving stderr unread deadlocks the
                // moment ffmpeg says anything longer than the pipe buffer.
                var copy = process.StandardOutput.BaseStream.CopyToAsync(buffer, ct);
                var errors = process.StandardError.ReadToEndAsync(ct);
                await Task.WhenAll(copy, errors).ConfigureAwait(false);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);

                if (process.ExitCode != 0 || buffer.Length == 0) return null;
                return buffer.ToArray();
            }
            finally
            {
                EndProcess(process);
            }
        }
        catch (OperationCanceledException)
        {
            // Deliberately not folded into the catch below. "You canceled me"
            // and "this frame cannot be read" are different answers, and a
            // caller that caches results must not record the first as the
            // second — see ThumbnailService.GetAsync.
            throw;
        }
        catch
        {
            // A thumbnail is a nicety. Failing to make one
            // must never surface as an error, let alone interrupt an edit — and a
            // file with no audio at all reaches this path, which is an ordinary
            // thing for a file to be rather than a fault.
            return null;
        }
    }

    /// <summary>
    /// Above this, a reported frame rate is treated as a measurement artefact
    /// rather than a rate anything was shot at.
    /// </summary>
    /// <remarks>
    /// 240 covers every real high-speed mode a consumer camera offers. The
    /// point is not to reject 300fps footage on principle — it is that
    /// <c>r_frame_rate</c> is the lowest rate that can express a stream's
    /// timestamps exactly, so a single irregular gap makes it report a number
    /// with no relation to playback. Encoding cost scales with it directly.
    /// </remarks>
    /// <summary>
    /// How this program opens a video the user chose: the one place that
    /// knows, so a flag can never be added to some of the calls and not the
    /// others.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>-ignore_editlist</c> reads the file the way the player does. An MP4
    /// can carry an edit list — a note saying which part of the media is the
    /// presentation and where its clock starts. ffmpeg honours it, MPC-HC does
    /// not, and this program sits between them: every time it works with comes
    /// from the player and every time it hands out goes to ffmpeg. On a clip
    /// whose edit list began 7.5 seconds in, ffmpeg called the file 173.15
    /// seconds long while the player called it 181.4, and a frame saved at the
    /// one-second mark came from the eighth.
    /// </para>
    /// <para>
    /// <c>-fflags +igndts</c> ignores the container's decode timestamps and
    /// works from the presentation ones, which is what keeps a file with a
    /// broken or non-monotonic decode clock from failing outright.
    /// </para>
    /// <para>
    /// <c>-ignore_editlist</c> is added only for MP4-family inputs, because
    /// it belongs to that demuxer alone. It was once applied to everything,
    /// on the belief that the other demuxers accept and ignore what they do
    /// not recognise. They do not: ffmpeg rejects an option its demuxer has
    /// not declared and refuses to open the input at all —
    ///
    ///     Option ignore_editlist not found.
    ///     Error opening input file …
    ///
    /// — so every operation on a .mkv, .avi, .webm or .wmv failed outright.
    /// ffprobe is laxer and accepted it, which is why reading a duration
    /// went on working and hid the fault.
    /// </para>
    /// </remarks>
    private static string OpenVideo(string path) =>
        IsMp4Family(path) ? "-fflags +igndts -ignore_editlist 1 " : "-fflags +igndts ";

    /// <summary>
    /// The same, less the timestamp flag, for the paths that copy a stream
    /// rather than encode one.
    /// </summary>
    /// <remarks>
    /// Measured: adding <c>+igndts</c> to a stream copy produces a different
    /// file, because ffmpeg then regenerates the decode timestamps it was
    /// about to copy. On a well-formed source that is a change for no reason,
    /// and these paths exist to pass a stream through untouched.
    ///
    /// Whether the copying paths <em>should</em> carry it is a real question —
    /// a file with a broken decode clock is exactly where a copy falls over —
    /// but it is a question about output, not about reading, and wants its own
    /// evidence rather than being folded in here.
    /// </remarks>
    private static string OpenVideoKeepingTimestamps(string path) =>
        IsMp4Family(path) ? "-ignore_editlist 1 " : "";

    /// <summary>
    /// Whether a path is one the MP4 demuxer handles, and therefore one that
    /// can carry an edit list.
    /// </summary>
    /// <remarks>
    /// By extension rather than by probing the container. The flag is being
    /// chosen for a command line that has not run yet, and a file whose name
    /// lies about its contents loses only the edit-list correction — it does
    /// not fail, which is what guessing the other way costs.
    /// </remarks>
    private static bool IsMp4Family(string path) =>
        Mp4Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Every extension the "mov,mp4,m4a,3gp,3g2,mj2" demuxer reads.</summary>
    private static readonly string[] Mp4Extensions =
        { ".mp4", ".m4v", ".mov", ".m4a", ".3gp", ".3g2", ".mj2", ".qt" };

    private const double MaxPlausibleFrameRate = 240.0;

    /// <summary>
    /// Pixel dimensions of the first video stream, or <c>(0, 0)</c> when they
    /// cannot be read.
    /// </summary>
    /// <remarks>
    /// Both values are forced even. H.264 with 4:2:0 chroma cannot encode an
    /// odd width or height, so an odd source used as the target size would fail
    /// every segment rather than the one file it came from.
    /// </remarks>
    public async Task<(int Width, int Height)> GetVideoSizeAsync(string filePath)
    {
        try
        {
            var args = "-v error -select_streams v:0 -show_entries stream=width,height " +
                       $"-of csv=p=0 {Quoted(filePath)}";
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return (0, 0);

            var outputTask = p.StandardOutput.ReadToEndAsync();
            var errorTask = p.StandardError.ReadToEndAsync();
            await Task.WhenAll(outputTask, errorTask);
            await p.WaitForExitAsync();

            if (p.ExitCode != 0) return (0, 0);

            var parts = outputTask.Result.Trim().Split(',');
            if (parts.Length < 2) return (0, 0);

            return int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
                   && int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)
                   && w > 0 && h > 0
                ? (w - (w % 2), h - (h % 2))
                : (0, 0);
        }
        catch
        {
            return (0, 0);
        }
    }

    /// <summary>
    /// One frame, reduced to a tiny square of greyscale pixels.
    /// </summary>
    /// <param name="seconds">Where to take it from.</param>
    /// <param name="size">Side of the square, in pixels.</param>
    /// <returns>
    /// <paramref name="size"/> squared bytes, one per pixel, row by row — or
    /// null if the frame could not be read.
    /// </returns>
    /// <remarks>
    /// <para>
    /// For comparing one video against another rather than for showing
    /// anybody: at eight pixels across there is nothing to look at, which is
    /// the point. What survives that reduction is the broad arrangement of
    /// light and dark, and that is what two encodes of the same footage have
    /// in common while two different shots do not.
    /// </para>
    /// <para>
    /// Raw pixels straight off the pipe rather than a PNG, so nothing has to
    /// decode an image to read them back. <c>-ss</c> goes before <c>-i</c>,
    /// which seeks by keyframe without decoding everything up to that point —
    /// landing a frame or two off is irrelevant here and being fast is not.
    /// </para>
    /// </remarks>
    public async Task<byte[]?> GreyThumbnailAsync(string filePath, double seconds, int size,
                                                  CancellationToken ct = default)
    {
        try
        {
            var at = seconds.ToString("0.###", CultureInfo.InvariantCulture);
            var args = $"-hide_banner -loglevel error -ss {at} {OpenVideo(filePath)}-i {Quoted(filePath)} " +
                       $"-frames:v 1 -vf \"scale={size}:{size},format=gray\" " +
                       $"-f rawvideo -pix_fmt gray -";

            var psi = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return null;

            using var buffer = new MemoryStream();
            var copying = p.StandardOutput.BaseStream.CopyToAsync(buffer, ct);

            // Drained, or a file whose errors fill the pipe would deadlock
            // against a process that cannot exit until someone reads them.
            var errors = p.StandardError.ReadToEndAsync(ct);

            await Task.WhenAll(copying, errors);
            await p.WaitForExitAsync(ct);

            var pixels = buffer.ToArray();
            return pixels.Length >= size * size ? pixels : null;
        }
        catch (Exception ex)
        {
            Helpers.Diagnostics.Swallowed("FFmpeg.GreyThumbnail", ex);
            return null;
        }
    }

    public async Task<double> GetDurationAsync(string filePath)
    {
        // Never let a broken ffprobe crash the app with a system dialog.
        try
        {
            var args = $"-v error {OpenVideoKeepingTimestamps(filePath)}-show_entries format=duration " +
                       $"-of default=noprint_wrappers=1:nokey=1 {Quoted(filePath)}";
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return 0;

            var outputTask = p.StandardOutput.ReadToEndAsync();
            var errorTask = p.StandardError.ReadToEndAsync();
            await Task.WhenAll(outputTask, errorTask);
            await p.WaitForExitAsync();

            if (p.ExitCode != 0) return 0;

            return double.TryParse(outputTask.Result.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d
                : 0;
        }
        catch (Exception ex)
        {
            // Zero reads downstream as "unknown length", which is survivable
            // but changes what several things do — the progress estimate has
            // nothing to divide by, and a cut cannot be checked against the
            // end of the file. Worth a record even though it is not worth a
            // dialog.
            Diagnostics.Swallowed("FFmpegService.GetDurationAsync", ex);
            return 0;
        }
    }

    /// <summary>
    /// The video stream's nominal frame rate, as both the exact rational
    /// ffprobe reports and its decimal value. <c>("", 0)</c> when unreadable.
    /// </summary>
    /// <remarks>
    /// The rational is kept because the decimal cannot represent the broadcast
    /// rates: 30000/1001 is 29.97002997…, and handing ffmpeg a rounded "29.97"
    /// asks for a rate that no source actually has. Comparisons use the value;
    /// whatever is passed back to ffmpeg uses the text.
    /// </remarks>
    public async Task<(string Text, double Value)> GetFrameRateRationalAsync(string filePath)
    {
        try
        {
            var args = $"-v error -select_streams v:0 -show_entries stream=r_frame_rate " +
                       $"-of default=noprint_wrappers=1:nokey=1 {Quoted(filePath)}";
            var psi = new ProcessStartInfo
            {
                FileName = _ffprobePath,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p == null) return ("", 0);

            var outputTask = p.StandardOutput.ReadToEndAsync();
            var errorTask = p.StandardError.ReadToEndAsync();
            await Task.WhenAll(outputTask, errorTask);
            await p.WaitForExitAsync();

            if (p.ExitCode != 0) return ("", 0);

            var text = outputTask.Result.Trim();
            if (string.IsNullOrEmpty(text) || text == "0/0") return ("", 0);

            var slash = text.IndexOf('/');
            if (slash < 0)
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain) && plain > 0
                    ? (text, plain)
                    : ("", 0);

            return double.TryParse(text[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var num)
                   && double.TryParse(text[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var den)
                   && den > 0 && num > 0
                ? (text, num / den)
                : ("", 0);
        }
        catch
        {
            return ("", 0);
        }
    }
}
