namespace MpcHcVideoEditor.Services;

/// <summary>
/// A complete set of colors for the interface.
/// </summary>
/// <remarks>
/// <para>
/// Every color the XAML uses resolves to one of these names. The application
/// previously spelled out 55 distinct hex values across twelve files, which
/// meant a change of appearance was a find-and-replace exercise and a new
/// theme was not realistically possible at all.
/// </para>
/// <para>
/// Names describe the <em>role</em>, not the color — <c>Accent</c> rather than
/// <c>Teal</c> — because the whole point is that the value changes per theme
/// while the meaning does not.
/// </para>
/// </remarks>
/// <param name="Key">Stable identifier persisted in settings.json.</param>
/// <param name="Display">Shown in the settings dialog.</param>
/// <param name="IsLight">
/// Whether this is a light theme. The menu strip and a few controls follow the
/// system's own light chrome, so they need the opposite treatment.
/// </param>
/// <param name="FixedColors">
/// Whether the per-element colour pickers are refused. True for the themes
/// built out of gradients: those are a finish rather than a set of colours,
/// and a single flat colour dropped into the middle of one does not read as
/// a choice, it reads as a hole.
/// </param>
public sealed record ThemePalette(
    string Key,
    string Display,
    bool IsLight,

    // Surfaces, darkest to lightest.
    string TimelineTrack,
    string InsetBackground,
    string WindowBackground,
    string PanelBackground,
    string ControlBackground,
    string ControlHover,
    string RowHover,
    string RowSelected,

    // The menu strip, which sits on system chrome rather than the app's canvas.
    string MenuBarBackground,
    string MenuBarForeground,

    string BorderBrush,

    // Text, strongest to faintest.
    string TextPrimary,
    string TextBody,
    string TextDim,
    string TextSecondary,
    string TextMuted,

    // Accents and values.
    string Accent,
    string AccentBright,
    string PrimaryButton,
    string PrimaryButtonBorder,

    /// <summary>
    /// Playback position on the timeline, drawn over
    /// <see cref="TimelineTrack"/>.
    /// </summary>
    /// <remarks>
    /// Its own role rather than a second use of <see cref="PrimaryButton"/>,
    /// which is what it used to borrow. The two answer different questions — one
    /// is "which button commits the action", the other "where is the playhead" —
    /// and sharing a value meant the position could not be recolored without
    /// moving every primary button with it.
    ///
    /// Blue in every theme, and deliberately not drawn from the theme's accent:
    /// the cut marks are drawn on the same track in fixed colors — white, and
    /// red for one still waiting to be closed — so a position taking its color
    /// from the theme would eventually be handed one of them.
    /// </remarks>
    string TimelinePosition,

    /// <summary>
    /// Text sitting on <see cref="PrimaryButton"/> and the colored action
    /// buttons. A role rather than a literal "White", so a theme with a pale
    /// primary button is possible without hunting through the XAML.
    /// </summary>
    string OnAccent,
    string LinkBlue,
    string ValueYellow,
    string ValueGreen,
    string StatusOk,
    string StatusError,
    string StatusWarn,

    // Overlay windows, which float over the player and carry their own alpha.
    string OverlayBackground,
    string ToastBackground,

    // The icon, drawn from these rather than shipped per theme.
    string IconBackground,
    string IconBody,
    string IconDetail,

    bool FixedColors = false,

    /// <summary>
    /// Text on a button painted with <see cref="PrimaryButton"/>.
    /// </summary>
    /// <remarks>
    /// Its own role because <see cref="OnAccent"/> is not it. OnAccent is
    /// text on the accent, which in most themes is a bright colour, so it is
    /// usually dark — and the primary button is the accent darkened, so the
    /// pair came out dark on dark in seven themes. White suits every theme
    /// whose button is dark, which is all but one.
    /// </remarks>
    string OnPrimaryButton = "#FFFFFF")
{
    // The colored action buttons on the toolbar. The same four colors in every
    // theme, which is why they are here rather than on the constructor above.
    //
    // They are not decoration: each one is how its operation is found on a row
    // of buttons, and somebody who reaches for the olive one to split has to
    // learn the row again if it turns blue with the theme. The roles that do
    // vary are the ones describing a surface or a piece of text, which have to
    // suit the theme around them; a filled button carries its own background
    // and its own label, so it does not.
    //
    // Every label clears 6:1 against its button in all five themes, checked
    // against each theme's OnAccent rather than assuming white.
    public string MergeBackground => "#7A5320";
    public string MergeBorder => "#A87423";
    public string SplitBackground => "#4A5A2C";
    public string SplitBorder => "#5D7038";
    public string ConvertBackground => "#6B3A2E";
    public string ConvertBorder => "#8A4A3A";
    // Slate blue, and the only cool one of the four. It was a dark gold, which
    // put it a shade away from Merge on the same row — two warm browns telling
    // two unrelated operations apart. Merge, Split and Convert are amber, olive
    // and rust, close enough in temperature that a fourth warm color had
    // nowhere to sit.
    public string AudioBackground => "#3F5A8A";
    public string AudioBorder => "#5A7BB5";

    // ------------------------------------------------------------------
    // The operation families
    // ------------------------------------------------------------------

    /// <summary>
    /// What each family of operations is painted, before the user has said
    /// otherwise.
    /// </summary>
    /// <remarks>
    /// Grouped by what an operation acts on, because that is the question
    /// somebody scanning the row is asking. The colors used to be one per
    /// button, handed out as buttons were added, and by the end four operations
    /// were wearing another's color: thumbnails in Split's olive, resize in
    /// Convert's rust, GIF export in the audio blue.
    ///
    /// Three of the four are fixed. A filled button carries its own background
    /// and its own label, so it has no reason to follow the window — and the
    /// color is how the button is found on the row, which is not something to
    /// move when somebody changes theme.
    ///
    /// <see cref="OperationOther"/> is the exception, and deliberately: it is
    /// whichever of black and white the theme is not, so the quiet family is
    /// the plainest thing on screen either way rather than a fifth color.
    /// </remarks>
    public string OperationVideo => "#D9A82E";

    /// <inheritdoc cref="OperationVideo"/>
    public string OperationAudio => "#E07BA8";

    /// <inheritdoc cref="OperationVideo"/>
    public string OperationImage => "#255FA8";

    /// <inheritdoc cref="OperationVideo"/>
    public string OperationOther => IsLight ? "#141414" : "#F2F0EC";

    /// <summary>Text on the four buttons above.</summary>
    /// <remarks>
    /// White, and fixed like the buttons it sits on. Those four never inherited
    /// a foreground at all, so they took <see cref="TextPrimary"/> — near-white
    /// in a dark theme, which is why it went unnoticed, and near-black in a
    /// light one, where the labels turned into dark text on a dark button.
    ///
    /// Not <see cref="OnAccent"/>, which the dialogs use: that one changes with
    /// the theme because the button under it does. These backgrounds do not
    /// change, so neither should what is written on them.
    /// </remarks>
    public string OnOperation => "#FFFFFF";

    /// <summary>
    /// A purple, for a mark that has to be told apart from the green and
    /// the blue beside it.
    /// </summary>
    /// <remarks>
    /// Two values rather than five, as <see cref="OperationOther"/> has:
    /// the only thing this has to survive is the surface under it, and
    /// there are two kinds of those. A mid purple is legible on a dark
    /// panel and washed out on a pale one, so the light themes get a
    /// deeper one.
    /// </remarks>
    public string ValuePurple => IsLight ? "#6B3FA0" : "#B389E8";

    /// <summary>What the console's ordinary lines are written in.</summary>
    /// <remarks>
    /// White on a dark theme. A light one keeps its body text, because
    /// white on a pale panel cannot be read.
    /// </remarks>
    public string ConsoleText => IsLight ? TextBody : "#FFFFFF";

    /// <summary>The console's pink.</summary>
    public string ConsolePink => IsLight ? "#B0246F" : "#FF8AC4";

    /// <summary>The console's blue. <c>LinkBlue</c> is not blue in every theme.</summary>
    public string ConsoleBlue => IsLight ? "#1F5FB0" : "#6CA8F0";

    /// <summary>The console's orange, redder than its warning yellow.</summary>
    public string ConsoleOrange => IsLight ? "#B4530A" : "#FF9138";

    /// <summary>Text written straight onto <see cref="Accent"/>.</summary>
    /// <remarks>
    /// Not <see cref="OnAccent"/>, which is near-white in every theme because
    /// what wears it is <see cref="PrimaryButton"/> — a deliberately dark
    /// shade of the accent. The accent itself is a light color in three of the
    /// five themes, and near-white on it is barely there.
    ///
    /// Picked by how bright the accent actually is rather than by
    /// <see cref="IsLight"/>, which says what the window is, not what this one
    /// color is: Midnight is a dark theme carrying a pale cyan accent.
    /// </remarks>
    public string OnAccentFill => Brightness(Accent) > 0.18 ? "#141414" : "#FFFFFF";

    /// <summary>
    /// The footnote mark on a menu, which is the accent except where the
    /// accent cannot be seen against the menu.
    /// </summary>
    /// <remarks>
    /// The marks are drawn in <see cref="Accent"/> so they stand out from
    /// whatever surface they sit on. Black breaks that: its accent is white
    /// and its menu bar is #F5F5F5, so every mark in every menu went white on
    /// near-white and the whole convention vanished in that one theme.
    ///
    /// Compared by luminance rather than by <see cref="IsLight"/>, because
    /// what matters is these two colours against each other — Black is a dark
    /// theme with a light menu bar, which is exactly the case IsLight gets
    /// wrong. Below a quarter apart the accent is given up and the menu's own
    /// text colour is used: duller than the accent, but legible, which the
    /// accent was not.
    /// </remarks>
    public string MenuMark =>
        Math.Abs(Brightness(Accent) - Brightness(MenuBarBackground)) >= 0.25
            ? Accent
            : MenuBarForeground;

    /// <summary>
    /// Relative luminance, 0 to 1.
    /// </summary>
    /// <remarks>
    /// The sRGB definition, gamma and all. The flat average of the three
    /// channels is the obvious shortcut and gets this wrong where it matters:
    /// it reads a saturated blue as mid-bright and puts black on it.
    ///
    /// 0.18 is where black and white are equally readable, so either side of
    /// it is a real answer rather than a preference.
    /// </remarks>
    private static double Brightness(string hex)
    {
        if (hex.Length != 7 || hex[0] != '#') return 1;

        static double Channel(string hex, int at)
        {
            var value = Convert.ToInt32(hex.Substring(at, 2), 16) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        try
        {
            return 0.2126 * Channel(hex, 1) + 0.7152 * Channel(hex, 3) + 0.0722 * Channel(hex, 5);
        }
        catch
        {
            // A malformed hex gets the brighter answer, which is the one that
            // fails safe: dark text on whatever it turns out to be.
            return 1;
        }
    }

    /// <summary>Every theme, in the order the settings dialog lists them.</summary>
    /// <remarks>
    /// Computed on access rather than stored in a field. As a field initialized
    /// here it ran before the three palettes below were constructed — static
    /// initializers execute in declaration order — so it captured three nulls,
    /// which would have left the settings list empty and every lookup falling
    /// back to the default.
    ///
    /// Dark first, then light, each group in the order it was added. The
    /// settings dialog lists them exactly as they come out of here, so the two
    /// kinds are not interleaved — somebody picking a dark theme should not
    /// have to step over a light one to compare two of them.
    /// </remarks>
    public static IReadOnlyList<ThemePalette> All =>
        new[] { Graphite, Midnight, Obsidian, Black, Crimson, Moss, Fern,
                Orchid, Dusk, Rosewood, Harbor, Lagoon, Ember,
                ChromeTrim, Daylight, Parchment, Heirloom };

    /// <summary>
    /// Marks a gradient. Anything else in a palette slot is a plain colour.
    /// </summary>
    public const string GradientPrefix = "linear:";

    /// <summary>
    /// One colour standing for a palette value, gradient or not.
    /// </summary>
    /// <remarks>
    /// The middle stop, which for a chrome ramp is the bright band and reads
    /// as the colour of the metal. For the handful of places that paint with
    /// a Color rather than a Brush — an icon, a drawn range — and cannot take
    /// a gradient at all.
    /// </remarks>
    public static string SolidHex(string spec)
    {
        if (!spec.StartsWith(GradientPrefix, StringComparison.Ordinal)) return spec;

        var stops = spec[GradientPrefix.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (stops.Length == 0) return "#808080";

        var middle = stops[stops.Length / 2];
        var at = middle.IndexOf('@');
        return (at < 0 ? middle : middle[..at]).Trim();
    }

    /// <summary>Falls back to <see cref="Graphite"/> for an unknown key.</summary>
    public static ThemePalette FromKey(string? key) =>
        All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Graphite;

    /// <summary>Warm charcoal with an amber accent. The default.</summary>
    public static ThemePalette Graphite { get; } = new(
        Key: "graphite", Display: "Graphite — warm charcoal, amber accent", IsLight: false,
        TimelineTrack: "#141212", InsetBackground: "#151312",
        WindowBackground: "#1A1817", PanelBackground: "#221F1D",
        ControlBackground: "#332F2B", ControlHover: "#3E3934",
        RowHover: "#2C2823", RowSelected: "#5A4520",
        MenuBarBackground: "#F2EFEA", MenuBarForeground: "#221F1D",
        BorderBrush: "#3A3530",
        TextPrimary: "#EFEAE3", TextBody: "#DCD6CE", TextDim: "#C6BFB6",
        TextSecondary: "#A79E93", TextMuted: "#8A8076",
        Accent: "#E0A253", AccentBright: "#F2BE7C",
        PrimaryButton: "#8A5D22", PrimaryButtonBorder: "#B27B33",
        TimelinePosition: "#4A90D9",
        OnAccent: "#FFF6EA",
        LinkBlue: "#D8A96A", ValueYellow: "#E8C87E", ValueGreen: "#BFCF95",
        StatusOk: "#A9C98A", StatusError: "#E4736B", StatusWarn: "#E0A253",
        OverlayBackground: "#F01A1817", ToastBackground: "#FF171514",
        IconBackground: "#221F1D", IconBody: "#E0A253", IconDetail: "#C9853A");

    /// <summary>Cool blue-gray with a cyan accent.</summary>
    public static ThemePalette Midnight { get; } = new(
        Key: "midnight", Display: "Midnight — cool blue-gray, cyan accent", IsLight: false,
        TimelineTrack: "#0B1017", InsetBackground: "#0D131B",
        WindowBackground: "#0F151E", PanelBackground: "#161F2B",
        ControlBackground: "#233246", ControlHover: "#2C3E56",
        RowHover: "#1E2C3D", RowSelected: "#1F4E63",
        MenuBarBackground: "#EDF1F6", MenuBarForeground: "#161F2B",
        BorderBrush: "#2A3A50",
        TextPrimary: "#E3EBF5", TextBody: "#C7D3E3", TextDim: "#AFBCCE",
        TextSecondary: "#8FA3BC", TextMuted: "#6E819A",
        Accent: "#5AC8E0", AccentBright: "#86DCEE",
        PrimaryButton: "#1F5F7A", PrimaryButtonBorder: "#2E7E9E",
        TimelinePosition: "#4A9EE0",
        OnAccent: "#F0FAFD",
        LinkBlue: "#6FB3E8", ValueYellow: "#E8D48E", ValueGreen: "#9FD8B8",
        StatusOk: "#8FD4A8", StatusError: "#E8706E", StatusWarn: "#E8B366",
        OverlayBackground: "#F00F151E", ToastBackground: "#FF0C1119",
        IconBackground: "#161F2B", IconBody: "#5AC8E0", IconDetail: "#3E9DB5");

    /// <summary>Near-black neutral with a blue accent.</summary>
    /// <remarks>
    /// The darkest of the three darks, and the only one with no temperature to
    /// it: Graphite leans warm and Midnight leans blue, so a plain grey was the
    /// hole in the set. What separates it from Midnight is the surfaces rather
    /// than the accent — neutral grey against a blue-grey — so the two are told
    /// apart by the thing that covers most of the window.
    ///
    /// The accent is a cornflower blue, lighter and flatter than the playback
    /// position it shares the window with, and the index beside it is pushed
    /// towards sky so a row is not two shades of one color.
    /// </remarks>
    public static ThemePalette Obsidian { get; } = new(
        Key: "obsidian", Display: "Obsidian — near-black neutral, blue accent", IsLight: false,
        TimelineTrack: "#0A0A0C", InsetBackground: "#0D0D10",
        WindowBackground: "#121214", PanelBackground: "#1A1A1D",
        ControlBackground: "#27272C", ControlHover: "#32323A",
        RowHover: "#222228", RowSelected: "#24416B",
        MenuBarBackground: "#F0F0F3", MenuBarForeground: "#1A1A1D",
        BorderBrush: "#33333A",
        TextPrimary: "#ECECF0", TextBody: "#D6D6DC", TextDim: "#BFBFC7",
        TextSecondary: "#9999A2", TextMuted: "#7A7A84",
        Accent: "#6C9CF0", AccentBright: "#93B7F7",
        PrimaryButton: "#2B4C85", PrimaryButtonBorder: "#3C67AD",
        TimelinePosition: "#4A90D9",
        OnAccent: "#F2F6FF",
        LinkBlue: "#79CCEE", ValueYellow: "#E5CE85", ValueGreen: "#9ED9A8",
        StatusOk: "#86D19A", StatusError: "#E8706E", StatusWarn: "#E3B266",
        OverlayBackground: "#F0121214", ToastBackground: "#FF0F0F12",
        IconBackground: "#1A1A1D", IconBody: "#6C9CF0", IconDetail: "#4A74C4");

    /// <summary>Light surfaces with an indigo accent.</summary>
    public static ThemePalette Daylight { get; } = new(
        Key: "daylight", Display: "Daylight — light surfaces, indigo accent", IsLight: true,
        TimelineTrack: "#D8DCE6", InsetBackground: "#E9ECF2",
        WindowBackground: "#FAFBFD", PanelBackground: "#F2F3F7",
        ControlBackground: "#E4E7EE", ControlHover: "#D6DAE4",
        RowHover: "#E8EBF2", RowSelected: "#C9D4EE",
        MenuBarBackground: "#E8EAF0", MenuBarForeground: "#2B3040",
        BorderBrush: "#C9CDD8",
        TextPrimary: "#1B1E27", TextBody: "#2B3040", TextDim: "#3D4354",
        TextSecondary: "#5A6070", TextMuted: "#7B8190",
        Accent: "#3B4CA8", AccentBright: "#5566C4",
        PrimaryButton: "#3B4CA8", PrimaryButtonBorder: "#2E3D8C",
        TimelinePosition: "#2C6BB8",
        OnAccent: "#FFFFFF",
        LinkBlue: "#2C6BB8", ValueYellow: "#8A6A18", ValueGreen: "#3F6B2E",
        StatusOk: "#2E7D4F", StatusError: "#B3312C", StatusWarn: "#9A6708",
        OverlayBackground: "#F0FAFBFD", ToastBackground: "#FFFFFFFF",
        IconBackground: "#2B3040", IconBody: "#7C8CE0", IconDetail: "#5566C4");

    /// <summary>Sepia paper with a rust accent.</summary>
    /// <remarks>
    /// Properly tinted, not an off-white. It began as a cream a shade or two
    /// off Daylight's blue-white, and at a glance the two light themes looked
    /// like the same theme — which defeats having two. The paper is a real
    /// tan now, dark enough to read as a colour on its own.
    ///
    /// Rust rather than the teal it used to carry: a tinted paper needs an
    /// accent that holds against it, and teal on tan went muddy where it had
    /// been crisp on near-white.
    /// </remarks>
    public static ThemePalette Parchment { get; } = new(
        Key: "parchment", Display: "Parchment — sepia paper, rust accent", IsLight: true,
        TimelineTrack: "#C4B49A", InsetBackground: "#E0D2B8",
        WindowBackground: "#F0E4CC", PanelBackground: "#E6D7BB",
        ControlBackground: "#DCCAA8", ControlHover: "#CBB894",
        RowHover: "#E4D4B4", RowSelected: "#D4B894",
        MenuBarBackground: "#E2D2B2", MenuBarForeground: "#2C2318",
        BorderBrush: "#C0AC8C",
        TextPrimary: "#241C12", TextBody: "#2C2318", TextDim: "#413523",
        TextSecondary: "#5E4E36", TextMuted: "#7D6B4E",
        Accent: "#9C4A1E", AccentBright: "#B55826",
        PrimaryButton: "#9C4A1E", PrimaryButtonBorder: "#7A3916",
        TimelinePosition: "#2C6BB8",
        OnAccent: "#FFF6EC",
        LinkBlue: "#2C6BB8", ValueYellow: "#7A5A12", ValueGreen: "#3F6B2E",
        StatusOk: "#2E7D4F", StatusError: "#A82B26", StatusWarn: "#8A5A08",
        OverlayBackground: "#F0F0E4CC", ToastBackground: "#FFF4EAD6",
        IconBackground: "#2C2318", IconBody: "#C4692E", IconDetail: "#9C4A1E");

    /// <summary>Deep forest green with a pale gold accent.</summary>
    /// <remarks>
    /// The first theme whose surfaces are a colour rather than a neutral: the
    /// three dark themes before it were charcoal, blue-gray and near-black,
    /// which is three shades of the same idea. Gold rather than another green
    /// — an accent sharing the surface's hue stops reading as an accent.
    /// </remarks>
    public static ThemePalette Moss { get; } = new(
        Key: "moss", Display: "Moss — deep forest green, pale gold accent", IsLight: false,
        TimelineTrack: "#0D1410", InsetBackground: "#101912",
        WindowBackground: "#141F17", PanelBackground: "#1B2A1F",
        ControlBackground: "#283B2C", ControlHover: "#334A38",
        RowHover: "#223324", RowSelected: "#3F5A2E",
        MenuBarBackground: "#EDF2EC", MenuBarForeground: "#141F17",
        BorderBrush: "#31472F",
        TextPrimary: "#E9F0E6", TextBody: "#D4DED0", TextDim: "#BCC9B7",
        TextSecondary: "#9BAA96", TextMuted: "#7D8C79",
        Accent: "#D4C066", AccentBright: "#E8D685",
        PrimaryButton: "#6E6220", PrimaryButtonBorder: "#948334",
        TimelinePosition: "#5BA8D4",
        OnAccent: "#1A1F10",
        LinkBlue: "#8FC7A0", ValueYellow: "#DFD08A", ValueGreen: "#A8D49A",
        StatusOk: "#8FC97E", StatusError: "#E0756C", StatusWarn: "#D4C066",
        OverlayBackground: "#F0141F17", ToastBackground: "#FF121B15",
        IconBackground: "#1B2A1F", IconBody: "#D4C066", IconDetail: "#A89440");

    /// <summary>Dark violet with a magenta accent.</summary>
    public static ThemePalette Orchid { get; } = new(
        Key: "orchid", Display: "Orchid — dark violet, magenta accent", IsLight: false,
        TimelineTrack: "#120D1A", InsetBackground: "#16101F",
        WindowBackground: "#1C1526", PanelBackground: "#261D33",
        ControlBackground: "#372B48", ControlHover: "#443556",
        RowHover: "#2E2440", RowSelected: "#53306B",
        MenuBarBackground: "#F1ECF4", MenuBarForeground: "#1C1526",
        BorderBrush: "#423353",
        TextPrimary: "#EEE8F4", TextBody: "#DBD2E4", TextDim: "#C4B9D0",
        TextSecondary: "#A294B0", TextMuted: "#857791",
        Accent: "#CC6FBF", AccentBright: "#DF8CD4",
        PrimaryButton: "#7A3670", PrimaryButtonBorder: "#A14C94",
        TimelinePosition: "#6FA8DC",
        OnAccent: "#FFF2FC",
        LinkBlue: "#9D8FE0", ValueYellow: "#DDB36E", ValueGreen: "#9FCB92",
        StatusOk: "#8FC57F", StatusError: "#E86F7E", StatusWarn: "#DDA75E",
        OverlayBackground: "#F01C1526", ToastBackground: "#FF191322",
        IconBackground: "#261D33", IconBody: "#CC6FBF", IconDetail: "#9E4C93");

    /// <summary>Dark wine with a rose accent.</summary>
    /// <remarks>
    /// Red surfaces, which no other theme has — Graphite is warm but neutral,
    /// and its amber accent is the warmest thing in the set. The rose is kept
    /// well off the error red so a failure still reads as a failure.
    /// </remarks>
    public static ThemePalette Rosewood { get; } = new(
        Key: "rosewood", Display: "Rosewood — dark wine, rose accent", IsLight: false,
        TimelineTrack: "#170E11", InsetBackground: "#1B1014",
        WindowBackground: "#221518", PanelBackground: "#2E1D21",
        ControlBackground: "#412A2F", ControlHover: "#4F343A",
        RowHover: "#372428", RowSelected: "#66333C",
        MenuBarBackground: "#F4ECEE", MenuBarForeground: "#221518",
        BorderBrush: "#4C3236",
        TextPrimary: "#F2E8EA", TextBody: "#E0D1D4", TextDim: "#CBB8BC",
        TextSecondary: "#A99397", TextMuted: "#8B7579",
        Accent: "#D98A94", AccentBright: "#EBA4AD",
        PrimaryButton: "#84414A", PrimaryButtonBorder: "#A85A64",
        TimelinePosition: "#6FA8DC",
        OnAccent: "#2A1418",
        LinkBlue: "#C79AA8", ValueYellow: "#DFBE83", ValueGreen: "#A6C994",
        StatusOk: "#93C882", StatusError: "#F2615C", StatusWarn: "#E0A253",
        OverlayBackground: "#F0221518", ToastBackground: "#FF1F1316",
        IconBackground: "#2E1D21", IconBody: "#D98A94", IconDetail: "#AE606B");

    /// <summary>Deep teal with a coral accent.</summary>
    /// <remarks>
    /// Teal surfaces, which Midnight only gestures at — it is a blue-gray
    /// with a cyan accent, and the surface itself stays neutral. Coral for
    /// the accent, straight across the wheel from the surface, so it carries
    /// on a panel of its own colour family.
    /// </remarks>
    public static ThemePalette Harbor { get; } = new(
        Key: "harbor", Display: "Harbor — deep teal, coral accent", IsLight: false,
        TimelineTrack: "#071414", InsetBackground: "#09191A",
        WindowBackground: "#0D2122", PanelBackground: "#132E30",
        ControlBackground: "#1D4144", ControlHover: "#265053",
        RowHover: "#193A3C", RowSelected: "#2B5F57",
        MenuBarBackground: "#E9F2F2", MenuBarForeground: "#0D2122",
        BorderBrush: "#27494B",
        TextPrimary: "#E4F0EF", TextBody: "#CDDEDD", TextDim: "#B4C9C8",
        TextSecondary: "#92A8A7", TextMuted: "#768B8A",
        Accent: "#E8845F", AccentBright: "#F59E7D",
        PrimaryButton: "#8C4529", PrimaryButtonBorder: "#B45C3A",
        TimelinePosition: "#5FBFD4",
        OnAccent: "#1A0E09",
        LinkBlue: "#6FC3C9", ValueYellow: "#E3C57E", ValueGreen: "#8FCB9B",
        StatusOk: "#7FC68E", StatusError: "#F2695F", StatusWarn: "#E8A95F",
        OverlayBackground: "#F00D2122", ToastBackground: "#FF0B1C1D",
        IconBackground: "#132E30", IconBody: "#E8845F", IconDetail: "#B45C3A");

    /// <summary>Burnt umber with a pale sky accent.</summary>
    /// <remarks>
    /// Warm surfaces that are actually warm: Graphite is a neutral charcoal
    /// carrying a warm accent, where this is brown through and through. The
    /// accent goes cool for the same reason Harbor's goes warm — an accent
    /// agreeing with the surface stops being one.
    /// </remarks>
    public static ThemePalette Ember { get; } = new(
        Key: "ember", Display: "Ember — burnt umber, pale sky accent", IsLight: false,
        TimelineTrack: "#160E08", InsetBackground: "#1B110A",
        WindowBackground: "#23180F", PanelBackground: "#312216",
        ControlBackground: "#45301F", ControlHover: "#553C28",
        RowHover: "#3A2919", RowSelected: "#5E4322",
        MenuBarBackground: "#F3EEE8", MenuBarForeground: "#23180F",
        BorderBrush: "#4E3823",
        TextPrimary: "#F2E9DE", TextBody: "#DFD2C2", TextDim: "#C8B9A6",
        TextSecondary: "#A6957F", TextMuted: "#887866",
        Accent: "#7FC2DE", AccentBright: "#9BD5ED",
        PrimaryButton: "#2F5A6E", PrimaryButtonBorder: "#437B93",
        TimelinePosition: "#7FC2DE",
        OnAccent: "#0C1A20",
        LinkBlue: "#8FCBE2", ValueYellow: "#E2BE78", ValueGreen: "#A7C98C",
        StatusOk: "#95C87E", StatusError: "#E8736A", StatusWarn: "#E0A253",
        OverlayBackground: "#F023180F", ToastBackground: "#FF1E140D",
        IconBackground: "#312216", IconBody: "#7FC2DE", IconDetail: "#4A8CA8");

    /// <summary>True black with a white accent.</summary>
    /// <remarks>
    /// Black because the panel is black, not because it is nearly black:
    /// Obsidian is a near-black neutral with a blue accent and still paints
    /// every surface a shade of charcoal. Here the window is #000, which on
    /// an OLED panel is the pixel switched off, and the surfaces above it
    /// separate by a few points of grey rather than by colour.
    ///
    /// The accent is white, the only one in the set with no hue at all. A
    /// coloured accent would be the one warm or cool thing on an otherwise
    /// colourless screen and would set the theme's character by itself,
    /// which is the opposite of what is wanted here. Colour is left to the
    /// status readings, where it means something.
    /// </remarks>
    public static ThemePalette Black { get; } = new(
        Key: "black", Display: "Black — true black, white accent", IsLight: false,
        TimelineTrack: "#000000", InsetBackground: "#050505",
        WindowBackground: "#000000", PanelBackground: "#0C0C0C",
        ControlBackground: "#1A1A1A", ControlHover: "#262626",
        RowHover: "#141414", RowSelected: "#333333",
        MenuBarBackground: "#F5F5F5", MenuBarForeground: "#000000",
        BorderBrush: "#2E2E2E",
        TextPrimary: "#FFFFFF", TextBody: "#E6E6E6", TextDim: "#CFCFCF",
        TextSecondary: "#ABABAB", TextMuted: "#8A8A8A",
        Accent: "#FFFFFF", AccentBright: "#FFFFFF",
        PrimaryButton: "#2B2B2B", PrimaryButtonBorder: "#5A5A5A",
        TimelinePosition: "#FFFFFF",
        OnAccent: "#000000",
        LinkBlue: "#9FC4F0", ValueYellow: "#E8CE88", ValueGreen: "#9FD08F",
        StatusOk: "#7FC97E", StatusError: "#F2615C", StatusWarn: "#E8B45C",
        OverlayBackground: "#F0000000", ToastBackground: "#FF0A0A0A",
        IconBackground: "#0C0C0C", IconBody: "#FFFFFF", IconDetail: "#9A9A9A");

    /// <summary>Chrome furniture over dark glass.</summary>
    /// <remarks>
    /// The metal is kept to the things you press — the menu strip, the
    /// controls, the seekbar rail — and the panel the rows sit on stays dark
    /// and flat. Polished chrome everywhere is handsome and tiring; the text
    /// spends all day on the panel, and the panel is the one surface that
    /// should not shine.
    /// </remarks>
    public static ThemePalette ChromeTrim { get; } = new(
        Key: "chrome-trim", Display: "Chrome trim — metal over dark glass", IsLight: false,
        TimelineTrack: "linear:#2B3238@0,#8FA0AE@0.42,#C8D6E2@0.48,#3A444D@0.52,#9AA9B6@1",
        InsetBackground: "#13181C",
        WindowBackground: "#1B1F23",
        PanelBackground: "linear:#252B30@0,#1E2429@0.5,#2A3137@1",
        ControlBackground: "linear:#7E8B97@0,#EAF2F8@0.42,#FFFFFF@0.48,#8C99A6@0.52,#E3EBF2@1",
        ControlHover: "linear:#8E9BA7@0,#F7FBFF@0.42,#FFFFFF@0.48,#9BA8B4@0.52,#EEF4F9@1",
        RowHover: "#272E35",
        RowSelected: "linear:#2F4356@0,#24384A@0.5,#334A5E@1",
        MenuBarBackground: "linear:#B9C4CE@0,#F2F7FB@0.45,#FFFFFF@0.5,#A6B2BD@0.55,#D9E1E8@1",
        MenuBarForeground: "#12171C",
        BorderBrush: "#8A98A5",
        TextPrimary: "#EDF2F6", TextBody: "#DCE4EB", TextDim: "#C3CDD6",
        TextSecondary: "#95A2AD", TextMuted: "#78848E",
        Accent: "#CFE0EE", AccentBright: "#E6F0F8",
        PrimaryButton: "linear:#7E8B97@0,#EAF2F8@0.42,#FFFFFF@0.48,#8C99A6@0.52,#E3EBF2@1",
        PrimaryButtonBorder: "#7D8B98",
        TimelinePosition: "#CFE0EE",
        OnAccent: "#12171C",
        LinkBlue: "#9FC4F0", ValueYellow: "#E2C27C", ValueGreen: "#9FCB9B",
        StatusOk: "#7FC97E", StatusError: "#F2615C", StatusWarn: "#E8B45C",
        OverlayBackground: "#F01B1F23", ToastBackground: "#FF181C20",
        IconBackground: "#21262A", IconBody: "#CFE0EE", IconDetail: "#8A98A5",
        FixedColors: true,

        // The only theme whose primary button is a pale metal rather than a
        // darkened accent, so the only one that needs dark text on it.
        OnPrimaryButton: "#12171C");

    /// <summary>Dark fern with a bone accent.</summary>
    /// <remarks>
    /// Taken from a palette of #0F1F17, #1E3A2E, #3E5A3F, #8B7F67, #C7C8B8
    /// and #3D4337 — those six are the surfaces and the accent here, near
    /// enough unchanged. Greener and far more muted than Moss, which is a
    /// forest green lit by gold; this one has no bright colour in it at all
    /// and leans on the bone for its contrast.
    /// </remarks>
    public static ThemePalette Fern { get; } = new(
        Key: "fern", Display: "Fern — dark fern, bone accent", IsLight: false,
        TimelineTrack: "#0A1710", InsetBackground: "#0C1A13",
        WindowBackground: "#0F1F17", PanelBackground: "#1E3A2E",
        ControlBackground: "#3E5A3F", ControlHover: "#4C6B4C",
        RowHover: "#27452F", RowSelected: "#4A5A3C",
        MenuBarBackground: "#EDEFE8", MenuBarForeground: "#0F1F17",
        BorderBrush: "#3A5440",
        TextPrimary: "#E8EDE4", TextBody: "#D4DCCF", TextDim: "#C7C8B8",
        TextSecondary: "#A9B49F", TextMuted: "#8B9683",
        Accent: "#C7C8B8", AccentBright: "#DEDFD2",
        PrimaryButton: "#4A5A3C", PrimaryButtonBorder: "#6B7F55",
        TimelinePosition: "#8B7F67",
        OnAccent: "#141F15",
        LinkBlue: "#9FB9A4", ValueYellow: "#D6C68E", ValueGreen: "#A9C98F",
        StatusOk: "#8FC47E", StatusError: "#DE7068", StatusWarn: "#D8B162",
        OverlayBackground: "#F00F1F17", ToastBackground: "#FF0D1B14",
        IconBackground: "#1E3A2E", IconBody: "#C7C8B8", IconDetail: "#8B7F67");

    /// <summary>Deep lagoon with an amber accent.</summary>
    /// <remarks>
    /// From #071618, #0E3A4D, #1F7A7A, #6CC5B8, #E9F5EC and #F2B848. Harbor
    /// is also teal, but its surfaces sit at one depth and it takes a coral;
    /// this runs from near-black through a blue teal to a green one, and the
    /// amber is the single warm thing in it.
    /// </remarks>
    public static ThemePalette Lagoon { get; } = new(
        Key: "lagoon", Display: "Lagoon — deep teal, amber accent", IsLight: false,
        TimelineTrack: "#05100F", InsetBackground: "#081C1E",
        WindowBackground: "#071618", PanelBackground: "#0E3A4D",
        ControlBackground: "#124E5E", ControlHover: "#19677A",
        RowHover: "#113F4E", RowSelected: "#1F7A7A",
        MenuBarBackground: "#E9F5EC", MenuBarForeground: "#071618",
        BorderBrush: "#17596B",
        TextPrimary: "#E9F5EC", TextBody: "#D2E4DB", TextDim: "#BBD4CB",
        TextSecondary: "#93B1AC", TextMuted: "#78948F",
        Accent: "#F2B848", AccentBright: "#FFD06A",
        // Brighter than the usual "accent, darkened" this slot takes. The
        // status bar is painted with it across the whole window width, and
        // a dark gold that size against teal — near enough its complement —
        // reads as a dirty pane rather than a filled bar.
        PrimaryButton: "#B5831F", PrimaryButtonBorder: "#D9A639",
        TimelinePosition: "#6CC5B8",
        OnAccent: "#1A1205",
        LinkBlue: "#6CC5B8", ValueYellow: "#F2CE86", ValueGreen: "#8FD4A8",
        StatusOk: "#6CC58C", StatusError: "#EF6B62", StatusWarn: "#F2B848",
        OverlayBackground: "#F0071618", ToastBackground: "#FF061315",
        IconBackground: "#0E3A4D", IconBody: "#F2B848", IconDetail: "#6CC5B8");

    /// <summary>Cream paper with a wine accent.</summary>
    /// <remarks>
    /// From #5B0E2E, #6B6F45, #A9B08D, #D8C7B4, #F4EFE6 and #3E2A22 — the
    /// cream is the paper, the wine is the accent and the olive carries the
    /// readings. Warm like Parchment and nothing like it otherwise: Parchment
    /// is a tan with rust on it, this is a near-white with a very dark red.
    /// </remarks>
    public static ThemePalette Heirloom { get; } = new(
        Key: "heirloom", Display: "Heirloom — cream paper, wine accent", IsLight: true,
        TimelineTrack: "#C9BCA6", InsetBackground: "#E2D7C6",
        WindowBackground: "#F4EFE6", PanelBackground: "#EDE5D8",
        ControlBackground: "#D8C7B4", ControlHover: "#C7B29B",
        RowHover: "#E7DCCB", RowSelected: "#DCC4CC",
        MenuBarBackground: "#EAE1D2", MenuBarForeground: "#3E2A22",
        BorderBrush: "#C3B4A0",
        TextPrimary: "#2B1C16", TextBody: "#3E2A22", TextDim: "#54392D",
        TextSecondary: "#6E5443", TextMuted: "#8C7360",
        Accent: "#5B0E2E", AccentBright: "#78183E",
        PrimaryButton: "#5B0E2E", PrimaryButtonBorder: "#430A22",
        TimelinePosition: "#6B6F45",
        OnAccent: "#FBF6EF",
        LinkBlue: "#2C5F8A", ValueYellow: "#7A5A12", ValueGreen: "#4C5329",
        StatusOk: "#4C6B2E", StatusError: "#9B2520", StatusWarn: "#8A5A08",
        OverlayBackground: "#F0F4EFE6", ToastBackground: "#FFF8F4EC",
        IconBackground: "#3E2A22", IconBody: "#8E2449", IconDetail: "#5B0E2E");

    /// <summary>Near-black with a crimson accent.</summary>
    /// <remarks>
    /// The interface in the first reference: an almost colourless dark shell
    /// with one hot red running through it. Rosewood is a wine theme — its
    /// surfaces carry the red — where here the surfaces are neutral and the
    /// red appears only on what is live.
    /// </remarks>
    public static ThemePalette Crimson { get; } = new(
        Key: "crimson", Display: "Crimson — near-black, hot red accent", IsLight: false,
        TimelineTrack: "#0C0A0B", InsetBackground: "#100D0F",
        WindowBackground: "#141013", PanelBackground: "#1C171A",
        ControlBackground: "#2A2226", ControlHover: "#362B30",
        RowHover: "#231C20", RowSelected: "#4A1624",
        MenuBarBackground: "#F2EEEF", MenuBarForeground: "#141013",
        BorderBrush: "#342A2E",
        TextPrimary: "#F2EDEF", TextBody: "#DED5D8", TextDim: "#C6BBBF",
        TextSecondary: "#9E9296", TextMuted: "#80767A",
        Accent: "#C0203A", AccentBright: "#E03A54",
        PrimaryButton: "#8E1328", PrimaryButtonBorder: "#C0203A",
        TimelinePosition: "#C0203A",
        OnAccent: "#FFF0F2",
        LinkBlue: "#E06A7E", ValueYellow: "#DCB873", ValueGreen: "#9FC48F",
        StatusOk: "#79BE72", StatusError: "#FF5A5A", StatusWarn: "#E0A253",
        OverlayBackground: "#F0141013", ToastBackground: "#FF120F11",
        IconBackground: "#1C171A", IconBody: "#C0203A", IconDetail: "#8E1328");

    /// <summary>Night violet running to a sunset orange.</summary>
    /// <remarks>
    /// The purple-to-orange ramp in the references, read as surfaces at the
    /// dark end and the accent at the light one. Orchid is violet too, but
    /// its accent is a magenta from the same side of the wheel; the whole
    /// point of this one is the warm accent against the cold surface.
    /// </remarks>
    public static ThemePalette Dusk { get; } = new(
        Key: "dusk", Display: "Dusk — night violet, sunset orange accent", IsLight: false,
        TimelineTrack: "#120F1E", InsetBackground: "#171327",
        WindowBackground: "#1B1631", PanelBackground: "#272043",
        ControlBackground: "#3A2F5C", ControlHover: "#493C70",
        RowHover: "#302751", RowSelected: "#6B3A6A",
        MenuBarBackground: "#F0ECF5", MenuBarForeground: "#1B1631",
        BorderBrush: "#453868",
        TextPrimary: "#F2EBF2", TextBody: "#DED4E2", TextDim: "#C6B9CE",
        TextSecondary: "#A294B0", TextMuted: "#84768F",
        Accent: "#F2994A", AccentBright: "#FFB06A",
        PrimaryButton: "#9C5424", PrimaryButtonBorder: "#C76E32",
        TimelinePosition: "#C06C9E",
        OnAccent: "#1E1206",
        LinkBlue: "#A98CE0", ValueYellow: "#F2C98A", ValueGreen: "#A6CE94",
        StatusOk: "#86C87C", StatusError: "#EF6B7E", StatusWarn: "#F2994A",
        OverlayBackground: "#F01B1631", ToastBackground: "#FF18142B",
        IconBackground: "#272043", IconBody: "#F2994A", IconDetail: "#C06C9E");

}
