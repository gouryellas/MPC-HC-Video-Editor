using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// What happens to a source file once the operation that consumed it has
/// finished successfully.
/// </summary>
/// <remarks>
/// Serialized by name, so the order of these members is not load-bearing and
/// an unrecognized value falls back to <see cref="Never"/>.
/// </remarks>
public enum CleanupMode
{
    /// <summary>Leave it alone. The default — nothing disappears unasked.</summary>
    Never,

    /// <summary>Prompt after the operation, defaulting to No.</summary>
    Ask,

    /// <summary>
    /// Delete it without prompting — to the Recycle Bin unless
    /// <see cref="AppSettings.DeleteToRecycleBin"/> has been turned off.
    /// </summary>
    Always
}

/// <summary>
/// Encoder effort. Trades file size and visual quality against how long an
/// operation takes.
/// </summary>
/// <remarks>
/// Only reaches ffmpeg when something is actually re-encoded — a flip, a speed
/// change, a convert, or a container that cannot hold H.264. A plain merge to
/// MP4 copies its segments and is unaffected by this setting.
/// </remarks>
public enum EncodingQuality
{
    /// <summary>Fastest, largest, softest. CRF 23, veryfast.</summary>
    Fast,

    /// <summary>The previous hardcoded behavior. CRF 20, faster.</summary>
    Balanced,

    /// <summary>Slowest and best. CRF 17, medium.</summary>
    High
}

/// <summary>
/// What to do when an output filename is already taken.
/// </summary>
public enum CollisionPolicy
{
    /// <summary>Show the conflict dialog. The default.</summary>
    Ask,

    /// <summary>Bump the number inside the suffix bracket and carry on.</summary>
    Increment,

    /// <summary>Replace the existing file without comment.</summary>
    Overwrite
}

/// <summary>
/// How hard the app polls MPC-HC for position, window state and focus.
/// </summary>
public enum PollSpeed
{
    /// <summary>150 ms. Snappiest view switching, most CPU.</summary>
    Responsive,

    /// <summary>300 ms. The long-standing default.</summary>
    Balanced,

    /// <summary>750 ms. Noticeably lazier, near-zero cost.</summary>
    Light
}

/// <summary>
/// How the window behaves when it is minimized or closed.
/// </summary>
public enum RunMode
{
    /// <summary>
    /// Minimizes to the taskbar; closing the window exits. The conventional
    /// desktop-application behavior, and the default.
    /// </summary>
    Application,

    /// <summary>
    /// Minimizes to the notification area and stays running when the window is
    /// closed. Exit is then only available from the tray icon's menu.
    /// </summary>
    SystemTray
}

/// <summary>Which corner of the primary screen the overlay parks in.</summary>
public enum OverlayCorner
{
    TopRight,
    TopLeft,
    BottomRight,
    BottomLeft
}

/// <summary>
/// How the storyboard arranges the cuts. All four draw the same cuts and
/// carry the same checkboxes; they differ in how much of a cut is spelled out
/// beside its picture, and therefore how many fit on screen.
/// </summary>
public enum StoryboardLayout
{
    /// <summary>Frame above, everything about the cut below. The balanced one.</summary>
    Cards,

    /// <summary>
    /// Frames and nothing else, with the number, length and checkbox laid
    /// over the corners. Three times as many cuts on screen, for finding one
    /// rather than reading it.
    /// </summary>
    ContactSheet,

    /// <summary>
    /// One cut to a row, frame on the left and the text beside it. The list
    /// view's vertical scan, with a picture to identify the shot by.
    /// </summary>
    Detail,

    /// <summary>
    /// First and last frame of each cut, side by side. The only layout that
    /// says how a cut <em>ends</em>, at the cost of a second frame to fetch.
    /// </summary>
    Filmstrip
}

/// <summary>How a bookmark's pair of timestamps is marked on the seekbar.</summary>
public enum SeekbarBracketStyle
{
    /// <summary>A bracket at each end, feet pointing into the range: [ 1 ].</summary>
    Classic,

    /// <summary>A plain upright at each end, no feet: &#124; 1 &#124;.</summary>
    Lines,

    /// <summary>An angled mark at each end, pointing into the range: &lt; 1 &gt;.</summary>
    Chevrons,

    /// <summary>Nothing drawn. The cut list is the only place a cut shows.</summary>
    None
}

public class AppSettings
{
    /// <summary>
    /// Container written by merge, trim, split and convert. Stored as a
    /// <see cref="Services.VideoFormats.Format.Key"/>, not an extension, so
    /// the codec choices behind it can change without invalidating the file.
    /// </summary>
    public string DefaultVideoFormat { get; set; } = "mp4";

    /// <summary>
    /// What to do with the source video after merge, trim, split or convert
    /// completes. Only ever applied to sources that actually succeeded.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CleanupMode DeleteOriginalVideo { get; set; } = CleanupMode.Never;

    /// <summary>
    /// What to do with the bookmark CSV after merge, trim or split completes.
    /// Never applies to convert, which has no bookmarks of its own.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CleanupMode DeleteBookmarksFile { get; set; } = CleanupMode.Never;

    /// <summary>
    /// Whether files this app deletes go to the Recycle Bin. On by default.
    /// </summary>
    /// <remarks>
    /// Turning it off makes every deletion unrecoverable, including the ones
    /// the cleanup settings perform without asking. Defaulting to on is what
    /// makes those settings defensible: the worst case is a trip to the bin
    /// rather than lost footage.
    /// </remarks>
    public bool DeleteToRecycleBin { get; set; } = true;

    /// <summary>Encoder effort for anything that re-encodes.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public EncodingQuality Quality { get; set; } = EncodingQuality.Balanced;

    /// <summary>
    /// Which H.264 encoder to use where video is re-encoded.
    /// </summary>
    /// <remarks>
    /// Defaults to software. A GPU encoder is several times faster but larger
    /// at a given quality, and it is not available on every machine — so it is
    /// something the user turns on having tested it, not something assumed.
    /// </remarks>
    public VideoEncoder VideoEncoder { get; set; } = VideoEncoder.Software;

    /// <summary>
    /// Cut exactly on the requested frame, re-encoding to do it.
    /// </summary>
    /// <remarks>
    /// On by default: the fast path is lossless but can start a clip early —
    /// a stream-copied cut can only begin at a keyframe — and that is not
    /// something most people would knowingly trade away. See
    /// <see cref="FFmpegService.PreciseCuts"/> for what the trade actually is.
    /// </remarks>
    public bool PreciseCuts { get; set; } = true;

    /// <summary>
    /// Reach the exact frame by re-encoding only as far as the next keyframe
    /// and copying the rest. Read only when <see cref="PreciseCuts"/> is on —
    /// see <see cref="FFmpegService.SmartCuts"/>.
    /// </summary>
    /// <remarks>
    /// On for a fresh install. A settings file from before this option
    /// existed is read with it off — see <see cref="TryLoadFrom"/> — so
    /// somebody who already had Fast or Precise keeps what they had.
    /// </remarks>
    public bool SmartCuts { get; set; } = true;

    /// <summary>
    /// Even out loudness across written clips. Off by default: it forces a
    /// re-encode, and material that was already consistent gains nothing.
    /// </summary>
    public bool NormalizeAudio { get; set; }

    /// <summary>
    /// How long a fade lasts when the Fade button puts one on a cut, in
    /// seconds.
    /// </summary>
    /// <remarks>
    /// The button applies this rather than asking, so a fade is one click on
    /// however many cuts are checked. Half a second is short enough not to eat
    /// a short clip and long enough to read as deliberate.
    ///
    /// A length, not an on/off: the fade itself lives on each bookmark, because
    /// two cuts in one list can reasonably want different ones. This is only
    /// what the button reaches for.
    /// </remarks>
    public double FadeSeconds { get; set; } = 0.5;

    /// <summary>
    /// The British spelling this setting shipped under, read once so that an
    /// existing settings file keeps whatever the user had chosen.
    /// </summary>
    /// <remarks>
    /// The rename is a rename of the JSON key as much as of the property, and
    /// a key nothing reads is a setting silently reset to its default — for a
    /// setting whose effect only shows up in an encode, that could go unnoticed
    /// for a long time.
    ///
    /// Nullable to tell "absent" apart from "present and false", and dropped
    /// from the output once it has been folded in, so the file converges on the
    /// new spelling and this never fires twice. See the migration in
    /// <see cref="Load"/>.
    /// </remarks>
    [JsonPropertyName("NormaliseAudio")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyNormaliseAudio { get; set; }

    /// <summary>
    /// Which color theme the interface uses — see <see cref="ThemePalette"/>.
    /// Ignored while <see cref="FollowSystemTheme"/> is set, but kept rather
    /// than overwritten, so turning that off returns to whichever theme was
    /// actually chosen rather than to the default.
    /// </summary>
    public string ThemeKey { get; set; } = ThemePalette.Graphite.Key;

    /// <summary>
    /// Matches Windows' own light/dark app setting instead of
    /// <see cref="ThemeKey"/>, and follows it live if it changes. Off by
    /// default — a theme is a deliberate choice here, with five of them to
    /// pick from, not merely light-or-dark.
    /// </summary>
    public bool FollowSystemTheme { get; set; }

    /// <summary>
    /// Pattern for output filenames — see <see cref="Helpers.NameTemplate"/>.
    /// </summary>
    /// <remarks>
    /// Defaults to <c>{name}{suffix}</c>, which is precisely what the app did
    /// before templates existed, so an untouched installation writes the same
    /// filenames it always has.
    /// </remarks>
    public string NameTemplate { get; set; } = Helpers.NameTemplate.Default;

    /// <summary>Default answer when an output filename already exists.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CollisionPolicy OnNameCollision { get; set; } = CollisionPolicy.Ask;

    /// <summary>How often MPC-HC is polled.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PollSpeed PollSpeed { get; set; } = PollSpeed.Balanced;

    /// <summary>
    /// The player's executable, when it is somewhere nothing can find it.
    /// Blank means look for it: the registry first, then the usual install
    /// folders.
    /// </summary>
    /// <remarks>
    /// Written the one time the Start button has to ask, so it only ever
    /// asks once. Also the way to point the program at a particular build
    /// when more than one is installed.
    /// </remarks>
    public string MpcHcExePath { get; set; } = string.Empty;

    /// <summary>
    /// Port MPC-HC's web interface listens on — Options ▸ Player ▸ Web
    /// Interface. Only used for seeking; everything else goes through window
    /// messages and works regardless.
    /// </summary>
    /// <remarks>
    /// Was a <c>const</c>. Anyone who had moved the player off 13579 had a
    /// half-working app and no way to say so.
    /// </remarks>
    public int MpcWebInterfacePort { get; set; } = 13579;

    /// <summary>
    /// Take the Web Interface port from MPC-HC's own configuration instead of
    /// <see cref="MpcWebInterfacePort"/>.
    /// </summary>
    /// <remarks>
    /// On by default, because the manual value only ever had to exist to keep
    /// two numbers in step — and the player already knows the right one.
    /// <see cref="MpcWebInterfacePort"/> is still honoured when detection finds
    /// nothing, so an unusual install is no worse off than before.
    /// </remarks>
    public bool AutoDetectMpcWebInterface { get; set; } = true;

    /// <summary>
    /// Folder holding ffmpeg.exe and ffprobe.exe. Empty means search the usual
    /// places — beside the executable, an <c>ffmpeg</c> subfolder, then PATH.
    /// </summary>
    public string FfmpegFolder { get; set; } = "";

    /// <summary>
    /// Whether the window minimizes to the notification area and survives
    /// being closed. Defaults to a plain application, which is what someone
    /// who has never opened Settings will expect.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RunMode RunMode { get; set; } = RunMode.Application;

    /// <summary>
    /// Whether more than one copy of this install can run at the same time.
    /// Off by default — a second launch instead hands off to the copy that
    /// is already running. See <see cref="SingleInstanceService"/>.
    /// </summary>
    public bool AllowMultipleInstances { get; set; } = false;

    /// <summary>
    /// Name each range as it is created — "Chapter 1", "Chapter 2" — and show
    /// the names for editing.
    /// </summary>
    /// <remarks>
    /// Off by default: a name nobody asked for is a column of noise for the
    /// many sessions that are one cut and done.
    ///
    /// Turning it off clears every name, including ones typed by hand. That is
    /// the deliberate reading of the switch — it governs whether these clips
    /// are named at all, not merely whether the names are on screen — and it is
    /// the one destructive thing in Settings, so the dialog says so plainly and
    /// the clearing happens on Save rather than on the click.
    /// </remarks>
    public bool UseChapterNames { get; set; }

    /// <summary>Whether the hotkey confirmation toast appears at all.</summary>
    public bool ToastsEnabled { get; set; } = true;

    /// <summary>
    /// Whether the bookmark hotkey is kept from MPC-HC when the player is the
    /// window in front.
    /// </summary>
    /// <remarks>
    /// Off by default. The hotkey has always reached the player as well, and
    /// a bookmark key that is also a player command is a collision the user
    /// chose and may be relying on — so this is offered rather than assumed.
    /// </remarks>
    public bool BlockHotkeyInPlayer { get; set; }

    /// <summary>
    /// Play a short sound when a file operation finishes.
    /// </summary>
    /// <remarks>
    /// On by default. The point of it is the encode you walked away from —
    /// something you only benefit from if it is already on when you leave, and
    /// a setting nobody knows about is off forever. It plays Windows' own
    /// <c>tada.wav</c> rather than a bundled clip: the install stays one
    /// folder, and the sound is already on every machine this runs on.
    /// </remarks>
    public bool CompletionSound { get; set; } = true;

    /// <summary>
    /// Ask GitHub at startup whether a newer release has been published.
    /// </summary>
    /// <remarks>
    /// On by default, and a settings file written before this existed has no
    /// such key — so it takes the default and upgrading installs get the check
    /// too. That is the intent: the people most worth telling about a fix are
    /// the ones already running the build it fixes.
    ///
    /// Reads a version number and nothing else. Off means the program never
    /// contacts GitHub on its own; Help ▸ Check for updates still works when
    /// asked. See <see cref="UpdateCheckService"/>.
    /// </remarks>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Whether opening a video also starts it playing in MPC-HC.
    /// </summary>
    /// <remarks>
    /// On by default, which is what the program has always done: Open hands
    /// the file to the player and loads it here at the same time. Off loads
    /// it here only — the editor reads its length and bookmarks and leaves
    /// the player alone, which is what somebody preparing a cut list away
    /// from the video wants, and what somebody already watching something
    /// else wants rather more.
    /// </remarks>
    public bool OpenPlaysInPlayer { get; set; } = true;

    /// <summary>
    /// A picture to show behind the bookmark list, or empty for none.
    /// </summary>
    /// <remarks>
    /// Off unless somebody sets one. It is laid down blurred and under a
    /// wash of the theme's own panel colour, which is what lets any picture
    /// sit under any theme without being chosen to match it — see
    /// <c>BackgroundImageStrength</c>.
    /// </remarks>
    public string BackgroundImage { get; set; } = "";

    /// <summary>
    /// How much of the picture shows through, 0 to 100.
    /// </summary>
    /// <remarks>
    /// Read as the opposite of the wash over it: 0 is the panel colour alone
    /// and the picture invisible, 100 is as much picture as this is willing
    /// to show. The top of the range is deliberately short of the raw
    /// picture — text has to stay readable at every setting, and a slider
    /// whose far end is unusable is a slider with a broken end.
    /// </remarks>
    public double BackgroundImageStrength { get; set; } = 35;

    /// <summary>How hard the picture is blurred, 0 to 40.</summary>
    /// <remarks>
    /// High by default. The blur is not an effect, it is what stops an edge
    /// in the picture reading as an edge in the interface.
    /// </remarks>
    public double BackgroundImageBlur { get; set; } = 16;

    /// <summary>
    /// How far the picture is pushed towards the theme's own colour, 0 to 100.
    /// </summary>
    /// <remarks>
    /// 0 leaves it as it was taken. Turning it up fades the picture to grey
    /// and washes the theme's accent over it, so at 100 it is a monochrome
    /// in the accent — the same picture reading as part of whichever theme
    /// is on, instead of a photograph that happens to be behind the rows.
    /// It follows the theme live: changing theme re-tints it.
    /// </remarks>
    public double BackgroundImageTint { get; set; }

    /// <summary>
    /// What colour the text over the bookmark list is forced to.
    /// </summary>
    /// <remarks>
    /// "theme" leaves it alone, which is what it has always been and stays
    /// the default. "black" and "white" override it for that one panel and
    /// nothing else: a picture behind the rows can leave the theme's own
    /// text colour stranded, and which way to go depends on the picture
    /// rather than on the theme.
    /// </remarks>
    public string BookmarkTextColor { get; set; } = "theme";

    /// <summary>
    /// A folder to pick the background picture from, or empty for none.
    /// </summary>
    /// <remarks>
    /// Set, it wins over <see cref="BackgroundImage"/>: one of the pictures
    /// in it is chosen at random each time the program starts, and holds for
    /// that session. The folder is re-read at every start rather than its
    /// contents being remembered, so pictures added to it are in the running
    /// from the next launch without anything being set again.
    /// </remarks>
    public string BackgroundImageFolder { get; set; } = "";

    /// <summary>
    /// Which of the two the editor obeys: "image" or "folder".
    /// </summary>
    /// <remarks>
    /// Both paths are kept, and this says which one is in use. It used to
    /// be decided by a rule — a folder beat a picture — which meant the
    /// window held two settings with nothing saying which was live, and
    /// choosing one had to wipe the other to be sure. Keeping both and
    /// naming the active one lets somebody switch back without going and
    /// finding the file again.
    /// </remarks>
    public string BackgroundImageSource { get; set; } = "image";

    /// <summary>Whether the console log sits under the status bar.</summary>
    /// <remarks>
    /// Off by default. It is a thing you turn on when something has gone
    /// wrong or when you want to see what a long run actually did, not a
    /// permanent fixture taking a strip of the window from everybody.
    /// </remarks>
    public bool ShowConsoleLog { get; set; }

    /// <summary>Whether the status bar is shown at all.</summary>
    public bool ShowStatusbar { get; set; } = true;

    /// <summary>Whether the task list is shown.</summary>
    public bool ShowTaskList { get; set; }

    /// <summary>The full-width sections from top to bottom; the panels sit after the second.</summary>
    public string SectionOrder { get; set; } = SectionLayout.Default;

    /// <summary>Whether the side panel sits left of the cut list.</summary>
    public bool SidePanelOnLeft { get; set; }

    /// <summary>How tall the status bar is, in pixels.</summary>
    /// <remarks>
    /// The bar sized itself to its text before this, which is fine until
    /// somebody wants it bigger — it is the one line of the window read from
    /// across a room.
    /// </remarks>
    public double StatusbarHeight { get; set; } = 30;

    /// <summary>Whether the clock sits at the right-hand end of the bar.</summary>
    /// <remarks>
    /// It gives up that spot while an operation is running, because the
    /// operation has more to say there and a clock is the one thing on
    /// screen nobody needs told twice. It comes back when the run ends.
    /// </remarks>
    public bool ShowStatusbarClock { get; set; } = true;

    /// <summary>Whether the status bar flashes on an outcome.</summary>
    /// <remarks>
    /// The green or red wash over the bar when something finishes or fails.
    /// Off, the bar still says what happened — it just says it without the
    /// flash. The crawl of a long message is not covered by this: that is
    /// how the end of a sentence gets read at all, not an effect.
    /// </remarks>
    public bool StatusbarFlash { get; set; } = true;

    /// <summary>How tall the console log is, in pixels.</summary>
    public double ConsoleLogHeight { get; set; } = 160;

    /// <summary>Whether each console line is stamped with the time.</summary>
    public bool ConsoleLogTimes { get; set; } = true;

    /// <summary>Whether console lines are coloured. Off, all are plain.</summary>
    public bool ColorizeConsoleLog { get; set; } = true;

    /// <summary>Whether the console comes back filled after a restart.</summary>
    /// <remarks>
    /// Off, the console starts empty each time the program opens. The log
    /// file is written either way — this only decides whether the last
    /// session's lines are put back on screen.
    /// </remarks>
    public bool PersistConsoleLog { get; set; }

    /// <summary>How many lines the console shows, 1 to 500.</summary>
    public int ConsoleLogLines { get; set; } = ConsoleLog.Keep;

    /// <summary>Colours for the status bar and the log, or "theme".</summary>
    /// <remarks>
    /// The same three answers the seekbar's parts take — follow the theme,
    /// no colour, or a hex — read by the same <see cref="SeekbarAppearance"/>
    /// helpers, so a colour picked here and one picked there behave alike.
    /// </remarks>
    public string StatusbarColor { get; set; } = SeekbarAppearance.FollowTheme;

    /// <inheritdoc cref="StatusbarColor"/>
    public string StatusbarTextColor { get; set; } = SeekbarAppearance.FollowTheme;

    /// <inheritdoc cref="StatusbarColor"/>
    public string ConsoleLogColor { get; set; } = SeekbarAppearance.FollowTheme;

    /// <inheritdoc cref="StatusbarColor"/>
    public string ConsoleLogTextColor { get; set; } = SeekbarAppearance.FollowTheme;

    /// <summary>How long a toast holds before fading, in seconds.</summary>
    public double ToastSeconds { get; set; } = 2.2;

    /// <summary>
    /// When set, the "Save to" folder survives a restart instead of reverting
    /// to the loaded video's own folder.
    /// </summary>
    public bool RememberSaveToFolder { get; set; }

    /// <summary>Persisted "Save to" folder, used only when the above is set.</summary>
    public string SaveToFolder { get; set; } = "";

    /// <summary>Corner of the primary screen the minimal overlay parks in.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public OverlayCorner OverlayCorner { get; set; } = OverlayCorner.TopRight;

    /// <summary>
    /// Overlay background opacity, 0.3–1.0. Opaque by default — at 0.75 the
    /// text competed with whatever was playing behind it.
    /// </summary>
    public double OverlayOpacity { get; set; } = 1.0;

    /// <summary>
    /// How large the whole interface is drawn, 0.75–2.0. Everything scales
    /// together — text, buttons, icons and panels — on top of whatever scale
    /// Windows itself applies.
    /// </summary>
    public double UiScale { get; set; } = 1.0;


    /// <summary>Where it was dragged to, or null for never.</summary>
    /// <remarks>
    /// Kept so it opens where it was left. Null rather than 0 because 0,0 is
    /// a real position — the top-left of the primary screen — and the
    /// difference between "there" and "nowhere yet" has to survive a save.
    ///
    /// Null rather than NaN, which is the obvious sentinel for a coordinate
    /// and is the one thing this file must never hold: JSON cannot write a
    /// NaN, so a single one here fails every save for the rest of the run.
    /// SettingsDurabilityTests keeps that from happening twice.
    /// </remarks>
    public double? OverlayLeft { get; set; }

    /// <inheritdoc cref="OverlayLeft"/>
    public double? OverlayTop { get; set; }

    public string QuickSaveFolder { get; set; } = "";
    public string PlaylistFolder { get; set; } = "";
    public List<string> RecentVideos { get; set; } = new();

    /// <summary>
    /// Every word the bulk renamer should notice.
    /// </summary>
    /// <remarks>
    /// One list rather than a column per section. Which section a word
    /// belongs to is not a property of the word — the same word can lead one
    /// name and trail another — so the rules decide that, and this just says
    /// which words are worth noticing at all.
    ///
    /// Kept here, in the settings file beside the executable, and never in
    /// the repository: it is a description of one person's library.
    /// </remarks>
    public List<string> RenameWords { get; set; } = new();

    /// <summary>Words struck out of every filename, matched whole.</summary>
    public List<string> RenameBlacklist { get; set; } = new();

    /// <summary>How the words are to be ordered.</summary>
    public List<RenameRule> RenameRules { get; set; } = new();

    /// <summary>
    /// Whether a word in those lists also stands for its inflections.
    /// </summary>
    /// <remarks>
    /// On, so "wave" is enough and waves, waving and waved do not each have
    /// to be typed out. See <see cref="WordMatch"/> for what it does and
    /// does not catch.
    /// </remarks>
    public bool RenameMatchVariants { get; set; } = true;

    /// <summary>
    /// How closely a word has to match: Precise, Variant or Irregular.
    /// </summary>
    /// <remarks>
    /// Empty in a file written before there were three of them, which is
    /// what <see cref="RenameWordMatchMode"/> reads the old yes-or-no
    /// setting for.
    /// </remarks>
    public string RenameWordMatch { get; set; } = "";

    /// <summary>Whether the word list holds expressions rather than words.</summary>
    public bool RenameWordsAreRegex { get; set; }

    /// <summary>
    /// The same two settings again, for the blacklist alone.
    /// </summary>
    /// <remarks>
    /// Precise by default. A loose match in the word list recognises a
    /// word that was not quite meant; a loose match in the blacklist
    /// deletes one.
    /// </remarks>
    public string RenameBlacklistMatch { get; set; } = "";

    public bool RenameBlacklistIsRegex { get; set; }

    [JsonIgnore]
    public WordMatchMode RenameBlacklistMatchMode
    {
        get => Enum.TryParse<WordMatchMode>(RenameBlacklistMatch, out var mode)
            ? mode
            : WordMatchMode.Precise;

        set => RenameBlacklistMatch = value.ToString();
    }

    /// <summary>The match mode, taking the setting it replaced into account.</summary>
    [JsonIgnore]
    public WordMatchMode RenameWordMatchMode
    {
        get
        {
            // "Variation" is what the middle mode was called for about an
            // hour. A settings file written in that window still says it.
            if (RenameWordMatch == "Variation") return WordMatchMode.Variant;

            return Enum.TryParse<WordMatchMode>(RenameWordMatch, out var mode)
                ? mode
                : RenameMatchVariants ? WordMatchMode.Variant : WordMatchMode.Precise;
        }

        set => RenameWordMatch = value.ToString();
    }

    /// <summary>
    /// Whether the renamer uses the word lists and rules, or only the
    /// character rules.
    /// </summary>
    /// <remarks>
    /// On, because somebody who has written rules wants them; with none
    /// written the two modes do the same thing anyway.
    /// </remarks>
    public bool RenameUseCustomRules { get; set; } = true;

    /// <summary>
    /// The three lists this one replaced, read once and folded in.
    /// </summary>
    /// <remarks>
    /// Categories, subjects and conditionals were three columns of what
    /// turned out to be the same thing. A settings file written before that
    /// was understood still has them, and silently dropping somebody's word
    /// list because the shape changed underneath them is not on.
    ///
    /// Written back as part of RenameWords on the next save, at which point
    /// these stay empty for good.
    /// </remarks>
    public List<string> RenameCategories { get; set; } = new();
    public List<string> RenameSubjects { get; set; } = new();
    public List<string> RenameConditionals { get; set; } = new();


    /// <summary>
    /// The order of the action toolbar, as <see cref="Models.ToolbarItem.Key"/>
    /// values. Empty means the order the program ships with.
    /// </summary>
    /// <remarks>
    /// Keys rather than indexes, so the saved order survives a release that
    /// adds or removes a button. A key that no longer exists is ignored, and a
    /// button the saved order has never heard of is appended — which is what
    /// makes a new button appear for someone who rearranged their toolbar two
    /// versions ago instead of silently going missing.
    /// </remarks>
    public List<string> ToolbarOrder { get; set; } = new();

    /// <summary>
    /// Whether the toolbar has ever been changed by hand.
    /// </summary>
    /// <remarks>
    /// Tells an empty layout from an untouched one, which the list alone
    /// cannot. It is also what stops a later release appending its new button
    /// to a row somebody arranged deliberately: with this set, the saved layout
    /// is the whole truth and anything new waits in the Customize dialog.
    /// </remarks>
    public bool ToolbarCustomized { get; set; }

    /// <summary>Whether the action toolbar is shown at all.</summary>
    /// <remarks>
    /// Separate from the layout, which is why hiding the bar does not disturb
    /// <see cref="ToolbarOrder"/> or <see cref="ToolbarCustomized"/>: putting
    /// it away for a while and arranging it are different intentions, and the
    /// arrangement is waiting when it comes back. The same split as
    /// <see cref="ShowSeekbar"/> against the seekbar's own settings.
    /// </remarks>
    public bool ShowToolbar { get; set; } = true;

    /// <summary>
    /// Whether the menu bar is shown.
    /// </summary>
    /// <remarks>
    /// Hidden, it is still one Alt away, and the top edge of the window
    /// brings it back while the pointer is there — a bar that can be put
    /// away and not found again is a bar that takes the program with it.
    /// </remarks>
    public bool ShowMenubar { get; set; } = true;

    /// <summary>
    /// Whether a video with no bookmarks is checked against the bookmark
    /// files whose own video has gone missing.
    /// </summary>
    /// <remarks>
    /// On, because the case it catches is one nobody can see from inside the
    /// program: a video renamed after it was bookmarked opens with an empty
    /// list and no sign that anything was ever there.
    ///
    /// Only for a video with no bookmarks of its own. One that has them has
    /// nothing to be reunited with, so the search never runs and there is
    /// nothing to interrupt.
    /// </remarks>
    public bool SyncBookmarksOnLoad { get; set; } = true;

    /// <summary>
    /// What each family of operations is painted: "theme", "none", or a hex
    /// colour. A family that is absent follows the theme.
    /// </summary>
    /// <remarks>
    /// A dictionary rather than four named fields, because the families are
    /// already a list everywhere else — the dialog, the resolver and the
    /// resource keys all walk them — and four fields would be a fifth place to
    /// update when one is added.
    ///
    /// Absent rather than "theme" by default, so a settings file written before
    /// this existed behaves exactly as one that has never been touched.
    /// </remarks>
    public Dictionary<string, string> ButtonColors { get; set; } = new();

    /// <summary>
    /// Whether a bracket being dragged along the timeline jumps to a nearby
    /// edit point rather than landing wherever the pointer stopped.
    /// </summary>
    /// <remarks>
    /// Only ever does anything once a scan has found some — see
    /// <see cref="ViewModels.MainViewModel.ScanEditPointsCommand"/>. On by
    /// default because with no edit points found it costs nothing, and once
    /// there are some, landing on one is almost always what the drag was
    /// aiming at.
    /// </remarks>
    public bool SnapToEditPoints { get; set; } = true;

    /// <summary>
    /// Whether the cut list is shown as a grid of thumbnails rather than rows.
    /// </summary>
    public bool StoryboardView { get; set; }

    /// <summary>Which arrangement the storyboard uses when it is the view shown.</summary>
    public StoryboardLayout StoryboardLayout { get; set; } = StoryboardLayout.Cards;

    /// <summary>Whether the seekbar — timeline, position and length — is shown at all.</summary>
    public bool ShowSeekbar { get; set; } = true;

    /// <summary>
    /// Whether the waveform is drawn behind the seekbar. Only asked about while
    /// <see cref="ShowSeekbar"/> is set — with the bar itself hidden there is
    /// nothing for it to sit behind.
    /// </summary>
    public bool ShowSeekbarWaveform { get; set; } = true;

    /// <summary>What the seekbar's filled position bar is painted: "theme" or a hex colour.</summary>
    public string SeekbarColor { get; set; } = "theme";

    /// <summary>What the seekbar's border is painted: "theme" or a hex colour.</summary>
    public string SeekbarBorderColor { get; set; } = "theme";

    /// <summary>What the seekbar's track (its background) is painted: "theme" or a hex colour.</summary>
    public string SeekbarTrackColor { get; set; } = "theme";

    /// <summary>
    /// What a cut's brackets, its number and its tick are painted: "theme" or
    /// a hex colour. Never the waiting-bookmark red — that stays fixed, the
    /// one place colour carries a meaning of its own rather than a choice.
    /// </summary>
    public string SeekbarMarkColor { get; set; } = "theme";

    /// <summary>
    /// What the playhead — the block riding the end of the played region — is
    /// painted: "theme" or a hex colour.
    /// </summary>
    /// <remarks>
    /// Its own setting rather than sharing the bracket's. The two were one
    /// colour because a playhead is a mark like a bracket is, which is true of
    /// what they are and not of what they do: the brackets say where the cuts
    /// are and the playhead says where you are, and telling those apart at a
    /// glance is the whole reason to colour either of them.
    /// </remarks>
    public string SeekbarPlayheadColor { get; set; } = "theme";

    /// <summary>
    /// What the waveform behind the seekbar is painted: "theme" or a hex
    /// colour. Baked into the rendered picture rather than read live like the
    /// other seekbar colours, so changing it costs one fresh render rather
    /// than nothing — see <see cref="FFmpegService.RenderWaveformAsync"/>.
    /// </summary>
    public string SeekbarWaveformColor { get; set; } = "theme";

    /// <summary>Opacity of the seekbar's filled position wash, 0.1–1.0.</summary>
    public double SeekbarOpacity { get; set; } = 0.5;

    /// <summary>
    /// Whether the filled position bar draws at all. Off leaves only the caret
    /// that rides its leading edge, so the playhead is still findable on a bar
    /// that otherwise shows nothing played.
    /// </summary>
    public bool SeekbarBarEnabled { get; set; } = true;

    /// <summary>How a timestamp pair is marked on the seekbar.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SeekbarBracketStyle SeekbarBracketStyle { get; set; } = SeekbarBracketStyle.Classic;

    /// <summary>
    /// Where the main window was, and how big, when it was last closed. Null
    /// until it has been closed once, which is what makes the first run use the
    /// size in the XAML.
    /// </summary>
    /// <remarks>
    /// Worth storing because the starting size does not suit every screen: it
    /// is taller than the usable height of a 1366x768 display, and of a 1080p
    /// one scaled to 150%. Without this, anyone on such a screen resized the
    /// window on every launch.
    ///
    /// Checked against the monitors that exist before it is used — see
    /// <see cref="ScreenFit.IsOnScreen"/>. A position remembered on a screen
    /// that has since been unplugged is a window nobody can see.
    /// </remarks>
    public WindowPlacement? MainWindowPlacement { get; set; }

    /// <summary>
    /// Draw the toolbar as icons alone, with no words.
    /// </summary>
    /// <remarks>
    /// Off by default: the labels are what make the row readable to someone who
    /// has not used it before. It is worth having for the opposite case — a
    /// toolbar someone has loaded up with buttons, where the names are the only
    /// reason it needs two lines. The tooltips carry the meaning either way.
    ///
    /// Only the buttons with a picture of their own shrink. The naming tags
    /// keep their text, since every one of them would otherwise be the same
    /// icon as the rest.
    /// </remarks>
    public bool SmallButtonIcons { get; set; }

    /// <summary>
    /// Draws the toolbar without button chrome — no fill, no border, no rounded
    /// square behind each icon.
    /// </summary>
    /// <remarks>
    /// Independent of <see cref="SmallButtonIcons"/> and applies with or
    /// without the labels. The four coloured families keep their text colour
    /// but lose their fill, which is the whole of what the colour was: a flat
    /// toolbar cannot say "this is a video operation" with a background that
    /// is not drawn.
    /// </remarks>
    public bool FlatButtonIcons { get; set; }
    public string? KeyboardHotkey { get; set; } // e.g. "F8"
    public bool MiddleMouseHotkeyEnabled { get; set; } = true;
    /// <summary>
    /// Maximum number of entries retained in <see cref="RecentVideos"/>.
    /// Defaults to 10 — the "last 10 videos played" shown in the File menu.
    /// </summary>
    public int MaxHistory { get; set; } = 10;

    /// <summary>
    /// The user-configurable hotkey that sets a bookmark timestamp
    /// (start, then end). Defaults to middle mouse button. Persisted as a
    /// short string like <c>"MButton"</c> or <c>"Ctrl+Shift+T"</c>.
    /// Migrated from the legacy <see cref="MiddleMouseHotkeyEnabled"/> +
    /// <see cref="KeyboardHotkey"/> fields on first load if unset.
    /// </summary>
    public string? TimestampHotkey { get; set; }

    /// <summary>
    /// Keys bound to actions, by the action's id. Empty by default — every
    /// binding is one somebody set on purpose.
    /// </summary>
    /// <remarks>
    /// Stored as the same text the timestamp hotkey uses, so a binding can be
    /// read and typed by hand. An id no longer in
    /// <see cref="Models.BindableActions"/> is ignored rather than dropped,
    /// so a downgrade does not throw away bindings a later version added.
    /// </remarks>
    public Dictionary<string, string> Keybindings { get; set; } = new();

    /// <summary>
    /// Whether the menu bar's Alt binding has been put in once.
    /// </summary>
    /// <remarks>
    /// <see cref="Keybindings"/> is otherwise empty by design, every entry
    /// one somebody set on purpose. This one is the exception: hiding the
    /// menu bar without a key to bring it back is a trap, so the key is
    /// there from the start. The flag is what stops it coming back after
    /// it has been cleared or rebound.
    /// </remarks>
    public bool SeededMenubarKey { get; set; }

    /// <summary>
    /// The actions made global, by id — heard while MPC-HC is in front as
    /// well as in this window. Empty by default.
    /// </summary>
    /// <remarks>
    /// Kept apart from <see cref="Keybindings"/> so the choice survives the
    /// key being cleared: somebody who makes an action global and then
    /// changes its key should not have to make it global again.
    /// </remarks>
    public List<string> GlobalKeybindings { get; set; } = new();

    /// <summary>
    /// User-defined folder shortcuts shown in the Shortcuts menu. Clicking
    /// one opens that folder in Explorer. Entirely separate from
    /// <see cref="QuickSaveShortcuts"/> — these never change any output path.
    /// </summary>
    public List<ShortcutEntry> Shortcuts { get; set; } = new();

    /// <summary>
    /// Folder shortcuts listed in the File menu. Clicking one sets
    /// <see cref="QuickSaveFolder"/> — the destination for the one-click
    /// split button on each bookmark row. Separate list from
    /// <see cref="Shortcuts"/>, which only opens folders.
    /// </summary>
    public List<ShortcutEntry> QuickSaveShortcuts { get; set; } = new();

    /// <summary>
    /// User-defined filename suffixes appended to all video operation
    /// outputs (merge, split, convert, strip audio, bulk merge). Each
    /// entry's <see cref="SuffixEntry.Text"/> is alphanumeric only and
    /// wrapped in brackets when applied (e.g. <c>[done]</c>). The
    /// <see cref="ActiveSuffixText"/> field tracks which one is currently
    /// selected. Defaults to a single <c>"done"</c> entry, active.
    /// </summary>
    public List<SuffixEntry> Suffixes { get; set; } = new();

    /// <summary>
    /// Revision of this settings file, so a one-time migration runs exactly
    /// once. Zero means a file written before this field existed.
    /// </summary>
    /// <remarks>
    /// Deliberately defaults to 0 rather than to the current revision: the
    /// point is to tell an old file apart from a new one, and a file with no
    /// such key has to read as old. A fresh install runs the migrations too,
    /// which is harmless — they set what the defaults already say.
    /// </remarks>
    public int SettingsVersion { get; set; }

    /// <summary>
    /// When set, the view follows focus: the minimal overlay while MPC-HC is
    /// the active window, the full window otherwise.
    /// </summary>
    /// <remarks>
    /// On by default, and the only view control the app has — picking Minimal
    /// or Full by hand is gone. A settings file written before this defaulted
    /// on keeps whatever it recorded; only a fresh install, or one whose file
    /// predates the setting existing, starts with it on.
    /// </remarks>
    public bool AutoSwitchViews { get; set; } = true;

    /// <summary>
    /// The <see cref="SuffixEntry.Text"/> of the currently-active suffix.
    /// Null/empty if no suffix is active (falls back to the first entry
    /// in <see cref="Suffixes"/>, or to <c>"done"</c> if the list is empty).
    /// </summary>
    public string? ActiveSuffixText { get; set; }

    /// <summary>
    /// Every tag switched on.
    /// </summary>
    /// <remarks>
    /// A tag is a switch, and a name carries whichever of them are on —
    /// none, one, or several. There was briefly a mode for this, with the
    /// menu reading as a set of alternatives until a box in Manage tags was
    /// ticked. Nearly all of the complexity was the difference between the
    /// two modes rather than the several tags, so there is one.
    ///
    /// Kept apart from <see cref="ActiveSuffixText"/> rather than replacing
    /// it. That field is what every older settings file holds, and
    /// <see cref="ResolveActiveSuffixTexts"/> falls back to it while this
    /// list is empty — so an upgrade arrives with the tag it was using
    /// already on, with no migration to run.
    ///
    /// Unordered as stored. The order tags appear in a filename is the
    /// order of <see cref="Suffixes"/>, which is the list the Manage tags
    /// window lets you drag.
    /// </remarks>
    public List<string> ActiveSuffixTexts { get; set; } = new();


    /// <summary>
    /// Whether output names carry a naming tag at all.
    /// </summary>
    /// <remarks>
    /// A flag of its own rather than an empty <see cref="ActiveSuffixText"/> or a
    /// blank entry in <see cref="Suffixes"/>. Empty already means "not set, use
    /// the first one", and a blank entry would have to get past the validation
    /// that keeps tags alphanumeric — so either would be a second meaning
    /// hidden inside an existing value.
    ///
    /// The chosen tag is remembered while this is off, so turning the tag back on
    /// restores the one that was in use rather than the top of the list.
    ///
    /// On by default, and the migration below leaves an existing settings file
    /// alone: anyone who has been using tags carries on using them.
    /// </remarks>
    public bool UseNamingTag { get; set; } = true;

    /// <summary>
    /// The active naming tag's text, resolved against <see cref="Suffixes"/>, or
    /// an empty string when <see cref="UseNamingTag"/> is off.
    /// </summary>
    /// <remarks>
    /// Lives on the settings object rather than only on the service so that
    /// anything holding a plain <see cref="AppSettings"/> — the Settings
    /// dialog, which is handed one and deliberately has no service — resolves
    /// it the same way instead of approximating.
    ///
    /// Empty is now a real answer, so callers building a filename have to ask
    /// for the bracket rather than wrapping this in one; see
    /// <c>MainViewModel.SuffixBracket</c>.
    /// </remarks>
    /// <summary>
    /// Every tag a name should carry, in the order they will be written.
    /// </summary>
    /// <remarks>
    /// Read off <see cref="Suffixes"/> rather than off the stored set, so
    /// the order is the one shown in Manage tags and dragging a tag there
    /// moves it in every filename after.
    ///
    /// An empty set with <see cref="UseNamingTag"/> still on is a file
    /// written before tags were switches: the single tag it recorded is
    /// the one that is on.
    /// </remarks>
    public IReadOnlyList<string> ResolveActiveSuffixTexts()
    {
        if (!UseNamingTag) return Array.Empty<string>();

        if (ActiveSuffixTexts.Count == 0)
        {
            var one = ResolveActiveSuffixText();
            return one.Length == 0 ? Array.Empty<string>() : new[] { one };
        }

        return Suffixes
            .Where(s => ActiveSuffixTexts.Contains(s.Text, StringComparer.OrdinalIgnoreCase))
            .Select(s => s.Text)
            .ToList();
    }

    public string ResolveActiveSuffixText()
    {
        if (!UseNamingTag) return string.Empty;

        if (Suffixes.Count == 0) return "done";

        if (!string.IsNullOrWhiteSpace(ActiveSuffixText) &&
            Suffixes.Any(s => string.Equals(s.Text, ActiveSuffixText, StringComparison.OrdinalIgnoreCase)))
            return ActiveSuffixText!;

        return Suffixes[0].Text;
    }
}

public class SettingsService
{
    private readonly string _path;
    public AppSettings Current { get; private set; } = new();

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        Converters =
        {
            new ShortcutEntryJsonConverter(),
            new HotkeyBindingJsonConverter(),
            new SuffixEntryJsonConverter()
        }
    };

    /// <summary>
    /// <see cref="AppSettings.SettingsVersion"/> at which automatic view
    /// switching became the default. See the migration in <see cref="Load"/>.
    /// </summary>
    private const int AutoSwitchOnByDefaultVersion = 1;

    /// <summary>
    /// The spare copy under %APPDATA%. See <see cref="PortablePaths.BackupFolder"/>.
    /// </summary>
    private readonly string _backupPath;

    public SettingsService()
    {
        // Beside the executable, not %APPDATA% — the install is one folder.
        var dir = PortablePaths.AppFolder;
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
        _backupPath = Path.Combine(PortablePaths.BackupFolder, "settings.json");

        RestoreFromBackupIfMissing();
        Load();
    }

    /// <summary>
    /// Reads one candidate settings file. False when it is absent, unreadable,
    /// or not settings — leaving <see cref="Current"/> untouched so the caller
    /// can try the next one.
    /// </summary>
    private bool TryLoadFrom(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;

            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json)) return false;

            var loaded = JsonSerializer.Deserialize<AppSettings>(json, _jsonOptions);
            if (loaded is null) return false;

            // Written before Smart existed: the cut setting in it was a
            // choice between Fast and Precise, and stays that choice.
            if (!HasProperty(json, nameof(AppSettings.SmartCuts))) loaded.SmartCuts = false;

            Current = loaded;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Whether a settings file names a property at all.</summary>
    private static bool HasProperty(string json, string name)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        return doc.RootElement.ValueKind == JsonValueKind.Object &&
               doc.RootElement.EnumerateObject().Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Seeds settings from the %APPDATA% copy when there are none beside the
    /// executable.
    /// </summary>
    /// <remarks>
    /// This is what makes upgrading by replacing the program folder safe. The
    /// new folder arrives with no settings.json, which is indistinguishable
    /// from a first run — so without this, a perfectly ordinary upgrade silently
    /// reset every shortcut, naming tag, suffix and hotkey the user had.
    ///
    /// Only ever copies, and only when there is nothing to lose: settings beside
    /// the executable always win, so a deliberately fresh portable copy is never
    /// overwritten by a backup, and two installs on one machine do not fight
    /// over which is authoritative after their first run.
    ///
    /// The same step also carries over a pre-portable install, which kept its
    /// settings in this exact location. It used to exist only for that.
    /// </remarks>
    private void RestoreFromBackupIfMissing()
    {
        if (File.Exists(_path)) return;

        try
        {
            if (File.Exists(_backupPath)) File.Copy(_backupPath, _path);
        }
        catch
        {
            // Starting from defaults is a fine outcome; never block startup.
        }
    }

    public void Load()
    {
        // Tried in order: the real file, then the spare, then defaults.
        //
        // The spare used to be reached only when the real file was missing,
        // which is the one case it cannot help with the most: a file that is
        // present but will not parse was read as "corrupt, start fresh", and
        // the next thing the user changed wrote those fresh defaults over the
        // spare. One bad read, and both copies were gone.
        _loadedFromDefaults = true;

        if (TryLoadFrom(_path)) _loadedFromDefaults = false;
        else if (TryLoadFrom(_backupPath))
        {
            _loadedFromDefaults = false;

            // Put the good copy back where it belongs, so the next save is
            // not writing into a file that is still unreadable.
            try { WriteAtomic(_path, JsonSerializer.Serialize(Current, _jsonOptions)); }
            catch { /* the settings are loaded; where they live can wait */ }
        }
        else Current = new AppSettings();

        // Normalize the output container up front: a settings file written by
        // an older build has no key at all, and a hand-edited one may name a
        // format that no longer exists. Either way every later read of this
        // field can then be taken at face value.
        Current.DefaultVideoFormat = VideoFormats.FromKey(Current.DefaultVideoFormat).Key;

        // Same reasoning for the numeric settings: clamp once here so no
        // caller has to defend against a settings.json that says the port is
        // 0 or the overlay is invisible.
        ClampNumericSettings();

        // Older settings files (or a user-lowered MaxHistory) may have
        // more entries than the current cap. Trim once on load so the
        // File → Recent submenu never shows more than MaxHistory items.
        if (Current.RecentVideos.Count > Current.MaxHistory)
            Current.RecentVideos = Current.RecentVideos.Take(Current.MaxHistory).ToList();

        // Fold in the old British spelling of the loudness setting, once. The
        // key was renamed with the rest of the project's spelling; without this
        // an upgrading install would quietly revert to the default.
        if (Current.LegacyNormaliseAudio.HasValue)
        {
            Current.NormalizeAudio = Current.LegacyNormaliseAudio.Value;
            Current.LegacyNormaliseAudio = null;
            try { Save(); } catch { /* ignore */ }
        }

        // One-time migration from the legacy MiddleMouseHotkeyEnabled /
        // KeyboardHotkey fields into the unified TimestampHotkey setting.
        // If TimestampHotkey is already set (either from a newer
        // settings.json or from a prior migration), leave it alone — we
        // never want to clobber a user's explicit choice.
        if (string.IsNullOrWhiteSpace(Current.TimestampHotkey))
        {
            if (!string.IsNullOrWhiteSpace(Current.KeyboardHotkey))
            {
                // A keyboard hotkey was configured in the old format —
                // promote it to the new TimestampHotkey field. (This
                // replaces MButton with the keyboard combo, matching the
                // old app's "both fire the same action" behavior — but
                // since the new model only supports one hotkey, we pick
                // the keyboard one because the user explicitly set it.)
                Current.TimestampHotkey = Current.KeyboardHotkey;
            }
            else if (Current.MiddleMouseHotkeyEnabled)
            {
                Current.TimestampHotkey = HotkeyBinding.DefaultMouse.ToSettingsString();
            }
            else
            {
                Current.TimestampHotkey = HotkeyBinding.None.ToSettingsString();
            }

            // Persist the migration so we don't redo it next launch.
            try { Save(); } catch { /* ignore */ }
        }

        // Suffix migration: ensure the user always has at least one
        // suffix and an active selection. On first launch (or when
        // upgrading from a settings.json that predates the suffix
        // feature), seed the list with the default "done" entry.
        if (Current.Suffixes == null || Current.Suffixes.Count == 0)
        {
            Current.Suffixes = new List<SuffixEntry> { new SuffixEntry("done") };
            Current.ActiveSuffixText = "done";
            try { Save(); } catch { /* ignore */ }
        }
        else if (string.IsNullOrWhiteSpace(Current.ActiveSuffixText) ||
                 !Current.Suffixes.Any(s => string.Equals(s.Text, Current.ActiveSuffixText, StringComparison.OrdinalIgnoreCase)))
        {
            // Active suffix is missing or doesn't match any entry —
            // fall back to the first one in the list.
            Current.ActiveSuffixText = Current.Suffixes[0].Text;
            try { Save(); } catch { /* ignore */ }
        }

        // Automatic view switching became the default in 4.3, and a changed
        // default reaches nobody who already has a settings file: this setting
        // has been written back on every run since it existed, so every
        // upgrading install carries an explicit "false" that outranks it. The
        // result would be an app with no view switching and — Minimal and Full
        // having been removed in the same release — no way to reach the overlay
        // at all.
        //
        // Stamped rather than repeated, so this happens exactly once. A user
        // who turns it off after the upgrade keeps it off.
        if (Current.SettingsVersion < AutoSwitchOnByDefaultVersion)
        {
            Current.AutoSwitchViews = true;
            Current.SettingsVersion = AutoSwitchOnByDefaultVersion;
            try { Save(); } catch { /* ignore */ }
        }
    }

    public void Save()
    {
        try
        {
            // The settings dialog validates its own input, but commands and
            // migrations write here too — clamping on the way out means the
            // file on disk is always in range.
            ClampNumericSettings();

            var json = JsonSerializer.Serialize(Current, _jsonOptions);
            WriteAtomic(_path, json);

            // Only from a save that worked, and only from settings that were
            // themselves loaded rather than defaulted. The backup is the last
            // copy of everything the user has configured, and overwriting it
            // from a state that came out of a failed load is how a single bad
            // read turns into a permanent loss.
            if (!_loadedFromDefaults) WriteBackup(json);

            _saveFailed = false;
        }
        catch (Exception ex)
        {
            // Said once. A folder that is read-only, full, or held open by
            // something else fails every time — and settings live in memory
            // for the session, so without this the program behaves perfectly
            // all day and comes back tomorrow with nothing kept.
            if (!_saveFailed)
            {
                _saveFailed = true;
                SaveFailed?.Invoke(ex.Message);
            }
        }
    }

    /// <summary>
    /// Raised the first time a save fails, with the reason. Nothing is raised
    /// again until one succeeds.
    /// </summary>
    public event Action<string>? SaveFailed;

    /// <summary>Whether the last save attempt failed.</summary>
    private bool _saveFailed;

    /// <summary>
    /// Whether <see cref="Load"/> ended up with defaults rather than with
    /// something it read.
    /// </summary>
    private bool _loadedFromDefaults;

    /// <summary>
    /// Writes a file so that it is either entirely the old contents or
    /// entirely the new ones, never half of each.
    /// </summary>
    /// <remarks>
    /// File.WriteAllText is not one operation: it opens the file, truncates it
    /// to nothing, and then writes. Anything that interrupts the gap — a
    /// crash, the power, a scanner holding the handle, a full disk — leaves a
    /// settings.json that exists and will not parse. That is worse than no
    /// file at all, because the backup is only restored when the file is
    /// missing, so a torn one is read as "present but broken", quietly
    /// replaced with defaults, and the backup overwritten from those defaults
    /// the next time anything is changed.
    ///
    /// Writing beside it and renaming avoids the gap: the rename is atomic on
    /// NTFS, so a reader sees one version or the other.
    ///
    /// Flushed to disk before the rename rather than trusting the close. A
    /// rename that completes while the contents are still in the write cache
    /// is the same torn file by another route, just a rarer one.
    /// </remarks>
    private static void WriteAtomic(string path, string contents)
    {
        var temp = path + ".tmp";

        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(contents);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        // Replace keeps the destination's attributes and is atomic; it needs
        // the destination to exist, which it does not on the very first save.
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }

    /// <summary>
    /// Mirrors the settings just written to <see cref="_backupPath"/>, so a
    /// replaced program folder has something to restore from.
    /// </summary>
    /// <remarks>
    /// Written from the same JSON the real file got rather than copied from it
    /// afterwards: a copy would be a second read of a file that may already have
    /// been rewritten, and could capture a torn or newer state that never
    /// matched what this call saved.
    ///
    /// Its own try/catch, inside the caller's. %APPDATA% can be redirected,
    /// roamed, or locked down, and none of that is a reason for a settings save
    /// that has already succeeded to report failure — the backup is a
    /// convenience, and the file beside the executable is the real one.
    /// </remarks>
    private void WriteBackup(string json)
    {
        try
        {
            Directory.CreateDirectory(PortablePaths.BackupFolder);
            File.WriteAllText(_backupPath, json);
        }
        catch (Exception ex)
        {
            // The settings themselves are saved; this is a spare copy. But a
            // spare that has silently not been written for months is exactly
            // the thing somebody finds out about on the day they need it.
            Diagnostics.Swallowed("SettingsService.WriteBackup", ex);
        }
    }

    public void AddRecent(string videoPath)
    {
        if (string.IsNullOrWhiteSpace(videoPath)) return;
        Current.RecentVideos.RemoveAll(p => string.Equals(p, videoPath, StringComparison.OrdinalIgnoreCase));
        Current.RecentVideos.Insert(0, videoPath);
        if (Current.RecentVideos.Count > Current.MaxHistory)
            Current.RecentVideos = Current.RecentVideos.Take(Current.MaxHistory).ToList();
        Save();
    }

    /// <summary>
    /// Removes a single entry from the recent videos list (case-insensitive).
    /// Used when the user clicks a recent entry whose file no longer exists,
    /// or removes an entry manually from the File → Recent submenu.
    /// </summary>
    public bool RemoveRecent(string? videoPath)
    {
        if (string.IsNullOrWhiteSpace(videoPath)) return false;
        int removed = Current.RecentVideos.RemoveAll(p =>
            string.Equals(p, videoPath, StringComparison.OrdinalIgnoreCase));
        if (removed > 0) Save();
        return removed > 0;
    }

    /// <summary>
    /// Clears the entire recent videos list. Called by the
    /// "Clear recent list" entry in the File → Recent submenu.
    /// </summary>
    public void ClearRecents()
    {
        if (Current.RecentVideos.Count == 0) return;
        Current.RecentVideos.Clear();
        Save();
    }

    /// <summary>
    /// Returns the parsed timestamp hotkey from settings. Falls back to
    /// <see cref="HotkeyBinding.DefaultMouse"/> if the settings string
    /// is missing or unparseable, so the hotkey feature never breaks.
    /// </summary>
    public HotkeyBinding GetTimestampHotkey()
    {
        var raw = Current.TimestampHotkey;
        if (string.IsNullOrWhiteSpace(raw)) return HotkeyBinding.DefaultMouse;
        var parsed = HotkeyBinding.Parse(raw);
        // Parse() returns None on failure, but a missing string should
        // default to MButton, not disabled. Keep None if the user
        // explicitly chose "disabled".
        return parsed;
    }

    /// <summary>
    /// Persists a new timestamp hotkey binding.
    /// </summary>
    public void SetTimestampHotkey(HotkeyBinding binding)
    {
        Current.TimestampHotkey = binding.ToSettingsString();
        // Mirror into the legacy fields too so old code paths and any
        // external tooling reading settings.json still see a consistent
        // state. These fields are no longer used by the app itself.
        Current.MiddleMouseHotkeyEnabled = binding.Kind == HotkeyBinding.HotkeyKind.Mouse
            && binding.Mouse == HotkeyBinding.MouseButtonKind.MButton;
        Current.KeyboardHotkey = binding.Kind == HotkeyBinding.HotkeyKind.Keyboard
            ? binding.ToSettingsString()
            : null;
        Save();
    }

    /// <summary>
    /// Adds a folder shortcut. Returns true if added, false if it was
    /// already present (duplicates are silently ignored).
    /// </summary>
    public bool AddShortcut(string folderPath, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return false;
        var normalized = folderPath.TrimEnd('\\', '/') + "\\";
        if (Current.Shortcuts.Any(s => string.Equals(
                (s.Path ?? "").TrimEnd('\\', '/'), folderPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)))
            return false;
        Current.Shortcuts.Add(new ShortcutEntry(normalized, name));
        Save();
        return true;
    }

    /// <summary>
    /// Removes a folder shortcut by exact (case-insensitive) path match.
    /// Returns true if a shortcut was removed.
    /// </summary>
    public bool RemoveShortcut(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return false;
        int removed = Current.Shortcuts.RemoveAll(s => string.Equals(
            (s.Path ?? "").TrimEnd('\\', '/'), folderPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
        if (removed > 0) Save();
        return removed > 0;
    }

    /// <summary>
    /// Renames the shortcut whose path matches <paramref name="folderPath"/>
    /// (case-insensitive). Returns true if a shortcut was renamed.
    /// </summary>
    public bool RenameShortcut(string? folderPath, string newName)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return false;
        var trimmedName = (newName ?? "").Trim();
        if (string.IsNullOrEmpty(trimmedName)) return false;

        var entry = Current.Shortcuts.FirstOrDefault(s => string.Equals(
            (s.Path ?? "").TrimEnd('\\', '/'), folderPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
        if (entry == null) return false;

        entry.Name = trimmedName;
        Save();
        return true;
    }

    /// <summary>
    /// Replaces the current shortcut list with <paramref name="reordered"/>
    /// in the given order and persists. Used by the Manage Shortcuts dialog
    /// when the user drag-reorders the list.
    /// </summary>
    public void ReorderShortcuts(IEnumerable<ShortcutEntry> reordered)
    {
        Current.Shortcuts = reordered.ToList();
        Save();
    }

    /// <summary>
    /// Rewrites a saved filename pattern that still uses retired variable
    /// names.
    /// </summary>
    /// <remarks>
    /// <c>{index}</c> and <c>{index2}</c> shipped in 4.0 and were renamed to
    /// <c>{number}</c> and <c>{number2}</c> because nothing about "index2" said
    /// what made it different. <c>{suffix}</c> went the same way when the
    /// program settled on calling them tags.
    ///
    /// All three still expand, so this changes nothing about the filenames
    /// produced — it exists so the Settings box shows a pattern built from
    /// names that are actually in the list beneath it, rather than ones that
    /// quietly still work but are documented nowhere.
    /// </remarks>
    private void MigrateNameTemplate()
    {
        var template = Current.NameTemplate;
        if (string.IsNullOrEmpty(template)) return;

        var migrated = template;

        // Longest first: replacing {index} before {index2} would leave a "2".
        if (migrated.Contains("{index", StringComparison.Ordinal))
            migrated = migrated
                .Replace("{index2}", "{number2}", StringComparison.Ordinal)
                .Replace("{index}", "{number}", StringComparison.Ordinal);

        migrated = migrated.Replace("{suffix}", "{tag}", StringComparison.Ordinal);

        if (!string.Equals(migrated, template, StringComparison.Ordinal))
            Current.NameTemplate = migrated;
    }

    /// <summary>
    /// Puts Alt on the menu bar's toggle the first time, and never again.
    /// </summary>
    /// <seealso cref="AppSettings.SeededMenubarKey"/>
    private void SeedMenubarKey()
    {
        if (Current.SeededMenubarKey) return;

        Current.SeededMenubarKey = true;
        if (!Current.Keybindings.ContainsKey("ToggleMenubar"))
            Current.Keybindings["ToggleMenubar"] = "LeftAlt";
    }

    /// <summary>
    /// Forces every numeric setting into a range the app can actually work
    /// with. Called on load and again on save.
    /// </summary>
    private void ClampNumericSettings()
    {
        MigrateNameTemplate();
        SeedMenubarKey();

        // 1–65535 is the whole legal port space; anything outside it cannot be
        // what the user meant, so fall back rather than guess.
        if (Current.MpcWebInterfacePort is < 1 or > 65535)
            Current.MpcWebInterfacePort = 13579;

        // Below 1 the recent list is pointless; the File menu stops being a
        // menu somewhere above 50.
        Current.MaxHistory = Math.Clamp(Current.MaxHistory, 1, 50);

        // Nought lines would be a console showing nothing while claiming to
        // be open, and the file is what holds everything past five hundred.
        Current.ConsoleLogLines =
            Math.Clamp(Current.ConsoleLogLines, ConsoleLog.Fewest, ConsoleLog.Keep);

        // Under half a second a toast cannot be read; over ten it is in the way.
        Current.ToastSeconds = Sane(Current.ToastSeconds, 0.5, 10.0, 2.2);

        // Fully transparent would be an invisible overlay reported as broken.
        Current.OverlayOpacity = Sane(Current.OverlayOpacity, 0.3, 1.0, 1.0);

        // Outside this the interface is either unreadable or will not fit.
        Current.UiScale = Sane(Current.UiScale, 0.75, 2.0, 1.0);

        // Fully transparent here would be a position wash nobody can see —
        // indistinguishable from the bar on/off setting doing the same thing
        // for a different reason, and reported as the bar having stopped
        // working rather than as the slider someone actually moved.
        Current.SeekbarOpacity = Sane(Current.SeekbarOpacity, 0.1, 1.0, 0.5);

        // Zero is a real answer here — it is how the setting says "no fade" —
        // so the floor is zero rather than a minimum length.
        Current.FadeSeconds = Sane(Current.FadeSeconds, 0, 10.0, 0.5);

        // A window position that is not a position. Dropped rather than
        // corrected: there is no sensible place to move a window to on its
        // behalf, and the next close writes a real one.
        if (Current.MainWindowPlacement is { } p &&
            !(IsReal(p.Left) && IsReal(p.Top) && IsReal(p.Width) && IsReal(p.Height)))
            Current.MainWindowPlacement = null;
    }

    /// <summary>
    /// A number brought into range, with one that is not a number replaced
    /// outright.
    /// </summary>
    /// <remarks>
    /// Math.Clamp is not enough on its own: every comparison against NaN is
    /// false, so Clamp hands NaN straight back. That is how a window position
    /// of NaN reached the serializer, which cannot write it — and because the
    /// whole file is written in one call, one unwritable number meant nothing
    /// was saved at all, for the rest of the session, in silence.
    ///
    /// So the floor here is not the range but the type: anything that is not
    /// a finite number is replaced by the default rather than clamped towards
    /// it, since there is no direction to clamp a NaN in.
    /// </remarks>
    private static double Sane(double value, double min, double max, double fallback) =>
        IsReal(value) ? Math.Clamp(value, min, max) : fallback;

    private static bool IsReal(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    // ------------------------------------------------------------------
    // Derived settings
    // ------------------------------------------------------------------

    /// <summary>
    /// ffmpeg output flags for the configured quality, used wherever video is
    /// actually re-encoded.
    /// </summary>
    /// <remarks>
    /// Rate control only; which encoder those flags belong to is
    /// <see cref="Current"/>'s <see cref="AppSettings.VideoEncoder"/>, and the
    /// two must be applied together — a CRF handed to NVENC is rejected
    /// outright. Returned without a trailing space; callers join with one.
    /// </remarks>
    public string GetQualityArgs() =>
        VideoEncoders.QualityArgsFor(Current.VideoEncoder, Current.Quality);

    /// <summary>Poll interval for the MPC-HC watcher.</summary>
    public TimeSpan GetPollInterval() => Current.PollSpeed switch
    {
        PollSpeed.Responsive => TimeSpan.FromMilliseconds(150),
        PollSpeed.Light => TimeSpan.FromMilliseconds(750),
        _ => TimeSpan.FromMilliseconds(300)
    };

    // ------------------------------------------------------------------
    // Output format
    // ------------------------------------------------------------------

    /// <summary>
    /// The container merge, trim, split and convert write. Always returns a
    /// usable format — an unknown key resolves to MP4.
    /// </summary>
    public VideoFormats.Format GetDefaultVideoFormat() =>
        VideoFormats.FromKey(Current.DefaultVideoFormat);

    /// <summary>Persists the default output container by key.</summary>
    public void SetDefaultVideoFormat(string? key)
    {
        Current.DefaultVideoFormat = VideoFormats.FromKey(key).Key;
        Save();
    }

    // ------------------------------------------------------------------
    // Suffix management
    // ------------------------------------------------------------------

    /// <summary>
    /// Returns the active suffix text. Falls back to the first entry's
    /// text if <see cref="AppSettings.ActiveSuffixText"/> is unset or
    /// doesn't match any entry, or to <c>"done"</c> if the list is empty.
    /// Empty when <see cref="AppSettings.UseNamingTag"/> is off, which is the
    /// one case a caller has to expect nothing from.
    /// </summary>
    public string GetActiveSuffixText() => Current.ResolveActiveSuffixText();

    /// <summary>Every tag a name should carry, in Manage tags order.</summary>
    public IReadOnlyList<string> GetActiveSuffixTexts() => Current.ResolveActiveSuffixTexts();

    /// <summary>
    /// Turns one tag on or off.
    /// </summary>
    /// <remarks>
    /// Lighting the first one turns tagging back on: asking for a tag by
    /// name is asking for tags.
    ///
    /// The set is seeded from the older single-tag field the first time
    /// anything is toggled, so switching a second tag on adds to the one
    /// already in use rather than replacing it.
    /// </remarks>
    public void ToggleSuffix(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        var match = Current.Suffixes.FirstOrDefault(s =>
            string.Equals(s.Text, text, StringComparison.OrdinalIgnoreCase));

        if (match is null) return;

        // What is on now, written down, so the first toggle does not throw
        // away a tag that was only ever recorded in the old field.
        if (Current.ActiveSuffixTexts.Count == 0)
            Current.ActiveSuffixTexts = Current.ResolveActiveSuffixTexts().ToList();

        var lit = Current.ActiveSuffixTexts;
        var at = lit.FindIndex(t => string.Equals(t, match.Text, StringComparison.OrdinalIgnoreCase));

        if (at >= 0)
        {
            lit.RemoveAt(at);

            // The last one off means no tag, said with the flag rather
            // than with an empty list. An empty list is also what a
            // settings file written before tags were switches looks like,
            // and that is read as "use the single tag recorded over
            // there" — so without this, unticking the last tag put it
            // straight back on and the tick could not be cleared at all.
            if (lit.Count == 0) Current.UseNamingTag = false;
        }
        else
        {
            lit.Add(match.Text);
            Current.UseNamingTag = true;
            Current.NameTemplate = Helpers.NameTemplate.WithTag(Current.NameTemplate);
        }

        Save();
    }

    /// <summary>
    /// Names files with this tag and no other.
    /// </summary>
    /// <remarks>
    /// What a single tag's toolbar button does, as against the menu's
    /// entries, which tick and untick. A button labelled with one tag
    /// says what the file will be called, so pressing it should make
    /// that true rather than adding to whatever else is on.
    /// </remarks>
    public void UseOnlySuffix(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        var match = Current.Suffixes.FirstOrDefault(s =>
            string.Equals(s.Text, text, StringComparison.OrdinalIgnoreCase));

        if (match is null) return;

        Current.ActiveSuffixTexts = new List<string> { match.Text };
        Current.ActiveSuffixText = match.Text;
        Current.UseNamingTag = true;
        Current.NameTemplate = Helpers.NameTemplate.WithTag(Current.NameTemplate);
        Save();
    }

    /// <summary>
    /// Sets the active suffix by text (case-insensitive). The text must
    /// match an existing entry. Returns true if set successfully.
    /// </summary>
    /// <remarks>
    /// Turns tagging back on. Picking a tag by name is an unambiguous request for
    /// that tag, so needing to turn tags on first and then choose one would be a
    /// second step for something already said.
    ///
    /// The single-tag field, which <see cref="ActiveSuffixTexts"/> falls back
    /// to while nothing has been switched on. Nothing in the menu calls this
    /// now — every tag there is a switch — but a settings file written
    /// before that is read through it.
    /// </remarks>
    public bool SetActiveSuffix(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        var match = Current.Suffixes.FirstOrDefault(s =>
            string.Equals(s.Text, text, StringComparison.OrdinalIgnoreCase));

        if (match == null) return false;

        Current.ActiveSuffixText = match.Text;
        Current.ActiveSuffixTexts = new List<string> { match.Text };
        Current.UseNamingTag = true;

        // A tag picked is a tag wanted in the name, so the Output filename
        // pattern gets {tag} back if it was taken out.
        Current.NameTemplate = Helpers.NameTemplate.WithTag(Current.NameTemplate);
        Save();
        return true;
    }

    /// <summary>
    /// Switches every tag off, so output keeps the source's own name.
    /// </summary>
    public void ClearActiveSuffix()
    {
        Current.ActiveSuffixTexts.Clear();

        if (!Current.UseNamingTag) return;

        Current.UseNamingTag = false;
        Save();
    }

    /// <summary>
    /// Adds a new suffix. Returns true if added, false if the text was
    /// empty, invalid, or already present (duplicates are rejected).
    /// The caller is responsible for pre-validating (alphanumeric, ≤50 chars).
    /// </summary>
    public bool AddSuffix(string text)
    {
        var trimmed = (text ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        if (Current.Suffixes.Any(s => string.Equals(s.Text, trimmed, StringComparison.OrdinalIgnoreCase)))
            return false;
        Current.Suffixes.Add(new SuffixEntry(trimmed));
        Save();
        return true;
    }

    /// <summary>
    /// Removes a suffix by text (case-insensitive). If the removed suffix
    /// was the active one, the active selection falls back to the first
    /// remaining entry (or "done" if the list is now empty). Returns true
    /// if a suffix was removed.
    /// </summary>
    public bool RemoveSuffix(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int removed = Current.Suffixes.RemoveAll(s =>
            string.Equals(s.Text, text, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) return false;

        // Re-validate the active selection.
        if (string.IsNullOrWhiteSpace(Current.ActiveSuffixText) ||
            !Current.Suffixes.Any(s => string.Equals(s.Text, Current.ActiveSuffixText, StringComparison.OrdinalIgnoreCase)))
        {
            Current.ActiveSuffixText = Current.Suffixes.Count > 0
                ? Current.Suffixes[0].Text
                : "done";
        }

        // And off the toolbar, which names its tag buttons by the tag. A
        // layout left pointing at a deleted tag kept drawing the button: the
        // build drops unknown keys, but nothing rebuilt between the tag going
        // and the next launch.
        DropToolbarTag(text);

        Save();
        return true;
    }

    /// <summary>
    /// Takes a tag's button out of the saved toolbar layout.
    /// </summary>
    /// <remarks>
    /// By key, which is how the layout refers to everything — see
    /// <see cref="AppSettings.ToolbarOrder"/>. Nothing happens if the tag was
    /// not on the toolbar, which is the common case.
    /// </remarks>
    private void DropToolbarTag(string text) =>
        Current.ToolbarOrder.RemoveAll(
            k => string.Equals(k, "tag:" + text, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Renames a suffix by its current text (case-insensitive). Returns
    /// true if renamed. If the renamed suffix was the active one, the
    /// active selection is updated to the new text.
    /// </summary>
    public bool RenameSuffix(string? oldText, string newText)
    {
        if (string.IsNullOrWhiteSpace(oldText)) return false;
        var trimmed = (newText ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;

        // Reject if the new text collides with a different entry.
        if (Current.Suffixes.Any(s =>
            !string.Equals(s.Text, oldText, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(s.Text, trimmed, StringComparison.OrdinalIgnoreCase)))
            return false;

        var entry = Current.Suffixes.FirstOrDefault(s =>
            string.Equals(s.Text, oldText, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return false;

        bool wasActive = string.Equals(Current.ActiveSuffixText, entry.Text, StringComparison.OrdinalIgnoreCase);
        var previous = entry.Text;
        entry.Text = trimmed;
        if (wasActive) Current.ActiveSuffixText = trimmed;

        // The button carries the name, so the layout has to be renamed with
        // it. Left alone, the key would stop matching anything and a rename
        // would quietly take the button off the toolbar.
        RenameToolbarTag(previous, trimmed);

        Save();
        return true;
    }

    /// <summary>
    /// Points a tag's toolbar button at its new name.
    /// </summary>
    /// <inheritdoc cref="DropToolbarTag"/>
    public void RenameToolbarTag(string oldText, string newText)
    {
        var from = "tag:" + oldText;
        var to = "tag:" + newText;

        for (int i = 0; i < Current.ToolbarOrder.Count; i++)
            if (string.Equals(Current.ToolbarOrder[i], from, StringComparison.OrdinalIgnoreCase))
                Current.ToolbarOrder[i] = to;
    }

    /// <summary>
    /// Replaces the current suffix list with <paramref name="reordered"/>
    /// in the given order and persists. Used by the Manage Suffixes dialog
    /// when the user drag-reorders the list. Preserves the active selection
    /// (matched by text, case-insensitive).
    /// </summary>
    public void ReorderSuffixes(IEnumerable<SuffixEntry> reordered)
    {
        var wasActive = Current.ActiveSuffixText;
        Current.Suffixes = reordered.ToList();

        // Re-validate active after reorder.
        if (string.IsNullOrWhiteSpace(wasActive) ||
            !Current.Suffixes.Any(s => string.Equals(s.Text, wasActive, StringComparison.OrdinalIgnoreCase)))
        {
            Current.ActiveSuffixText = Current.Suffixes.Count > 0
                ? Current.Suffixes[0].Text
                : "done";
        }
        Save();
    }
}
