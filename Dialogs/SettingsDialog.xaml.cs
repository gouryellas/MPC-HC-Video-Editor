using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// The File ▸ Settings window.
/// </summary>
/// <remarks>
/// Writes as you go: touching a control reads the page into the properties
/// below and hands them to the caller, which pushes them into
/// <see cref="SettingsService"/>. The dialog itself never saves, which keeps
/// persistence and the ViewModel's own reaction to a changed setting in one
/// place. Keybindings are the exception and wait for the Save button — see
/// SettingsDialog.AutoSave.cs.
///
/// Numeric fields are validated on Save rather than while typing. Rejecting
/// keystrokes makes a box that cannot be cleared and retyped, and every value
/// here is also clamped by <see cref="SettingsService"/> on the way to disk —
/// so the check is about telling the user, not about protecting the file.
/// </remarks>
public partial class SettingsDialog : Window
{
    /// <summary>Chosen container, as a <see cref="VideoFormats.Format.Key"/>.</summary>
    public string VideoFormatKey { get; private set; }

    public bool AutoSwitchViews { get; private set; }
    public CleanupMode DeleteOriginalVideo { get; private set; }
    public CleanupMode DeleteBookmarksFile { get; private set; }
    public bool DeleteToRecycleBin { get; private set; }
    public EncodingQuality Quality { get; private set; }
    public CollisionPolicy OnNameCollision { get; private set; }
    public PollSpeed PollSpeed { get; private set; }
    public int MpcWebInterfacePort { get; private set; }

    /// <summary>
    /// Whether to read the port out of MPC-HC's own settings rather than use
    /// <see cref="MpcWebInterfacePort"/>.
    /// </summary>
    public bool AutoDetectMpcWebInterface { get; private set; }
    public string FfmpegFolder { get; private set; }
    public bool ToastsEnabled { get; private set; }

    /// <summary>Whether a finished operation makes a sound.</summary>
    public bool CompletionSound { get; private set; }

    /// <summary>Whether the toolbar is drawn as icons with no labels.</summary>
    /// <summary>
    /// Shows the two toolbar boxes as they are ticked, before Save.
    /// </summary>
    /// <remarks>
    /// Both of them change how every button in the toolbar is drawn, and the
    /// toolbar is in full view behind this window — so describing the change
    /// in a sentence and then asking the user to commit to it, close the
    /// dialog and look, was the long way round to a question answered by
    /// ticking the box.
    ///
    /// Assigned by the caller after construction, which is also what keeps the
    /// seeding below quiet: it ticks the boxes to match the saved settings
    /// while this is still null.
    /// </remarks>
    public Action<bool, bool>? PreviewToolbarIcons { get; init; }

    private void ToolbarIcons_Changed(object sender, RoutedEventArgs e) =>
        PreviewToolbarIcons?.Invoke(SmallIconsCheck.IsChecked == true,
                                    FlatIconsCheck.IsChecked == true);

    /// <summary>
    /// Called with the new answer whenever "Use chapter names" is clicked, so
    /// the name column appears and disappears on the list behind this window.
    /// </summary>
    /// <remarks>
    /// Shows the column and nothing else. Turning the setting off for real
    /// clears every name, hand-written ones included, and writes the bookmark
    /// file — none of which a preview may do, since this dialog can still be
    /// cancelled. The names themselves are made and cleared on Save.
    ///
    /// Assigned by the caller after construction, which keeps the seeding
    /// below quiet: it ticks the box while this is still null.
    /// </remarks>
    public Action<bool>? PreviewChapterNames { get; init; }

    private void ChapterNames_Changed(object sender, RoutedEventArgs e) =>
        PreviewChapterNames?.Invoke(UseChapterNamesCheck.IsChecked == true);

    public bool SmallButtonIcons { get; private set; }

    /// <summary>Whether the toolbar's buttons are drawn without their chrome.</summary>
    public bool FlatButtonIcons { get; private set; }

    /// <summary>Whether the seekbar — timeline, position and length — is shown at all.</summary>
    public bool ShowSeekbar { get; private set; }

    /// <summary>Whether the waveform is drawn behind the seekbar.</summary>
    public bool ShowSeekbarWaveform { get; private set; }

    /// <summary>Whether a video with no bookmarks is checked for orphaned ones.</summary>
    public bool SyncBookmarksOnLoad { get; private set; }

    /// <summary>Whether the startup update check runs.</summary>
    public bool CheckForUpdates { get; private set; }

    /// <summary>Whether opening a video also starts it in the player.</summary>
    public bool OpenPlaysInPlayer { get; private set; }

    /// <summary>Whether ranges are named, and the names shown for editing.</summary>
    public bool UseChapterNames { get; private set; }
    public double ToastSeconds { get; private set; }
    public bool RememberSaveToFolder { get; private set; }
    public RunMode RunMode { get; private set; }
    public bool AllowMultipleInstances { get; private set; }
    public OverlayCorner OverlayCorner { get; private set; }
    public double OverlayOpacity { get; private set; }

    /// <summary>The interface scale, 1 being 100%.</summary>
    public double UiScale { get; private set; }

    /// <summary>The scale Cancel and closing go back to: the last saved one.</summary>
    private double _originalUiScale;

    /// <summary>Whether the overlay's timestamps seek when clicked.</summary>
    public int MaxHistory { get; private set; }

    /// <summary>
    /// True when the user changed the ffmpeg folder, so the caller can say a
    /// restart is needed rather than leaving them wondering why nothing moved.
    /// </summary>
    public bool FfmpegFolderChanged { get; private set; }

    /// <summary>Chosen H.264 encoder.</summary>
    public VideoEncoder VideoEncoder { get; private set; }

    /// <summary>Whether cuts are re-encoded to land on the exact frame.</summary>
    public bool PreciseCuts { get; private set; }

    /// <summary>
    /// Whether an exact cut re-encodes only up to the next keyframe and copies
    /// the rest. Only meaningful alongside <see cref="PreciseCuts"/>.
    /// </summary>
    public bool SmartCuts { get; private set; }

    /// <summary>Whether written clips are brought to a common loudness.</summary>
    public bool NormalizeAudio { get; private set; }

    /// <summary>Seconds of fade the Fade button applies.</summary>
    public double FadeSeconds { get; private set; } = 0.5;

    /// <summary>Pattern for output filenames.</summary>
    public string NameTemplate { get; private set; } = Helpers.NameTemplate.Default;

    /// <summary>Chosen color theme.</summary>
    public string ThemeKey { get; private set; } = ThemePalette.Graphite.Key;

    /// <summary>Whether the theme follows Windows' own light/dark setting instead.</summary>
    public bool FollowSystemTheme { get; private set; }

    /// <summary>
    /// The theme in force when the dialog opened, so Cancel can put it back.
    /// </summary>
    private string _originalThemeKey;

    /// <inheritdoc cref="_originalThemeKey"/>
    private bool _originalFollowSystemTheme;

    private readonly string _originalFfmpegFolder;

    /// <summary>
    /// Used to ask this machine which GPU encoders actually work. Optional so
    /// the dialog can still be constructed without one; the hardware options
    /// simply stay unavailable.
    /// </summary>
    private readonly FFmpegService? _ffmpeg;

    /// <summary>
    /// The active naming tag, bracketed, for the filename preview and the
    /// variable list. Empty when no tag is selected.
    /// </summary>
    /// <remarks>
    /// No initial value: the constructor assigns it unconditionally from the
    /// settings, and the "[done]" that used to sit here was a default that
    /// could only ever be seen if that assignment stopped happening — which
    /// is to say, a wrong answer waiting for a mistake.
    /// </remarks>
    private readonly string _activeSuffix;

    public SettingsDialog(AppSettings current, bool autoSwitchViews, FFmpegService? ffmpeg = null)
    {
        InitializeComponent();

        _ffmpeg = ffmpeg;

        BuildLanguageRows();

        // The tag the filename preview should demonstrate. Read once here:
        // naming tags are managed under Options, not in this dialog, so it
        // cannot change while the dialog is open.
        //
        // Empty stays empty rather than becoming "[]": with None selected under
        // Options the tag is absent, and a preview showing bare brackets would
        // be demonstrating something the program never writes.
        var tag = current.ResolveActiveSuffixText();
        _activeSuffix = tag.Length == 0 ? string.Empty : $"[{tag}]";

        // Seed every control from the live settings. Nothing is bound: the
        // dialog must not write through to the real object before Save.
        VideoFormatKey = VideoFormats.FromKey(current.DefaultVideoFormat).Key;
        AutoSwitchViews = autoSwitchViews;
        DeleteOriginalVideo = current.DeleteOriginalVideo;
        DeleteBookmarksFile = current.DeleteBookmarksFile;
        DeleteToRecycleBin = current.DeleteToRecycleBin;
        Quality = current.Quality;
        VideoEncoder = current.VideoEncoder;
        PreciseCuts = current.PreciseCuts;
        SmartCuts = current.SmartCuts;
        NormalizeAudio = current.NormalizeAudio;
        FadeSeconds = current.FadeSeconds;
        NameTemplate = string.IsNullOrWhiteSpace(current.NameTemplate)
            ? Helpers.NameTemplate.Default
            : current.NameTemplate;
        OnNameCollision = current.OnNameCollision;
        PollSpeed = current.PollSpeed;
        MpcWebInterfacePort = current.MpcWebInterfacePort;
        AutoDetectMpcWebInterface = current.AutoDetectMpcWebInterface;
        FfmpegFolder = current.FfmpegFolder ?? "";
        ToastsEnabled = current.ToastsEnabled;
        CompletionSound = current.CompletionSound;
        SmallButtonIcons = current.SmallButtonIcons;
        FlatButtonIcons = current.FlatButtonIcons;
        ShowSeekbar = current.ShowSeekbar;
        ShowSeekbarWaveform = current.ShowSeekbarWaveform;
        ToastSeconds = current.ToastSeconds;
        CheckForUpdates = current.CheckForUpdates;
        OpenPlaysInPlayer = current.OpenPlaysInPlayer;
        UseChapterNames = current.UseChapterNames;
        RememberSaveToFolder = current.RememberSaveToFolder;
        RunMode = current.RunMode;
        AllowMultipleInstances = current.AllowMultipleInstances;
        OverlayCorner = current.OverlayCorner;
        OverlayOpacity = current.OverlayOpacity;
        UiScale = current.UiScale;
        _originalUiScale = Helpers.UiScale.Current;
        MaxHistory = current.MaxHistory;

        _originalFfmpegFolder = FfmpegFolder;

        ThemeKey = ThemePalette.FromKey(current.ThemeKey).Key;
        _originalThemeKey = ThemeKey;
        FollowSystemTheme = current.FollowSystemTheme;
        _originalFollowSystemTheme = FollowSystemTheme;
        ThemeCombo.ItemsSource = ThemePalette.All;
        ThemeCombo.DisplayMemberPath = nameof(ThemePalette.Display);
        ThemeCombo.SelectedItem = ThemePalette.FromKey(ThemeKey);
        ThemeCombo.IsEnabled = !FollowSystemTheme;
        FollowSystemThemeCheck.IsChecked = FollowSystemTheme;

        // Bind the format list by object so the selection round-trips as a
        // Format rather than a display string that would have to be parsed
        // back. DisplayMemberPath keeps the codec note visible in the list.
        FormatCombo.ItemsSource = VideoFormats.All;
        FormatCombo.DisplayMemberPath = nameof(VideoFormats.Format.Display);
        FormatCombo.SelectedItem = VideoFormats.FromKey(current.DefaultVideoFormat);

        AutoSwitchCheck.IsChecked = autoSwitchViews;
        ToastsCheck.IsChecked = current.ToastsEnabled;
        CompletionSoundCheck.IsChecked = current.CompletionSound;
        SmallIconsCheck.IsChecked = current.SmallButtonIcons;
        FlatIconsCheck.IsChecked = current.FlatButtonIcons;
        ShowSeekbarCheck.IsChecked = current.ShowSeekbar;
        SyncBookmarksCheck.IsChecked = current.SyncBookmarksOnLoad;
        ShowSeekbarWaveformCheck.IsChecked = current.ShowSeekbarWaveform;
        CheckForUpdatesCheck.IsChecked = current.CheckForUpdates;
        OpenPlaysCheck.IsChecked = current.OpenPlaysInPlayer;
        UseChapterNamesCheck.IsChecked = current.UseChapterNames;
        RememberSaveToCheck.IsChecked = current.RememberSaveToFolder;

        ToastSecondsBox.Text = current.ToastSeconds.ToString("0.#", CultureInfo.CurrentCulture);
        MaxHistoryBox.Text = current.MaxHistory.ToString(CultureInfo.CurrentCulture);
        PortBox.Text = current.MpcWebInterfacePort.ToString(CultureInfo.CurrentCulture);
        AutoDetectPortCheck.IsChecked = current.AutoDetectMpcWebInterface;
        RefreshDetectedPort();

        CutFast.IsChecked = !current.PreciseCuts;
        CutPrecise.IsChecked = current.PreciseCuts && !current.SmartCuts;
        CutSmart.IsChecked = current.PreciseCuts && current.SmartCuts;
        NormalizeAudioCheck.IsChecked = current.NormalizeAudio;
        FadeSecondsBox.Text = current.FadeSeconds.ToString("0.##", CultureInfo.CurrentCulture);
        NameTemplateBox.Text = NameTemplate;
        // Both lists demonstrate the tag actually in use, not the one this
        // program ships with.
        VariableList.ItemsSource = Helpers.NameTemplate.VariablesFor(_activeSuffix);
        TemplateExamples.ItemsSource = Helpers.NameTemplate.ExamplesFor(_activeSuffix);
        RefreshNameTemplatePreview();

        // The saved encoder is selected up front even if it turns out to be
        // unavailable — silently demoting someone's choice because a driver is
        // temporarily missing would lose the setting on the next Save.
        Pick(current.VideoEncoder);
        _ = ProbeEncodersAsync();
        FfmpegBox.Text = FfmpegFolder;

        Pick(current.DeleteOriginalVideo, VideoNever, VideoAsk, VideoAlways);
        Pick(current.DeleteBookmarksFile, CsvNever, CsvAsk, CsvAlways);

        RecycleBinCheck.IsChecked = current.DeleteToRecycleBin;
        RecycleBinCheck.Checked += (_, _) => ShowRecycleBinWarning();
        RecycleBinCheck.Unchecked += (_, _) => ShowRecycleBinWarning();
        ShowRecycleBinWarning();

        (current.Quality switch
        {
            EncodingQuality.Fast => QualityFast,
            EncodingQuality.High => QualityHigh,
            _ => QualityBalanced
        }).IsChecked = true;

        (current.OnNameCollision switch
        {
            CollisionPolicy.Increment => CollisionIncrement,
            CollisionPolicy.Overwrite => CollisionOverwrite,
            _ => CollisionAsk
        }).IsChecked = true;

        (current.PollSpeed switch
        {
            PollSpeed.Responsive => PollResponsive,
            PollSpeed.Light => PollLight,
            _ => PollBalanced
        }).IsChecked = true;

        (current.RunMode == RunMode.SystemTray ? ModeTray : ModeApplication).IsChecked = true;

        (current.AllowMultipleInstances ? InstanceMultiple : InstanceSingle).IsChecked = true;

        (current.OverlayCorner switch
        {
            OverlayCorner.TopLeft => CornerTopLeft,
            OverlayCorner.BottomRight => CornerBottomRight,
            OverlayCorner.BottomLeft => CornerBottomLeft,
            _ => CornerTopRight
        }).IsChecked = true;

        OpacitySlider.Value = Math.Clamp(current.OverlayOpacity, 0.3, 1.0);
        OpacitySlider.ValueChanged += (_, _) => ShowOpacity();
        ShowOpacity();

        UiScaleSlider.Value = Math.Clamp(current.UiScale, Helpers.UiScale.Minimum, Helpers.UiScale.Maximum);
        ShowUiScale();
        // Applied when the drag ends, not during it: rescaling the window
        // moves the slider under the pointer, and the thumb would chase it.
        // A click on the track or an arrow key applies at once.
        var dragging = false;
        UiScaleSlider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragStartedEvent,
            new System.Windows.Controls.Primitives.DragStartedEventHandler((_, _) => dragging = true));
        UiScaleSlider.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,
            new System.Windows.Controls.Primitives.DragCompletedEventHandler((_, _) =>
            {
                dragging = false;
                Helpers.UiScale.Set(UiScaleSlider.Value);
            }));
        UiScaleSlider.ValueChanged += (_, _) =>
        {
            ShowUiScale();
            if (!dragging) Helpers.UiScale.Set(UiScaleSlider.Value);
        };

        ShowFfmpegStatus();
        FfmpegBox.TextChanged += (_, _) => ShowFfmpegStatus();

        BuildKeybindingList(current.Keybindings, current.GlobalKeybindings);
        TrackSaveState();
        TrackAutoSave();
    }

    private void ShowUiScale() =>
        UiScaleValue.Text = $"{UiScaleSlider.Value * 100:0}%";

    private void ResetUiScale_Click(object sender, RoutedEventArgs e) => UiScaleSlider.Value = 1.0;

    private void ShowOpacity() =>
        OpacityValue.Text = $"{OpacitySlider.Value * 100:0}%";

    /// <summary>
    /// Shows the "permanently" warning only while the box is unchecked.
    /// </summary>
    /// <remarks>
    /// Kept out of sight in the safe state: a standing warning next to a
    /// setting that is behaving itself is noise, and noise is what stops the
    /// warning being read in the state that matters.
    /// </remarks>
    private void ShowRecycleBinWarning() =>
        RecycleBinWarning.Visibility = RecycleBinCheck.IsChecked == true
            ? Visibility.Collapsed
            : Visibility.Visible;

    /// <summary>
    /// Says whether the folder in the box actually holds ffmpeg, so a typo is
    /// visible here rather than at the first failed operation.
    /// </summary>
    private void ShowFfmpegStatus()
    {
        var folder = FfmpegBox.Text?.Trim() ?? "";

        if (string.IsNullOrEmpty(folder))
        {
            FfmpegStatus.Text = "";
            return;
        }

        try
        {
            var hasFfmpeg = File.Exists(Path.Combine(folder, "ffmpeg.exe"));
            var hasFfprobe = File.Exists(Path.Combine(folder, "ffprobe.exe"));

            FfmpegStatus.Text = (hasFfmpeg, hasFfprobe) switch
            {
                (true, true) => "✓ ffmpeg.exe and ffprobe.exe found",
                (true, false) => "⚠ ffmpeg.exe found, ffprobe.exe missing — durations will read as zero",
                (false, true) => "⚠ ffprobe.exe found, ffmpeg.exe missing — nothing will encode",
                _ => "⚠ neither ffmpeg.exe nor ffprobe.exe is in this folder"
            };
        }
        catch
        {
            // An unreadable path is the user's to fix; do not editorialise.
            FfmpegStatus.Text = "⚠ this folder could not be read";
        }
    }

    private static void Pick(CleanupMode mode, RadioButton never, RadioButton ask, RadioButton always)
    {
        // An unrecognized value lands on Keep — the option that cannot cost
        // the user a file.
        var chosen = mode switch
        {
            CleanupMode.Ask => ask,
            CleanupMode.Always => always,
            _ => never
        };
        chosen.IsChecked = true;
    }

    private static CleanupMode ReadCleanup(RadioButton ask, RadioButton always) =>
        always.IsChecked == true ? CleanupMode.Always
        : ask.IsChecked == true ? CleanupMode.Ask
        : CleanupMode.Never;

    /// <summary>
    /// One row per downloadable language: its name, whether it is on this
    /// machine and how many words it holds, and the button that changes that.
    /// </summary>
    private void BuildLanguageRows()
    {
        LanguageRows.Children.Clear();

        foreach (var pack in Translations.Packs)
        {
            var installed = Translations.IsInstalled(pack);

            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = pack.Name,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeService.Brush(nameof(ThemePalette.TextBody))
            };

            var status = new TextBlock
            {
                Text = installed
                    ? $"Installed, {Translations.CountEntries(pack):N0} words"
                    : "Not installed",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0),
                Foreground = ThemeService.Brush(installed
                    ? nameof(ThemePalette.StatusOk)
                    : nameof(ThemePalette.TextSecondary))
            };
            Grid.SetColumn(status, 1);

            var button = new Button
            {
                Content = installed ? "Remove" : "Download",
                MinWidth = 90,
                Tag = pack
            };
            button.Click += installed ? RemoveLanguage_Click : DownloadLanguage_Click;
            Grid.SetColumn(button, 2);

            row.Children.Add(name);
            row.Children.Add(status);
            row.Children.Add(button);
            LanguageRows.Children.Add(row);
        }
    }

    private async void DownloadLanguage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LanguagePack pack } button) return;

        button.IsEnabled = false;
        button.Content = "Downloading…";
        try
        {
            await Translations.DownloadAsync(pack);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Download " + pack.Name,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        BuildLanguageRows();
    }

    private void RemoveLanguage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LanguagePack pack }) return;

        try
        {
            Translations.Remove(pack);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Remove " + pack.Name,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        BuildLanguageRows();
    }

    private void OpenTranslations_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = Translations.EnsureUserFile();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Open translations.txt",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BrowseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select the folder containing ffmpeg.exe" };

        var current = FfmpegBox.Text?.Trim();
        if (!string.IsNullOrEmpty(current) && Directory.Exists(current))
            dlg.InitialDirectory = current;

        if (dlg.ShowDialog() == true)
            FfmpegBox.Text = dlg.FolderName;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Commit(fromSaveButton: true)) PlaySaveClick((FrameworkElement)sender);
    }

    /// <summary>
    /// Reads the page into the properties above and hands them to the caller.
    /// </summary>
    /// <param name="fromSaveButton">
    /// True for the Save button, which also commits the keybindings and says
    /// so on the button. False for the saves that happen by themselves, which
    /// leave the keybindings alone — see <see cref="SaveKeybindings"/>.
    /// </param>
    /// <remarks>
    /// A typed field that does not parse is complained about when Save was
    /// pressed, because somebody asked for the save and deserves to know it
    /// did not happen. An automatic save keeps the last good value for that
    /// one field and writes the rest: the alternative is a box reading 8 on
    /// the way to 8080 holding every other setting on the page hostage, or a
    /// complaint nobody asked for every time the pointer leaves it.
    /// </remarks>
    private bool Commit(bool fromSaveButton)
    {
        var loud = fromSaveButton;

        if (!TryReadInt(PortBox, "web interface port", 1, 65535, loud, MpcWebInterfacePort, out var port)) return false;
        if (!TryReadInt(MaxHistoryBox, "recent videos count", 1, 50, loud, MaxHistory, out var history)) return false;
        if (!TryReadDouble(ToastSecondsBox, "toast duration", 0.5, 10.0, loud, ToastSeconds, out var toastSeconds)) return false;
        // Zero is allowed: it is how the box says "no fade", and it agrees with
        // what the Fade button does when it turns one off.
        if (!TryReadDouble(FadeSecondsBox, "fade length", 0, 10.0, loud, FadeSeconds, out var fadeSeconds)) return false;

        VideoFormatKey = (FormatCombo.SelectedItem as VideoFormats.Format)?.Key
                         ?? VideoFormats.Default.Key;

        AutoSwitchViews = AutoSwitchCheck.IsChecked == true;
        ToastsEnabled = ToastsCheck.IsChecked == true;
        CompletionSound = CompletionSoundCheck.IsChecked == true;
        SmallButtonIcons = SmallIconsCheck.IsChecked == true;
        FlatButtonIcons = FlatIconsCheck.IsChecked == true;
        ShowSeekbar = ShowSeekbarCheck.IsChecked == true;
        SyncBookmarksOnLoad = SyncBookmarksCheck.IsChecked == true;
        ShowSeekbarWaveform = ShowSeekbarWaveformCheck.IsChecked == true;
        CheckForUpdates = CheckForUpdatesCheck.IsChecked == true;
        OpenPlaysInPlayer = OpenPlaysCheck.IsChecked == true;
        UseChapterNames = UseChapterNamesCheck.IsChecked == true;
        RememberSaveToFolder = RememberSaveToCheck.IsChecked == true;

        DeleteOriginalVideo = ReadCleanup(VideoAsk, VideoAlways);
        DeleteBookmarksFile = ReadCleanup(CsvAsk, CsvAlways);
        DeleteToRecycleBin = RecycleBinCheck.IsChecked == true;

        Quality = QualityFast.IsChecked == true ? EncodingQuality.Fast
                : QualityHigh.IsChecked == true ? EncodingQuality.High
                : EncodingQuality.Balanced;

        VideoEncoder = EncoderNvenc.IsChecked == true ? VideoEncoder.Nvenc
                     : EncoderQsv.IsChecked == true ? VideoEncoder.QuickSync
                     : EncoderAmf.IsChecked == true ? VideoEncoder.Amf
                     : VideoEncoder.Software;

        // Smart is an exact cut reached a cheaper way, so it is stored as
        // Precise plus a flag. A build that predates it reads the same file
        // as Precise, which is the nearest thing it knows how to do.
        SmartCuts = CutSmart.IsChecked == true;
        PreciseCuts = CutPrecise.IsChecked == true || SmartCuts;
        NormalizeAudio = NormalizeAudioCheck.IsChecked == true;
        FadeSeconds = fadeSeconds;

        // An empty box means the default, not an empty filename.
        var template = NameTemplateBox.Text?.Trim();
        NameTemplate = string.IsNullOrWhiteSpace(template) ? Helpers.NameTemplate.Default : template;

        OnNameCollision = CollisionIncrement.IsChecked == true ? CollisionPolicy.Increment
                        : CollisionOverwrite.IsChecked == true ? CollisionPolicy.Overwrite
                        : CollisionPolicy.Ask;

        PollSpeed = PollResponsive.IsChecked == true ? PollSpeed.Responsive
                  : PollLight.IsChecked == true ? PollSpeed.Light
                  : PollSpeed.Balanced;

        RunMode = ModeTray.IsChecked == true ? RunMode.SystemTray : RunMode.Application;

        AllowMultipleInstances = InstanceMultiple.IsChecked == true;

        OverlayCorner = CornerTopLeft.IsChecked == true ? OverlayCorner.TopLeft
                      : CornerBottomRight.IsChecked == true ? OverlayCorner.BottomRight
                      : CornerBottomLeft.IsChecked == true ? OverlayCorner.BottomLeft
                      : OverlayCorner.TopRight;

        MpcWebInterfacePort = port;
        AutoDetectMpcWebInterface = AutoDetectPortCheck.IsChecked == true;
        MaxHistory = history;
        ToastSeconds = toastSeconds;
        OverlayOpacity = OpacitySlider.Value;
        UiScale = Math.Round(UiScaleSlider.Value, 2);

        FfmpegFolder = FfmpegBox.Text?.Trim() ?? "";
        FfmpegFolderChanged = !string.Equals(FfmpegFolder, _originalFfmpegFolder,
                                             StringComparison.OrdinalIgnoreCase);

        FollowSystemTheme = FollowSystemThemeCheck.IsChecked == true;

        // Applied, and the window stays up. What was saved is now what
        // closing goes back to.
        SaveKeybindings = fromSaveButton;
        Saved?.Invoke();

        _originalThemeKey = ThemeKey;
        _originalFollowSystemTheme = FollowSystemTheme;
        _originalUiScale = UiScale;

        if (fromSaveButton)
        {
            _keybindingsDirty = false;
            ShowSaveForTab();
            MarkSaved();
        }
        else
        {
            // The page is now what was saved, which is all an automatic save
            // has to record. MarkSaved would also walk the tree a second
            // time, light the button green and hold a timer for three
            // seconds — for a button that is not on screen.
            MarkSavedQuietly();
        }

        return true;
    }

    /// <summary>
    /// Called by Save once the properties above hold what the dialog says, for
    /// the caller to write them. The window stays open.
    /// </summary>
    public Action? Saved { get; init; }

    /// <summary>A quick press-and-spring on the Save button, to show the save happened.</summary>
    private static void PlaySaveClick(FrameworkElement button)
    {
        button.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new System.Windows.Media.ScaleTransform(1, 1);
        button.RenderTransform = scale;

        var press = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(260)
        };
        press.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(
            0.9, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80))));
        press.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(
            1.0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)),
            new System.Windows.Media.Animation.BackEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = 0.6 }));

        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, press);
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, press);
    }

    /// <summary>
    /// Shows what the template produces for a made-up clip.
    /// </summary>
    /// <remarks>
    /// Live, because a template is otherwise guesswork until a batch has
    /// already been written under the wrong name.
    /// </remarks>
    private void RefreshNameTemplatePreview()
    {
        if (NameTemplatePreview is null) return;
        NameTemplatePreview.Text = "Example:  " + Helpers.NameTemplate.Preview(NameTemplateBox.Text, _activeSuffix);
    }

    private void NameTemplate_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
        => RefreshNameTemplatePreview();

    /// <summary>
    /// Applies the chosen theme straight away, so it can be judged rather than
    /// guessed at from a name.
    /// </summary>
    private void Theme_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ThemeCombo.SelectedItem is not ThemePalette palette) return;
        ThemeKey = palette.Key;
        ThemeService.Apply(palette);
    }

    /// <summary>
    /// Applied the moment it changes, same as the picker itself — switching it
    /// on previews Windows' current setting immediately, and switching it off
    /// goes straight back to whatever the picker above is set to rather than
    /// waiting for Save.
    /// </summary>
    private void FollowSystemTheme_Changed(object sender, RoutedEventArgs e)
    {
        FollowSystemTheme = FollowSystemThemeCheck.IsChecked == true;
        ThemeCombo.IsEnabled = !FollowSystemTheme;

        if (FollowSystemTheme)
            ThemeService.ApplyFromKey(SystemTheme.ResolveThemeKey());
        else if (ThemeCombo.SelectedItem is ThemePalette palette)
            ThemeService.Apply(palette);
    }

    /// <summary>
    /// Puts the previous theme back when the dialog is dismissed without
    /// saving. Covers Escape and the close button as well as Cancel, which is
    /// why it hangs off the window closing rather than a button.
    /// </summary>
    /// <remarks>
    /// Save leaves the window open and moves the baseline to what it saved,
    /// so this puts back the last save, or the theme from before the dialog
    /// opened if Save was never pressed.
    /// </remarks>
    protected override void OnClosed(EventArgs e)
    {
        var revertKey = _originalFollowSystemTheme ? SystemTheme.ResolveThemeKey() : _originalThemeKey;
        if (ThemeService.Current.Key != revertKey)
            ThemeService.ApplyFromKey(revertKey);

        Helpers.UiScale.Set(_originalUiScale);

        base.OnClosed(e);
    }

    /// <summary>
    /// Drops a variable into the box at the caret.
    /// </summary>
    /// <remarks>
    /// Typing <c>{number2}</c> by hand means getting the braces and the
    /// spelling right, and a typo now survives into the filename rather than
    /// being stripped. Clicking is both faster and impossible to misspell.
    /// </remarks>
    private void InsertVariable_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string token }) return;

        var caret = NameTemplateBox.CaretIndex;
        var text = NameTemplateBox.Text ?? string.Empty;

        // Replace the selection when there is one, so a highlighted token can
        // be swapped for another in one click.
        var start = NameTemplateBox.SelectionLength > 0 ? NameTemplateBox.SelectionStart : caret;
        var length = NameTemplateBox.SelectionLength;

        NameTemplateBox.Text = text.Remove(start, length).Insert(start, token);
        NameTemplateBox.CaretIndex = start + token.Length;
        NameTemplateBox.Focus();
    }

    private void UseExample_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string template }) return;
        NameTemplateBox.Text = template;
        NameTemplateBox.CaretIndex = template.Length;
        NameTemplateBox.Focus();
    }

    private void ResetNameTemplate_Click(object sender, RoutedEventArgs e)
    {
        NameTemplateBox.Text = Helpers.NameTemplate.Default;
        RefreshNameTemplatePreview();
    }

    /// <summary>Selects the radio button for an encoder.</summary>
    private void Pick(VideoEncoder encoder)
    {
        EncoderSoftware.IsChecked = encoder == VideoEncoder.Software;
        EncoderNvenc.IsChecked    = encoder == VideoEncoder.Nvenc;
        EncoderQsv.IsChecked      = encoder == VideoEncoder.QuickSync;
        EncoderAmf.IsChecked      = encoder == VideoEncoder.Amf;
    }

    /// <summary>The radio button representing an encoder.</summary>
    private RadioButton ButtonFor(VideoEncoder encoder) => encoder switch
    {
        VideoEncoder.Nvenc     => EncoderNvenc,
        VideoEncoder.QuickSync => EncoderQsv,
        VideoEncoder.Amf       => EncoderAmf,
        _                      => EncoderSoftware
    };

    /// <summary>
    /// Asks this machine which GPU encoders actually run, and enables only
    /// those.
    /// </summary>
    /// <remarks>
    /// Each probe is a real encode of a fraction of a second, so this takes a
    /// moment per encoder and runs in the background rather than holding the
    /// dialog closed. The labels say "checking…" until an answer arrives, so a
    /// grayed-out option is never mistaken for a settled "no".
    /// </remarks>
    private async Task ProbeEncodersAsync()
    {
        foreach (var encoder in VideoEncoders.All)
        {
            if (encoder == VideoEncoder.Software) continue;

            var button = ButtonFor(encoder);
            var name = VideoEncoders.DisplayName(encoder);

            if (_ffmpeg is null)
            {
                button.Content = $"{name} — ffmpeg unavailable";
                continue;
            }

            bool ok;
            try { ok = await _ffmpeg.CanEncodeAsync(encoder); }
            catch { ok = false; }

            button.IsEnabled = ok;
            button.Content = ok ? name : $"{name} — not available on this machine";

            // A saved choice that no longer works must not stay selected, or
            // Save would write back an encoder that fails on the next job.
            if (!ok && button.IsChecked == true)
            {
                Pick(VideoEncoder.Software);
                button.Content = $"{name} — not available, switched to software";
            }
        }
    }

    /// <summary>
    /// Re-reads MPC-HC's settings and reflects them in the Player tab.
    /// </summary>
    /// <remarks>
    /// The manual port box stays enabled even while detection is on: it is
    /// still the fallback when nothing is found, so graying it out would hide
    /// the value that a portable or unusual install actually ends up using.
    /// </remarks>
    private void RefreshDetectedPort()
    {
        var auto = AutoDetectPortCheck.IsChecked == true;
        DetectedPortText.Text = auto
            ? MpcHcService.DescribeWebInterface()
            : "Detection is off — the port below is used as typed.";
    }

    private void AutoDetectPort_Changed(object sender, RoutedEventArgs e)
    {
        // Fires during InitializeComponent before the TextBlock exists.
        if (DetectedPortText is null) return;
        RefreshDetectedPort();
    }

    private bool TryReadInt(TextBox box, string what, int min, int max,
                           bool loud, int fallback, out int value)
    {
        if (int.TryParse(box.Text?.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out value)
            && value >= min && value <= max)
            return true;

        if (!loud) { value = fallback; return true; }

        Complain(box, what, $"{min} and {max}");
        return false;
    }

    private bool TryReadDouble(TextBox box, string what, double min, double max,
                              bool loud, double fallback, out double value)
    {
        if (double.TryParse(box.Text?.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value)
            && value >= min && value <= max)
            return true;

        if (!loud) { value = fallback; return true; }

        Complain(box, what, $"{min} and {max}");
        return false;
    }

    private void Complain(TextBox box, string what, string range)
    {
        MessageBox.Show(this,
            $"The {what} must be a number between {range}.",
            "Settings", MessageBoxButton.OK, MessageBoxImage.Warning);

        box.Focus();
        box.SelectAll();
    }
}
