using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Saves as you go, everywhere except the Keybindings page.
/// </summary>
/// <remarks>
/// <para>
/// A setting is a single decision, already made by the time the box is
/// ticked, and asking for a second press to confirm the first is a step that
/// earns nothing. Every page but one now writes the moment a control is
/// touched, and the Save button is gone from them.
/// </para>
/// <para>
/// Keybindings is the exception, and keeps its button. A key is captured by
/// pressing it, so the page cannot tell a decision from a stray keystroke the
/// way a checkbox can; and one binding refused for clashing with another
/// leaves a half-made set that should not reach the file. The press is the
/// confirmation there.
/// </para>
/// <para>
/// A binding changed from the Advanced tab is still a binding, so the button
/// appears there too while one is outstanding. Without that the only way to
/// commit it would be a tab it was not changed on.
/// </para>
/// </remarks>
public partial class SettingsDialog
{
    /// <summary>
    /// Whether the caller should write the keybindings as well.
    /// </summary>
    /// <remarks>
    /// False for the saves that happen by themselves. The dialog keeps
    /// <see cref="Keybindings"/> current either way — the page reads its rows
    /// as they are edited — so this is what stops an auto-save carrying a
    /// half-finished set to disk along with the setting that triggered it.
    /// </remarks>
    public bool SaveKeybindings { get; private set; }

    /// <summary>Off until the window has finished filling itself in.</summary>
    private bool _autoSaveReady;

    /// <summary>
    /// How long the page has to sit still before the write happens.
    /// </summary>
    /// <remarks>
    /// Saving on the change itself made the window sticky to use. One click
    /// cost two walks of the whole control tree, a serialize of every setting
    /// in the program, and a file write that flushes to the physical disk
    /// before it returns — and a slider raises its change event on every
    /// pixel of the drag, so a single drag asked for all of that a hundred
    /// times over.
    ///
    /// Long enough to swallow a drag and a run of clicks, short enough that
    /// the write has happened before anybody could reach for the close
    /// button — and a close flushes a pending one anyway, so the only cost of
    /// being wrong about that is nothing at all.
    /// </remarks>
    private static readonly TimeSpan AutoSaveIdle = TimeSpan.FromMilliseconds(400);

    private DispatcherTimer? _autoSaveTimer;

    /// <summary>Whether a keybinding is changed and not yet saved.</summary>
    private bool _keybindingsDirty;

    /// <summary>
    /// Hooks every control that carries a value, and shows or hides the Save
    /// button to match the page.
    /// </summary>
    private void TrackAutoSave()
    {
        // Same timing as the save-state snapshot: a window still writing its
        // own controls is not a user changing a setting.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            _autoSaveReady = true;
            ShowSaveForTab();

            AddHandler(ToggleButton.CheckedEvent,
                       new RoutedEventHandler((_, e) => AutoSave(e.OriginalSource)), true);
            AddHandler(ToggleButton.UncheckedEvent,
                       new RoutedEventHandler((_, e) => AutoSave(e.OriginalSource)), true);
            AddHandler(Selector.SelectionChangedEvent,
                       new SelectionChangedEventHandler((_, e) => AutoSave(e.OriginalSource)), true);
            AddHandler(RangeBase.ValueChangedEvent,
                       new RoutedPropertyChangedEventHandler<double>((_, e) => AutoSave(e.OriginalSource)), true);

            // Typed values on leaving the box, never per keystroke: a port on
            // its way to 8080 passes through 8, 80 and 808, and none of those
            // is a setting anybody chose.
            AddHandler(LostFocusEvent, new RoutedEventHandler((_, e) =>
            {
                if (e.OriginalSource is TextBox) AutoSave(e.OriginalSource);
            }), true);
        });

        SettingsTabs.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, SettingsTabs)) ShowSaveForTab();
        };

        KeybindingsEdited += () =>
        {
            _keybindingsDirty = true;
            ShowSaveForTab();
        };

        Closing += (_, _) => FlushAutoSave();
    }

    /// <summary>
    /// Writes the settings, unless the change was to a keybinding.
    /// </summary>
    private void AutoSave(object? source)
    {
        if (!_autoSaveReady) return;

        // A scrollbar is a RangeBase like a slider, so scrolling a page raises
        // the same ValueChanged. It changes no setting.
        if (source is ScrollBar) return;
        if (source is DependencyObject d && KeybindingsTab.IsAncestorOf(d)) return;

        // Restarted rather than left to run, so a burst of changes is one
        // write at the end of it instead of one write each.
        _autoSaveTimer ??= Pending();
        _autoSaveTimer.Stop();
        _autoSaveTimer.Start();
    }

    private DispatcherTimer Pending()
    {
        var timer = new DispatcherTimer { Interval = AutoSaveIdle };
        timer.Tick += (_, _) => FlushAutoSave();
        return timer;
    }

    /// <summary>Writes a pending change now, if there is one.</summary>
    /// <remarks>
    /// Called by the timer, and by the window on its way out: a setting
    /// changed and the window shut inside the idle window would otherwise be
    /// the one change that never reached the file.
    /// </remarks>
    private void FlushAutoSave()
    {
        if (_autoSaveTimer is not { IsEnabled: true }) return;

        _autoSaveTimer.Stop();
        Commit(fromSaveButton: false);
    }

    /// <summary>
    /// The Save button is for keybindings, so it is there when they are.
    /// </summary>
    private void ShowSaveForTab()
    {
        if (SaveButton is null) return;

        var onKeybindings = ReferenceEquals(SettingsTabs.SelectedItem, KeybindingsTab);

        SaveButton.Visibility = onKeybindings || _keybindingsDirty
            ? Visibility.Visible
            : Visibility.Collapsed;
    }
}
