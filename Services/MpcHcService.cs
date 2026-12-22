using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Integration with Media Player Classic - Home Cinema.
/// </summary>
public partial class MpcHcService
{
    private const string MpcClassName = "MediaPlayerClassicW";

    #region Win32

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo info);

    // Reuses the RECT already declared for the existing GetWindowRect import.
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public RECT Monitor;
        public RECT Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, StringBuilder lParam);

    // Cross-process SendMessage blocks until the TARGET process pumps the
    // message — MPC-HC can sit on it for seconds while decoding, seeking or
    // opening a file, and the caller has no way out. These timeout variants
    // bound the wait instead. SMTO_ABORTIFHUNG returns immediately if the
    // target is already known-hung.
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam,
        IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam,
        StringBuilder lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    private const uint SMTO_ABORTIFHUNG = 0x0002;

    /// <summary>Milliseconds to wait on any single cross-process send.</summary>
    private const uint SendTimeoutMs = 40;

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    private const uint WM_COMMAND = 0x0111;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint SB_GETTEXTLENGTHW = 0x040C;
    private const uint SB_GETTEXTW = 0x040D;
    private const uint SB_GETPARTS = 0x0406;

    // Trackbar class name used to identify MPC-HC's seek bar.
    private const string TrackbarClass = "msctls_trackbar32";

    // Verified against a running player rather than taken from a table: each
    // was sent to MPC-HC's web interface and the resulting state read back.
    //
    //   887  Playing -> Playing      explicit play, idempotent
    //   888  Playing -> Paused       explicit pause
    //   889  Playing -> Paused -> Playing   toggle
    //   890  anything -> Stopped     stop, and the position goes back to 0
    //
    // These were each one too high. CMD_PLAY was 889, the toggle, which is why
    // a playback loop that sent Play twice — on purpose, to cover a seek that
    // paused late — played the cut and then paused it. Pause was 890, so
    // pausing stopped the file and dropped the position; Stop was 891, which is
    // the frame-step.
    private const int CMD_PLAY = 887;
    private const int CMD_PAUSE = 888;
    private const int CMD_PLAYPAUSE = 889;
    private const int CMD_STOP = 890;

    /// <summary>
    /// <c>ID_FILE_CLOSEMEDIA</c> — closes the open file and leaves the player
    /// running.
    /// </summary>
    /// <remarks>
    /// Taken from MPC-HC's own <c>resource.h</c>, not from the several online
    /// command tables that give 804. 804 is <c>ID_FILE_CLOSE_AND_RESTORE</c>,
    /// which is a different action.
    ///
    /// Stop is not a substitute: MPC-HC keeps its handle on the file when
    /// stopped, so the file stays locked. Only closing the media releases it.
    /// </remarks>
    private const int CMD_CLOSE_FILE = 803;

    /// <summary>
    /// <c>ID_VIEW_FULLSCREEN</c> — toggles fullscreen. Only ever sent after
    /// checking that the player is fullscreen, so it only ever leaves it; sent
    /// blind it would put a windowed player into fullscreen instead.
    /// </summary>
    private const int CMD_VIEW_FULLSCREEN = 830;

    #endregion

    public bool IsRunning => FindMpcWindow() != IntPtr.Zero;

    public IntPtr FindMpcWindow() => FindWindow(MpcClassName, null);

    public string? GetWindowTitle()
    {
        var hwnd = FindMpcWindow();
        if (hwnd == IntPtr.Zero) return null;

        int len = GetWindowTextLength(hwnd);
        if (len <= 0) return string.Empty;

        var sb = new StringBuilder(len + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>
    /// The file MPC-HC currently has open, or null when nothing is open. May be
    /// a bare filename rather than a full path — see the caller in
    /// <c>MainViewModel.PollMpc</c>.
    /// </summary>
    /// <remarks>
    /// Two sources, in order. The Web Interface knows the full path outright
    /// and is asked first; the window title is the fallback for players with
    /// the interface switched off. See <see cref="GetWebFilePath"/> and
    /// <see cref="GetFilePathFromTitle"/>.
    /// </remarks>
    public string? GetCurrentFilePath() => GetWebFilePath() ?? GetFilePathFromTitle();

    /// <summary>
    /// The file the Web Interface last reported, or null when it has not
    /// answered recently. Never blocks: the HTTP read happens on a background
    /// task and this returns whatever the last one left behind.
    /// </summary>
    /// <remarks>
    /// The poll that calls this runs on the UI thread, so it cannot wait on a
    /// socket — a player that stops answering would freeze the window for the
    /// HTTP timeout on every tick.
    ///
    /// Preferred over the title because it is unambiguous: a real full path,
    /// with no player name to strip and no dependence on what the title bar is
    /// configured to show. The title cannot supply a path at all when MPC-HC's
    /// "Title bar text" is set to anything but "Show full path", and supplies
    /// nothing whatever when it is set to "Don't display" — which is the case
    /// the fallback cannot cover and this exists for.
    ///
    /// A stale answer is discarded rather than trusted: the interface going
    /// away mid-session has to fall back to the title, not pin the last file
    /// forever. The window is generous relative to the probe interval, so an
    /// occasional missed probe does not flap between the two sources.
    ///
    /// An empty answer — the interface up with nothing loaded — is not cached,
    /// so it reads here as "no recent answer" and defers to the title rather
    /// than overriding it. That keeps this strictly additive: it can identify a
    /// file the title could not, and never contradicts one the title found.
    /// </remarks>
    private string? GetWebFilePath()
    {
        BeginWebFileProbe();

        var snapshot = _webFile;
        if (snapshot is null) return null;

        return (DateTime.UtcNow - snapshot.AtUtc).TotalMilliseconds <= WebFileStaleMs
            ? snapshot.Path
            : null;
    }

    /// <summary>What the Web Interface last said was open, and when it said it.</summary>
    /// <remarks>
    /// One immutable object rather than a path field and a timestamp field, so
    /// the UI thread cannot read a path with the other one's timestamp. The
    /// reference assignment is atomic; <c>volatile</c> is what publishes it.
    /// </remarks>
    private sealed record WebFile(
        string Path,
        PlaybackState State,
        double PositionSeconds,
        double DurationSeconds,
        DateTime AtUtc);

    private volatile WebFile? _webFile;

    /// <summary>Whether the player is running, paused or stopped.</summary>
    public enum PlaybackState
    {
        /// <summary>Not answering, or answering something unrecognised.</summary>
        Unknown,
        Stopped,
        Paused,
        Playing
    }

    /// <summary>
    /// What the player is doing, or <see cref="PlaybackState.Unknown"/> when
    /// there is no recent answer.
    /// </summary>
    /// <remarks>
    /// Read from the same <c>variables.html</c> fetch that identifies the open
    /// file, so asking costs nothing beyond the request already being made once
    /// a second. There is no window-message fallback: the status bar names the
    /// state in words that change with the player's language, while this field
    /// is a number that does not.
    ///
    /// Unknown rather than a guess when the answer is stale. A caller drawing a
    /// play/pause button would otherwise claim the player is paused for the ten
    /// seconds of backoff that follow the Web Interface being switched off.
    ///
    /// The time it was observed comes back with it, because "what the player
    /// was doing" is only useful alongside "when". A caller that has just told
    /// the player to do something else needs to tell a reading from before its
    /// instruction from one that reflects it — an answer up to a second old is
    /// still inside the staleness window and will happily contradict a press
    /// that has already happened.
    /// </remarks>
    public (PlaybackState State, DateTime AtUtc) GetPlaybackState()
    {
        BeginWebFileProbe();

        var snapshot = _webFile;
        if (snapshot is null) return (PlaybackState.Unknown, DateTime.MinValue);

        return (DateTime.UtcNow - snapshot.AtUtc).TotalMilliseconds <= WebFileStaleMs
            ? (snapshot.State, snapshot.AtUtc)
            : (PlaybackState.Unknown, snapshot.AtUtc);
    }

    /// <summary>
    /// Drops the gap before the next probe, so the following poll tick asks the
    /// player again rather than reusing an answer from up to a second ago.
    /// </summary>
    /// <remarks>
    /// For use straight after telling the player to do something: it is the
    /// difference between the button confirming itself within a tick and
    /// waiting out the rest of the probe interval to do it.
    /// </remarks>
    public void InvalidatePlayerSnapshot()
    {
        Interlocked.Exchange(ref _webProbeNotBeforeTicks, 0);

        // And keep asking briskly for a while. A player that has only just
        // started is not listening yet — its HTTP server comes up a moment
        // after the process does — so the probe this unblocks will very likely
        // fail, and the ordinary ten-second backoff would then apply to a
        // player that is about to answer perfectly well.
        Interlocked.Exchange(ref _webProbeEagerUntilTicks,
                             DateTime.UtcNow.AddMilliseconds(WebProbeEagerWindowMs).Ticks);
    }

    /// <summary>A millisecond value from the Web Interface, as seconds.</summary>
    /// <remarks>
    /// Zero when the field is missing or unreadable, which the caller treats as
    /// "no answer" rather than as the start of the file — a player that really
    /// is at zero also reports a duration, and that is what is checked.
    /// </remarks>
    private static double ReadMilliseconds(string html, string id)
    {
        var match = Regex.Match(html, $@"id=""{id}""[^>]*>(\d+)<", RegexOptions.IgnoreCase);

        return match.Success && double.TryParse(match.Groups[1].Value,
                   NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms)
            ? ms / 1000.0
            : 0;
    }

    /// <summary>
    /// Position and length as the Web Interface last reported them, or null
    /// when there is no recent answer.
    /// </summary>
    /// <remarks>
    /// Milliseconds, where the status bar gives whole seconds. Null rather than
    /// zeroes so the caller can tell "the player is at the start" from "nobody
    /// answered" and fall through to reading the window instead.
    /// </remarks>
    /// <summary>
    /// Whether the last position came from the Web Interface, and so is good
    /// to the millisecond rather than to the second.
    /// </summary>
    /// <remarks>
    /// The two sources are not equally good. The Web Interface reports
    /// milliseconds; the status bar is read as text and says whole seconds, so
    /// a position taken from it can be most of a second away from where the
    /// player actually is. That makes no difference to a bookmark, whose times
    /// are whole seconds anyway — but it decides which frame a still comes
    /// from, and there are twenty-odd of those in a second.
    ///
    /// False until a position has been asked for, and false whenever the
    /// answer did not come from the Web Interface — including when no player
    /// answered at all.
    /// </remarks>
    public bool PositionIsPrecise { get; private set; }

    /// <summary>
    /// Asks the player where it is right now, rather than reading the cached
    /// answer the background probe left behind.
    /// </summary>
    /// <remarks>
    /// The ordinary path is deliberately cached: the probe runs about once a
    /// second and an answer is accepted for up to five, which is right for a
    /// position that is being redisplayed several times a second and wrong for
    /// one that is about to be acted on. Saving a frame while the video plays
    /// took whatever the last probe happened to have left — up to five seconds
    /// behind the picture, and on an unlucky tick exactly that.
    ///
    /// Short timeout, because this is on the path of a button press. Falls
    /// back to the cached reading, which is what it would have used anyway.
    /// </remarks>
    public async Task<(double Current, double Duration, bool Precise)> GetFreshPositionAsync(
        CancellationToken ct = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(600);

            var html = await _webHttp
                .GetStringAsync($"http://127.0.0.1:{WebInterfacePort}/variables.html", timeout.Token)
                .ConfigureAwait(false);

            var position = ReadMilliseconds(html, "position");
            var duration = ReadMilliseconds(html, "duration");

            if (duration > 0)
            {
                PositionIsPrecise = true;
                return (position, duration, true);
            }
        }
        catch
        {
            // Interface off, wrong port, or simply slow. Either way the cached
            // path below is the answer, and it says for itself how good it is.
        }

        var (current, length) = GetPlaybackPosition();
        return (current, length, PositionIsPrecise);
    }

    private (double Current, double Duration)? WebPlaybackPosition()
    {
        var snapshot = _webFile;
        if (snapshot is null || snapshot.DurationSeconds <= 0) return null;

        return (DateTime.UtcNow - snapshot.AtUtc).TotalMilliseconds <= WebFileStaleMs
            ? (snapshot.PositionSeconds, snapshot.DurationSeconds)
            : null;
    }

    /// <summary>Guards against a second probe starting while one is in flight.</summary>
    private int _webProbeRunning;

    /// <summary>Earliest tick the next probe may start. See <see cref="BeginWebFileProbe"/>.</summary>
    private long _webProbeNotBeforeTicks;

    /// <summary>Gap between probes while the interface is answering.</summary>
    private const int WebProbeIntervalMs = 1000;

    /// <summary>
    /// Gap after a failed probe. Long, because the overwhelming reason for
    /// failure is the Web Interface being switched off, and that does not
    /// change between one poll tick and the next — retrying at the poll's own
    /// rate would be a connection attempt several times a second, forever.
    /// </summary>
    private const int WebProbeBackoffMs = 10_000;

    /// <summary>How old an answer may be and still be used.</summary>
    private const int WebFileStaleMs = 5000;

    /// <summary>
    /// While this has not passed, a failed probe backs off by the ordinary
    /// interval rather than by <see cref="WebProbeBackoffMs"/>.
    /// </summary>
    private long _webProbeEagerUntilTicks;

    /// <summary>
    /// How long to keep retrying briskly after the player appears.
    /// </summary>
    /// <remarks>
    /// Long enough to cover MPC-HC starting up and opening its port, short
    /// enough that a player launched with the interface switched off settles
    /// back to the slow rate quickly. Nothing is lost either way: the cost of
    /// a refused connection on a local socket is negligible, it is the
    /// *forever* of retrying at the poll rate that the backoff exists to
    /// prevent.
    /// </remarks>
    private const int WebProbeEagerWindowMs = 20_000;

    /// <summary>
    /// Starts a background read of the Web Interface, unless one is already
    /// running or the last one was too recent.
    /// </summary>
    /// <remarks>
    /// Deliberately fire-and-forget. The caller is a poll tick that wants an
    /// answer now or not at all; this is what makes sure there is a recent one
    /// to have. Failure is silent by design — an interface that is off is the
    /// normal case, not an error, and the title fallback covers it.
    /// </remarks>
    private void BeginWebFileProbe()
    {
        if (DateTime.UtcNow.Ticks < Interlocked.Read(ref _webProbeNotBeforeTicks)) return;
        if (Interlocked.CompareExchange(ref _webProbeRunning, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            var answered = false;
            try
            {
                var html = await _webHttp
                    .GetStringAsync($"http://127.0.0.1:{WebInterfacePort}/variables.html")
                    .ConfigureAwait(false);

                // variables.html is a flat list of <p id="name">value</p>. Read
                // the element rather than the whole page so a change in the
                // order or in the surrounding markup does not matter.
                var match = Regex.Match(html, @"id=""filepath""[^>]*>([^<]*)<",
                                        RegexOptions.IgnoreCase);

                // HTML-encoded, so a path with "&" in it arrives as "&amp;".
                var path = match.Success
                    ? WebUtility.HtmlDecode(match.Groups[1].Value).Trim()
                    : string.Empty;

                // The same page carries what the player is doing, as a number:
                // 0 stopped, 1 paused, 2 playing. Taken here rather than in a
                // request of its own — this one is already being made.
                var stateMatch = Regex.Match(html, @"id=""state""[^>]*>(-?\d+)<",
                                             RegexOptions.IgnoreCase);

                var state = stateMatch.Success && int.TryParse(stateMatch.Groups[1].Value, out var raw)
                    ? raw switch
                    {
                        0 => PlaybackState.Stopped,
                        1 => PlaybackState.Paused,
                        2 => PlaybackState.Playing,
                        _ => PlaybackState.Unknown   // -1 is "no file"
                    }
                    : PlaybackState.Unknown;

                // And the clock, in milliseconds. The status bar counts in
                // whole seconds, so reading it back can only ever say "1" for a
                // player sitting anywhere from 1.00 to 1.99 — which is how a
                // seek to 2s came to be reported as 1s, the fraction having
                // been discarded by the player before this program saw it.
                var position = ReadMilliseconds(html, "position");
                var duration = ReadMilliseconds(html, "duration");

                if (path.Length > 0)
                {
                    _webFile = new WebFile(path, state, position, duration, DateTime.UtcNow);
                    answered = true;
                }
            }
            catch
            {
                // Interface off, wrong port, player shutting down mid-request.
                // All of them mean the same thing here: use the title instead.
            }
            finally
            {
                // Backoff is applied for "nothing loaded" as well as for a
                // failed request. Neither is worth asking about every second,
                // and the poll notices a file opening through the title in the
                // meantime.
                var eager = DateTime.UtcNow.Ticks < Interlocked.Read(ref _webProbeEagerUntilTicks);
                var wait = answered || eager ? WebProbeIntervalMs : WebProbeBackoffMs;

                Interlocked.Exchange(
                    ref _webProbeNotBeforeTicks,
                    DateTime.UtcNow.AddMilliseconds(wait).Ticks);

                Interlocked.Exchange(ref _webProbeRunning, 0);
            }
        });
    }

    /// <summary>
    /// The file named in MPC-HC's window title, or null when the title names
    /// none. May be a bare filename rather than a full path.
    /// </summary>
    /// <remarks>
    /// The title is "&lt;file&gt; - &lt;player&gt;", and the player half is not
    /// something to rely on. This used to require the literal "Media Player
    /// Classic", which is what the older builds say; MPC-HC 2.x brands itself
    /// "MPC-HC" and never matched, so the file was never identified and the
    /// poll cleared the session as soon as the load grace expired — a player
    /// that appeared to disconnect itself about eight seconds in.
    ///
    /// So the player half is not read at all. What is looked for is the file
    /// half: the longest leading run of the title that still looks like a file
    /// name. Working right to left over the " - " separators keeps filenames
    /// that contain one of their own ("Artist - Track.mp4 - MPC-HC").
    ///
    /// "Looks like a file" means an extension of one to five characters with a
    /// letter in it. The letter is what stops a version number in a title with
    /// no file open ("MPC-HC v2.8.1") from reading as an extension of ".1", and
    /// the whole check is what keeps "Media Player Classic" — the title with
    /// nothing loaded — from being returned as a filename.
    /// </remarks>
    private string? GetFilePathFromTitle() => FilePathFromTitle(GetWindowTitle());

    /// <summary>
    /// <see cref="GetFilePathFromTitle"/> for any player's title, not only the
    /// one <see cref="FindMpcWindow"/> settles on.
    /// </summary>
    private static string? FilePathFromTitle(string? rawTitle)
    {
        var title = rawTitle?.Trim();
        if (string.IsNullOrWhiteSpace(title)) return null;

        // A full path in the title (MPC-HC's "Show full path" option), with no
        // player name after it. Checked first so a path containing " - " is
        // never split.
        if (File.Exists(title)) return title;

        // Right to left, so the last separator is the one taken to be the join
        // between the file and the player name.
        for (var cut = title.LastIndexOf(" - ", StringComparison.Ordinal);
             cut > 0;
             cut = title.LastIndexOf(" - ", cut - 1, StringComparison.Ordinal))
        {
            var candidate = title[..cut].Trim();
            if (File.Exists(candidate)) return candidate;
            if (LooksLikeFileName(candidate)) return candidate;
        }

        // No separator at all: the whole title is the file, which is what the
        // "File name" title-bar setting produces.
        return LooksLikeFileName(title) ? title : null;
    }

    /// <summary>
    /// Whether a piece of window title reads as a file name rather than as a
    /// player name. See <see cref="GetCurrentFilePath"/>.
    /// </summary>
    private static bool LooksLikeFileName(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;

        var ext = Path.GetExtension(candidate);

        // Anchored, so "v2.8.1" fails on the trailing "1" rather than matching
        // some interior run: the extension has to be the whole of what follows
        // the last dot.
        return Regex.IsMatch(ext, @"^\.[A-Za-z0-9]{1,5}$")
               && ext.Any(char.IsLetter)
               && candidate.Length > ext.Length;
    }

    /// <summary>
    /// Tries multiple methods to get current position + duration.
    /// Returns (currentSeconds, durationSeconds). Either may be 0 if unavailable.
    /// </summary>
    /// <remarks>
    /// The Web Interface first, because it is the only source that reports a
    /// fraction of a second. The status bar counts in whole seconds, so a seek
    /// to 2s that settles at 1.96 — which is ordinary, a seek lands on the
    /// keyframe at or before what was asked for — reads back as a flat 1 and
    /// the bar disagrees with the status line that just said 2s. Nothing
    /// downstream can recover the fraction, because the player discarded it
    /// before printing.
    ///
    /// It costs nothing: the page is already being fetched once a second for
    /// the open file and the play state, and this reads two more fields of the
    /// same answer. The window-message route stays as the fallback for an
    /// interface that is switched off.
    /// </remarks>
    public (double CurrentSeconds, double DurationSeconds) GetPlaybackPosition()
    {
        BeginWebFileProbe();
        if (WebPlaybackPosition() is { } fromWeb)
        {
            PositionIsPrecise = true;
            return fromWeb;
        }

        PositionIsPrecise = false;

        var hwnd = FindMpcWindow();
        if (hwnd == IntPtr.Zero) return (0, 0);

        // Method 1: Status bar text
        var fromStatus = TryReadStatusBar(hwnd);
        if (fromStatus.Duration > 0 || fromStatus.Current > 0)
        {
            _statusBarWorks = true;
            return fromStatus;
        }

        // Method 2: Look for any child window text that looks like a time.
        // This walks every child window, so only fall back to it while the
        // status bar has never worked for this build of MPC-HC. Once the
        // status bar has answered even once, a miss just means the player is
        // momentarily busy — retrying via a full tree walk every 300ms would
        // burn CPU for nothing.
        if (!_statusBarWorks)
        {
            var fromChildren = TryReadAnyChildTime(hwnd);
            if (fromChildren.Duration > 0 || fromChildren.Current > 0)
                return fromChildren;
        }

        return (0, 0);
    }

    // The status bar handle is stable for the lifetime of MPC-HC's window, so
    // cache it per main-window handle instead of re-walking the child window
    // tree on every poll.
    private IntPtr _cachedStatusBarOwner = IntPtr.Zero;
    private IntPtr _cachedStatusBar = IntPtr.Zero;

    /// <summary>
    /// Set once the status bar has successfully reported a time, which means
    /// the expensive child-window-scan fallback is not needed on this system.
    /// </summary>
    private bool _statusBarWorks;

    private IntPtr FindStatusBar(IntPtr mainHwnd)
    {
        if (_cachedStatusBarOwner == mainHwnd &&
            _cachedStatusBar != IntPtr.Zero &&
            IsWindow(_cachedStatusBar))
        {
            return _cachedStatusBar;
        }

        IntPtr statusBar = IntPtr.Zero;
        EnumChildWindows(mainHwnd, (child, _) =>
        {
            var cls = new StringBuilder(256);
            GetClassName(child, cls, cls.Capacity);
            var className = cls.ToString();

            if (className.Contains("statusbar", StringComparison.OrdinalIgnoreCase) ||
                className == "msctls_statusbar32")
            {
                statusBar = child;
                return false; // stop enumeration
            }
            return true;
        }, IntPtr.Zero);

        _cachedStatusBarOwner = mainHwnd;
        _cachedStatusBar = statusBar;
        return statusBar;
    }

    private (double Current, double Duration) TryReadStatusBar(IntPtr mainHwnd)
    {
        var statusBar = FindStatusBar(mainHwnd);
        if (statusBar == IntPtr.Zero) return (0, 0);

        // Every read below is time-bounded. If MPC-HC is mid-seek or busy
        // decoding it simply won't answer in time — we bail and let the caller
        // keep the last known position rather than parking the calling thread
        // on a cross-process send. Parts are scanned in order and we stop as
        // soon as a "current / duration" pair parses, which in practice is the
        // first non-empty part, so the common case is two quick sends.
        var fullText = new StringBuilder();
        for (int part = 0; part < 8; part++)
        {
            if (SendMessageTimeout(statusBar, SB_GETTEXTLENGTHW, (IntPtr)part, IntPtr.Zero,
                    SMTO_ABORTIFHUNG, SendTimeoutMs, out var lengthResult) == IntPtr.Zero)
            {
                break; // timed out or target hung — give up this cycle
            }

            int length = (int)lengthResult;
            if (length <= 0) continue;

            var sb = new StringBuilder(length + 2);
            if (SendMessageTimeout(statusBar, SB_GETTEXTW, (IntPtr)part, sb,
                    SMTO_ABORTIFHUNG, SendTimeoutMs, out _) == IntPtr.Zero)
            {
                break;
            }

            fullText.Append(' ').Append(sb);

            var parsed = ParseTimePair(fullText.ToString());
            if (parsed.Duration > 0 || parsed.Current > 0) return parsed;
        }

        return ParseTimePair(fullText.ToString());
    }

    private (double Current, double Duration) TryReadAnyChildTime(IntPtr mainHwnd)
    {
        string? found = null;

        EnumChildWindows(mainHwnd, (child, _) =>
        {
            var sb = new StringBuilder(512);
            GetWindowText(child, sb, sb.Capacity);
            var text = sb.ToString();
            if (string.IsNullOrWhiteSpace(text)) return true;

            // Look for patterns like 00:01:23 / 00:45:00 or 1:23 / 45:00
            if (Regex.IsMatch(text, @"\d{1,2}:\d{2}(?::\d{2})?\s*/\s*\d{1,2}:\d{2}(?::\d{2})?"))
            {
                found = text;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return found != null ? ParseTimePair(found) : (0, 0);
    }

    private static (double Current, double Duration) ParseTimePair(string text)
    {
        // 00:01:23 / 00:45:12
        // 1:23 / 45:12
        // 00:01:23.45 / 00:45:12.00
        var m = Regex.Match(text,
            @"(\d{1,2}:\d{2}(?::\d{2})?(?:\.\d+)?)\s*/\s*(\d{1,2}:\d{2}(?::\d{2})?(?:\.\d+)?)");

        if (!m.Success) return (0, 0);

        return (ParseTimeString(m.Groups[1].Value), ParseTimeString(m.Groups[2].Value));
    }

    private static double ParseTimeString(string s)
    {
        try
        {
            var parts = s.Split(':');
            if (parts.Length == 3)
                return double.Parse(parts[0]) * 3600 + double.Parse(parts[1]) * 60 + double.Parse(parts[2]);
            if (parts.Length == 2)
                return double.Parse(parts[0]) * 60 + double.Parse(parts[1]);
            return double.Parse(parts[0]);
        }
        catch
        {
            return 0;
        }
    }

    public void BringToFront()
    {
        var hwnd = FindMpcWindow();
        if (hwnd == IntPtr.Zero) return;

        // Restore only a minimized player. SW_RESTORE on a maximized or
        // full-screen one would drop it back to its normal size.
        ShowWindow(hwnd, IsIconic(hwnd) ? 9 /* SW_RESTORE */ : 5 /* SW_SHOW */);

        // Windows only lets the foreground app hand the foreground on, and
        // quietly refuses otherwise. Joining the input of the thread that has
        // it makes the request count as coming from that thread.
        var foreground = GetForegroundWindow();
        var ourThread = GetCurrentThreadId();
        var fgThread = foreground == IntPtr.Zero ? 0u : GetWindowThreadProcessId(foreground, IntPtr.Zero);
        var attached = fgThread != 0 && fgThread != ourThread && AttachThreadInput(ourThread, fgThread, true);
        try
        {
            // Topmost and straight back again: lifts it above every window,
            // including ones that would otherwise stay over it, without
            // leaving it pinned on top afterwards.
            SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            SetWindowPos(hwnd, HwndNoTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(ourThread, fgThread, false);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndNoTopmost = new(-2);
    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpShowWindow = 0x0040;

    /// <summary>
    /// Launches the given video file in MPC-HC (or, if MPC-HC cannot be
    /// located, in the user's default video player via shell-execute).
    /// </summary>
    /// <remarks>
    /// <para>
    /// If MPC-HC is already running, this replaces the currently-loaded
    /// file in the existing instance (MPC-HC's default single-instance
    /// behavior). If MPC-HC is not running, a new instance is started.
    /// </para>
    /// <para>
    /// The lookup order for the MPC-HC executable is:
    /// </para>
    /// <list type="number">
    ///   <item>The <c>MPC-HC</c> / <c>MPC-BE</c> install directories under
    ///         <c>%ProgramFiles%</c> and <c>%ProgramFiles(x86)%</c>.</item>
    ///   <item>The K-Lite Codec Pack install directory (which ships
    ///         MPC-HC as its default player).</item>
    ///   <item>Fallback: shell-execute the video file itself, which
    ///         opens it in whatever the user has registered as the
    ///         default player for that extension.</item>
    /// </list>
    /// </remarks>
    /// <returns><c>true</c> if a launch was attempted, <c>false</c> if the
    /// path was missing or empty.</returns>
    public bool LaunchVideo(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        // 1) Try to locate mpc-hc.exe / mpc-hc64.exe / mpc-be.exe directly.
        var exe = FindExecutable();
        if (exe != null)
        {
            try
            {
                // ArgumentList rather than a quoted Arguments string: it
                // escapes each value by the rules the receiving program
                // actually parses, so a path can hold anything at all
                // without ending the argument early and having the rest
                // of itself read as further switches.
                var start = new ProcessStartInfo
                {
                    FileName = exe,
                    UseShellExecute = false
                };
                start.ArgumentList.Add(path);

                Process.Start(start);
                return true;
            }
            catch
            {
                // Fall through to shell-execute below.
            }
        }

        // 2) Fallback: shell-execute the file with its registered handler.
        //    For a user of "MPC-HC Video Editor" this is almost always
        //    MPC-HC itself, but this also gracefully handles users who
        //    have registered a different player as their default.
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
                Verb = "open"
            });
            return true;
        }
        catch
        {
            // 3) Last-ditch: ask explorer.exe to open it.
            try
            {
                Process.Start("explorer.exe", $"\"{path}\"");
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Opens several files at once, as one playlist in the player, starting
    /// on the first.
    /// </summary>
    /// <remarks>
    /// <para>
    /// MPC-HC takes any number of files on its command line and builds a
    /// playlist out of them. That is better than handing it a .pls, because
    /// what is passed here is a list the caller has already filtered — a
    /// playlist file carries its missing entries along with the rest, and
    /// the player has no way to know they were not wanted.
    /// </para>
    /// <para>
    /// Falls back to <see cref="LaunchVideo"/> with the first file when the
    /// command line would be too long to pass. Windows caps it at 32767
    /// characters, and a long enough playlist of long enough paths really
    /// does reach that — at which point a truncated command line is not a
    /// shorter playlist, it is a quoting error. The cap here is deliberately
    /// under the limit, since the executable's own path and the quoting are
    /// part of the same budget.
    /// </para>
    /// <para>
    /// No shell-execute fallback for the multi-file case: shell-execute
    /// opens one file, and silently playing the first of twenty would look
    /// like the other nineteen had been loaded. A caller that gets
    /// <c>false</c> can say so.
    /// </para>
    /// </remarks>
    /// <returns><c>true</c> if a launch was attempted.</returns>
    public bool LaunchVideos(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0) return false;
        if (paths.Count == 1) return LaunchVideo(paths[0]);

        var exe = FindExecutable();
        if (exe is null) return LaunchVideo(paths[0]);

        // Measured on the same quoting the launch uses, which is now the
        // runtime's rather than this method's — the limit is the command
        // line Windows will accept, so it has to be the string that will
        // actually be built.
        if (paths.Sum(p => p.Length + 3) + exe.Length + 8 > 32000) return LaunchVideo(paths[0]);

        try
        {
            // ArgumentList, so a path carrying a quote cannot close its
            // own argument and have the remainder read as switches. The
            // one caller only passes paths that File.Exists accepted, and
            // a Windows path cannot contain a quote — but that is the
            // caller's guarantee, not this method's.
            var start = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false
            };

            foreach (var path in paths) start.ArgumentList.Add(path);

            Process.Start(start);
            return true;
        }
        catch
        {
            return LaunchVideo(paths[0]);
        }
    }

    /// <summary>
    /// Reads the Web Interface settings out of the player's own configuration,
    /// or returns <c>null</c> when they cannot be found.
    /// </summary>
    /// <remarks>
    /// Lives here because locating the player is already this service's job,
    /// and a portable install's settings sit beside its executable.
    /// </remarks>
    public static MpcHcWebConfig? DetectWebInterface()
        => MpcHcConfig.Detect(FromRegistry() ?? FindMpcExecutable());

    /// <summary>
    /// The Web Interface configuration read at the last call to
    /// <see cref="DetectWebInterface"/> that the app acted on, so a failure
    /// message can say what the player is actually set to rather than guessing.
    /// </summary>
    public MpcHcWebConfig? LastDetectedWebConfig { get; set; }

    /// <summary>
    /// One line describing what the player's own settings say, for the Settings
    /// dialog.
    /// </summary>
    /// <remarks>
    /// Gives the Web Interface being switched off the same prominence as the
    /// port. A wrong port is the problem people expect; an interface that was
    /// never turned on is the one they actually have.
    /// </remarks>
    public static string DescribeWebInterface()
    {
        var config = DetectWebInterface();
        if (config is null)
            return "MPC-HC's settings could not be read — the port below will be used.";

        return config.Enabled
            ? $"MPC-HC is serving on port {config.Port} (read from {config.Source})."
            : $"MPC-HC's Web Interface is turned OFF. Its port is set to {config.Port}, but nothing " +
              "will answer until \"Listen on port\" is ticked in Options → Player → Web Interface.";
    }

    /// <summary>
    /// A player chosen by hand, which wins over everything found by looking.
    /// Blank or missing and it is ignored.
    /// </summary>
    /// <remarks>
    /// Set from the settings. The point of it is the install nothing can
    /// find — a portable copy on another drive, or a second build somebody
    /// wants used in place of the one in Program Files.
    /// </remarks>
    public string? ExePath { get; set; }

    /// <summary>
    /// Where MPC-HC is: the chosen path, then the registry, then the usual
    /// install folders. Null when none of the three finds it.
    /// </summary>
    public string? FindExecutable()
    {
        if (!string.IsNullOrWhiteSpace(ExePath) && File.Exists(ExePath)) return ExePath;

        return FromRegistry() ?? FindMpcExecutable();
    }

    /// <summary>
    /// The player's own record of where it is.
    /// </summary>
    /// <remarks>
    /// MPC-HC writes <c>ExePath</c> under its settings key the first time it
    /// runs, and an installed copy also leaves an App Paths entry. Between
    /// them they cover the portable copy and the install in a folder nobody
    /// would think to scan — which is everything the folder scan below
    /// cannot see.
    /// </remarks>
    private static string? FromRegistry()
    {
        var keys = new[]
        {
            (@"Software\MPC-HC\MPC-HC", "ExePath"),
            (@"Software\MPC-BE\MPC-BE", "ExePath"),
            (@"Software\Microsoft\Windows\CurrentVersion\App Paths\mpc-hc64.exe", ""),
            (@"Software\Microsoft\Windows\CurrentVersion\App Paths\mpc-hc.exe", ""),
            (@"Software\Microsoft\Windows\CurrentVersion\App Paths\mpc-be64.exe", ""),
            (@"Software\Microsoft\Windows\CurrentVersion\App Paths\mpc-be.exe", "")
        };

        foreach (var (path, value) in keys)
        {
            foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser,
                                         Microsoft.Win32.Registry.LocalMachine })
            {
                try
                {
                    using var key = root.OpenSubKey(path);
                    if (key?.GetValue(value) is not string found) continue;

                    found = found.Trim('"');
                    if (File.Exists(found)) return found;
                }
                catch
                {
                    // A key we cannot read is a key with nothing in it as far
                    // as this is concerned; the folder scan still runs.
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Starts the player with nothing loaded.
    /// </summary>
    /// <returns><c>false</c> when it could not be found or would not start.</returns>
    public bool LaunchPlayer()
    {
        var exe = FindExecutable();
        if (exe is null) return false;

        try
        {
            Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = false });
            return true;
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("MpcHc.LaunchPlayer", ex);
            return false;
        }
    }

    /// <summary>
    /// Looks in the common install locations for MPC-HC or MPC-BE.
    /// Returns the first executable found, or <c>null</c> if none match.
    /// </summary>
    private static string? FindMpcExecutable()
    {
        var programDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "K-Lite Codec Pack"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "K-Lite Codec Pack")
        };

        var exeNames = new[] { "mpc-hc64.exe", "mpc-hc.exe", "mpc-be64.exe", "mpc-be.exe" };

        foreach (var dir in programDirs)
        {
            if (string.IsNullOrEmpty(dir)) continue;

            // Direct install (e.g. C:\Program Files\MPC-HC\mpc-hc64.exe)
            foreach (var exe in exeNames)
            {
                var direct = Path.Combine(dir, "MPC-HC", exe);
                if (File.Exists(direct)) return direct;
                var directBe = Path.Combine(dir, "MPC-BE", exe);
                if (File.Exists(directBe)) return directBe;
            }

            // K-Lite Codec Pack layout: <KLiteRoot>\MPC-HC\mpc-hc64.exe
            if (dir.EndsWith("K-Lite Codec Pack", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var exe in exeNames)
                {
                    var klite = Path.Combine(dir, "MPC-HC", exe);
                    if (File.Exists(klite)) return klite;
                    var kliteBe = Path.Combine(dir, "MPC-BE", exe);
                    if (File.Exists(kliteBe)) return kliteBe;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Human-readable reason the most recent <see cref="SeekToAsync"/> call
    /// failed, or <c>null</c> if it succeeded (or hasn't been called yet).
    /// </summary>
    public string? LastSeekFailureReason { get; private set; }

    private static readonly HttpClient _webHttp = new() { Timeout = TimeSpan.FromSeconds(2) };

    /// <summary>
    /// Port MPC-HC's Web Interface listens on. This matches MPC-HC's own
    /// default (Options → Player → Web Interface → Listen on port); change
    /// here if you've configured MPC-HC to use a different port.
    /// </summary>
    /// <remarks>
    /// Settable, because MPC-HC's own port is settable. It was a <c>const</c>,
    /// which left anyone who had moved it with seeking silently falling back
    /// to the slower window-message path and no way to say so.
    /// </remarks>
    public int WebInterfacePort { get; set; } = 13579;

    /// <summary>
    /// Seeks MPC-HC's currently loaded video to the given position (in seconds).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Tries MPC-HC's built-in Web Interface first — an HTTP endpoint MPC-HC
    /// itself exposes specifically for external control, including setting
    /// the playback position directly. This is the reliable mechanism; it
    /// requires the user to have enabled it once in MPC-HC (Options →
    /// Player → Web Interface → check "Listen on port", default 13579).
    /// </para>
    /// <para>
    /// If the Web Interface isn't reachable (not enabled, or a different
    /// port), we fall back to simulating a mouse click on the seek-bar
    /// trackbar at the pixel position for the target time. That fallback is
    /// inherently less reliable — it depends on MPC-HC's seek bar actually
    /// being a plain Win32 trackbar control at a predictable location, which
    /// isn't guaranteed with every skin/theme — so we verify it actually
    /// moved the position afterward before reporting success.
    /// </para>
    /// </remarks>
    public async Task<bool> SeekToAsync(double seconds)
    {
        LastSeekFailureReason = null;
        if (double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            LastSeekFailureReason = "Invalid seek time.";
            return false;
        }
        seconds = Math.Max(0, seconds);

        // Whatever the cached answer says the position is, it is about to be
        // wrong. Without this the bar reports where the player used to be for
        // the rest of the probe interval, which after a seek is the one moment
        // somebody is watching it.
        InvalidatePlayerSnapshot();

        if (await TrySeekViaWebInterfaceAsync(seconds))
            return true;

        return await SeekViaTrackbarAsync(seconds);
    }

    private async Task<bool> TrySeekViaWebInterfaceAsync(double seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        // MPC-HC's Web Interface expects HH:MM:SS for the position parameter.
        string position = $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";

        try
        {
            var url = $"http://127.0.0.1:{WebInterfacePort}/command.html?wm_command=-1&position={Uri.EscapeDataString(position)}";
            using var response = await _webHttp.GetAsync(url);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            // Not enabled, wrong port, or MPC-HC not running — fall back.
            return false;
        }
    }

    private async Task<bool> SeekViaTrackbarAsync(double seconds)
    {
        var hwnd = FindMpcWindow();
        if (hwnd == IntPtr.Zero)
        {
            LastSeekFailureReason = "MPC-HC's window couldn't be found.";
            return false;
        }

        // We need the total duration to map seconds → pixel position.
        var (_, duration) = GetPlaybackPosition();
        if (duration <= 0)
        {
            // The player's own settings usually say exactly what is wrong, so
            // read them rather than repeating generic advice at someone whose
            // port was never the problem.
            var config = LastDetectedWebConfig ?? DetectWebInterface();
            LastSeekFailureReason =
                "Couldn't reach MPC-HC's Web Interface, and couldn't read position/duration " +
                "from its status bar either. " +
                (config is null
                    ? "MPC-HC's settings couldn't be read, so check Options → Player → Web Interface: " +
                      $"tick \"Listen on port\" and set it to {WebInterfacePort}, then click Apply."
                    : !config.Enabled
                        ? "MPC-HC's own settings say the Web Interface is turned off — that is the " +
                          "problem, not the port. Tick \"Listen on port\" in Options → Player → " +
                          "Web Interface, click Apply, then try again."
                        : config.Port != WebInterfacePort
                            ? $"MPC-HC is set to port {config.Port} but this app is using " +
                              $"{WebInterfacePort}. Turn on automatic detection in Settings → Player, " +
                              "or set the port to match."
                            : $"MPC-HC is set to serve on port {config.Port}, which matches. It may " +
                              "still be starting up, or something is blocking the connection.");
            return false;
        }

        seconds = Math.Clamp(seconds, 0, duration);

        var slider = FindSeekBar(hwnd);
        if (slider == IntPtr.Zero)
        {
            LastSeekFailureReason = "Couldn't reach MPC-HC's Web Interface, and couldn't find a seek bar " +
                "control to click instead. Easiest fix: in MPC-HC, go to Options → Player → Web Interface, " +
                $"check \"Listen on port\" (this app expects {WebInterfacePort}), click Apply, then try again.";
            return false;
        }

        // Get the trackbar's client-area size.
        if (!GetWindowRect(slider, out var rect))
        {
            LastSeekFailureReason = "Found the seek bar, but couldn't read its screen position.";
            return false;
        }
        int sliderWidth = rect.Right - rect.Left;
        int sliderHeight = rect.Bottom - rect.Top;
        if (sliderWidth <= 0 || sliderHeight <= 0)
        {
            LastSeekFailureReason = "The seek bar reported a zero size (it may be hidden).";
            return false;
        }

        // Compute the fraction of the bar to click.
        double fraction = seconds / duration;

        // Leave a small margin so we don't click the very edge pixels
        // (which the trackbar may treat as arrow buttons).
        int margin = Math.Max(4, sliderWidth / 20);
        int clickableWidth = sliderWidth - 2 * margin;
        int x = margin + (int)Math.Round(fraction * clickableWidth);
        int y = sliderHeight / 2;

        // Pack into lParam: LOWORD = x, HIWORD = y (client coordinates).
        IntPtr lParam = (IntPtr)((y & 0xFFFF) << 16 | (x & 0xFFFF));
        IntPtr mkLButton = (IntPtr)0x0001; // MK_LBUTTON

        // Post a mouse-down / mouse-up pair.  Posting (async) avoids
        // re-entrancy issues that SendMessage can cause across processes.
        PostMessage(slider, WM_LBUTTONDOWN, mkLButton, lParam);
        PostMessage(slider, WM_LBUTTONUP, IntPtr.Zero, lParam);

        // Verify it actually worked instead of trusting the click blindly:
        // this trackbar might be the wrong control entirely (e.g. volume,
        // if MPC-HC's real seek bar isn't a plain Win32 trackbar in this
        // skin), so re-read the position and confirm it landed near target.
        await Task.Delay(200);
        var (nowPos, _) = GetPlaybackPosition();
        if (Math.Abs(nowPos - seconds) > Math.Max(3, duration * 0.02))
        {
            LastSeekFailureReason = "Clicked MPC-HC's seek bar, but the position didn't actually change " +
                "(this control likely isn't the real seek bar in your MPC-HC skin/theme). " +
                "Easiest fix: in MPC-HC, go to Options → Player → Web Interface, check \"Listen on port\" " +
                $"(this app expects {WebInterfacePort}), click Apply, then try again — that path doesn't depend on clicking a control at all.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Finds MPC-HC's seek bar (a Win32 trackbar / msctls_trackbar32 child window).
    /// MPC-HC's main window hosts several trackbars (seek, volume, etc.); the
    /// seek bar is always the widest one, regardless of video duration.
    /// Using width is more reliable than range because the volume slider's
    /// 0-100 range can exceed a short video's seek bar range.
    /// </summary>
    private IntPtr FindSeekBar(IntPtr mainHwnd)
    {
        IntPtr best = IntPtr.Zero;
        int bestWidth = -1;

        EnumChildWindows(mainHwnd, (child, _) =>
        {
            var cls = new StringBuilder(256);
            GetClassName(child, cls, cls.Capacity);
            var className = cls.ToString();

            if (!className.Equals(TrackbarClass, StringComparison.OrdinalIgnoreCase) &&
                !className.Contains("trackbar", StringComparison.OrdinalIgnoreCase))
                return true;

            if (GetWindowRect(child, out var rect))
            {
                int width = rect.Right - rect.Left;
                if (width > bestWidth)
                {
                    bestWidth = width;
                    best = child;
                }
            }
            return true;
        }, IntPtr.Zero);

        return best;
    }

    public void SendCommand(int commandId)
    {
        var hwnd = FindMpcWindow();
        if (hwnd != IntPtr.Zero)
            SendMessage(hwnd, WM_COMMAND, (IntPtr)commandId, IntPtr.Zero);
    }

    /// <summary>
    /// Takes the player out of fullscreen, if it is in it. Returns whether it
    /// was, and so whether anything was sent.
    /// </summary>
    /// <remarks>
    /// Guarded by <see cref="GetWindowState"/> rather than sent unconditionally,
    /// because the command is a toggle: sent to a windowed player it would put
    /// it into fullscreen, which is the opposite of every reason for calling
    /// this.
    ///
    /// <see cref="SendCommand"/> uses SendMessage rather than PostMessage, so
    /// this returns only once the player has actually processed the command and
    /// left fullscreen. Callers that then want to put a window in front of it
    /// are therefore racing nothing.
    /// </remarks>
    public bool ExitFullscreen()
    {
        if (GetWindowState() != PlayerWindowState.Fullscreen) return false;

        SendCommand(CMD_VIEW_FULLSCREEN);
        return true;
    }

    /// <summary>How the player's window is currently presented.</summary>
    public enum PlayerWindowState
    {
        /// <summary>Not running, or its window could not be found.</summary>
        NotRunning,

        /// <summary>Windowed, or minimized — anything that is not covering a screen.</summary>
        Normal,

        Maximized,

        /// <summary>Borderless and covering its monitor.</summary>
        Fullscreen
    }

    /// <summary>
    /// Reports whether the player is fullscreen, maximized, or neither.
    /// </summary>
    /// <remarks>
    /// Fullscreen is detected geometrically rather than from a window style.
    /// A player going fullscreen keeps an ordinary top-level window and simply
    /// drops its border and grows to cover the monitor, so there is no style
    /// bit that reliably distinguishes it from maximized — comparing the
    /// window rect against the monitor's does.
    /// </remarks>
    public PlayerWindowState GetWindowState()
    {
        var hwnd = FindMpcWindow();
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return PlayerWindowState.NotRunning;

        // Minimized is not "covering the screen", so it reads as Normal.
        if (IsIconic(hwnd)) return PlayerWindowState.Normal;

        if (!GetWindowRect(hwnd, out var window))
            return PlayerWindowState.Normal;

        const uint MONITOR_DEFAULTTONEAREST = 2;
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                // Covering the full monitor bounds (not just the work area,
                // which excludes the taskbar) means fullscreen. A small
                // tolerance absorbs off-by-one borders.
                const int slack = 2;
                var coversMonitor =
                    window.Left   <= info.Monitor.Left   + slack &&
                    window.Top    <= info.Monitor.Top    + slack &&
                    window.Right  >= info.Monitor.Right  - slack &&
                    window.Bottom >= info.Monitor.Bottom - slack;

                if (coversMonitor) return PlayerWindowState.Fullscreen;
            }
        }

        return IsZoomed(hwnd) ? PlayerWindowState.Maximized : PlayerWindowState.Normal;
    }

    /// <summary>
    /// True when MPC-HC is the window the user is currently working in.
    /// </summary>
    /// <remarks>
    /// Compares against the foreground window's <em>root</em>, not the
    /// foreground window itself. MPC-HC's video area, its seek bar and its
    /// playlist are child windows in their own right, and clicking one makes
    /// that child the focus — so a direct handle comparison reports "not
    /// focused" precisely when the user is most obviously using the player.
    /// GA_ROOT walks back up to the top-level window in every case.
    ///
    /// Returns false when the player is not running at all, which is the
    /// answer the caller wants anyway.
    /// </remarks>
    public bool IsForeground()
    {
        var mpc = FindMpcWindow();
        if (mpc == IntPtr.Zero || !IsWindow(mpc)) return false;

        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;

        const uint GA_ROOT = 2;
        var root = GetAncestor(foreground, GA_ROOT);
        if (root == IntPtr.Zero) root = foreground;

        return root == mpc;
    }

    /// <summary>
    /// True when the mouse cursor is currently over MPC-HC's window, whether
    /// or not that window has focus.
    /// </summary>
    /// <remarks>
    /// Same GA_ROOT walk as <see cref="IsForeground"/>, applied to
    /// <c>WindowFromPoint</c> instead of <c>GetForegroundWindow</c> — the
    /// point under the cursor lands on a child control (the video area, the
    /// seek bar) just as often as a click does, for the same reason a direct
    /// handle comparison would misreport there too.
    ///
    /// Returns false when the player is not running, same as
    /// <see cref="IsForeground"/>.
    /// </remarks>
    public bool IsPointerOver()
    {
        var mpc = FindMpcWindow();
        if (mpc == IntPtr.Zero || !IsWindow(mpc)) return false;

        if (!GetCursorPos(out var pt)) return false;

        var hit = WindowFromPoint(pt);
        if (hit == IntPtr.Zero) return false;

        const uint GA_ROOT = 2;
        var root = GetAncestor(hit, GA_ROOT);
        if (root == IntPtr.Zero) root = hit;

        return root == mpc;
    }

    public void Play() => SendCommand(CMD_PLAY);
    public void Pause() => SendCommand(CMD_PAUSE);
    public void Stop() => SendCommand(CMD_STOP);
    public void PlayPause() => SendCommand(CMD_PLAYPAUSE);

    /// <summary>
    /// Closes whatever file the player has open, without closing the player.
    /// </summary>
    /// <remarks>
    /// The reason this exists is deletion: MPC-HC holds an open handle on the
    /// file it is playing, so the source video cannot be removed while it is
    /// loaded — waiting does not help, because nothing is going to let go on
    /// its own.
    /// </remarks>
    public void CloseFile() => SendCommand(CMD_CLOSE_FILE);

    public bool HasVideoLoaded()
    {
        var title = GetWindowTitle();
        if (string.IsNullOrWhiteSpace(title)) return false;
        return !title.Equals("Media Player Classic", StringComparison.OrdinalIgnoreCase)
               && !title.StartsWith("Media Player Classic", StringComparison.OrdinalIgnoreCase);
    }
}
