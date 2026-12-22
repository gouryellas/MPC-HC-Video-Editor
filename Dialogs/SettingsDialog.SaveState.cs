using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Colours the Save button by what Save would do: blue with changes waiting,
/// green just after a save.
/// </summary>
/// <remarks>
/// <para>
/// Save no longer closes the window, so the window itself no longer says
/// whether anything is unsaved. The button does instead.
/// </para>
/// <para>
/// "Changed" means different from the last save, found by comparing every
/// value on the page with a snapshot — not by listening for edits. The page
/// fills itself in as it opens and as the Advanced tab is built, and every one
/// of those writes raises the same events a click does; and a change put back
/// by hand is no longer a change.
/// </para>
/// </remarks>
public partial class SettingsDialog
{
    private enum SaveState { Clean, Changed, Saved }

    private static readonly Brush ChangedFill = Frozen("#1E78D7");
    private static readonly Brush ChangedEdge = Frozen("#155DA8");
    private static readonly Brush SavedFill = Frozen("#2E9E4F");
    private static readonly Brush SavedEdge = Frozen("#227A3C");

    private SaveState _saveState = SaveState.Clean;
    private string? _savedSnapshot;
    private bool _recheckQueued;

    /// <summary>How long green is held before the button goes back to normal.</summary>
    private static readonly TimeSpan SavedHold = TimeSpan.FromSeconds(3);

    private DispatcherTimer? _savedTimer;

    /// <summary>What the button looked like before it went green, to go back to.</summary>
    private SaveState _beforeSaved = SaveState.Clean;

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void TrackSaveState()
    {
        // After the window has finished filling itself in, so nothing it does
        // to its own controls counts as a change.
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            _savedSnapshot = Snapshot();

            RoutedEventHandler recheck = (_, _) => QueueRecheck();
            AddHandler(ToggleButton.CheckedEvent, recheck, true);
            AddHandler(ToggleButton.UncheckedEvent, recheck, true);
            AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => QueueRecheck()), true);
            AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => QueueRecheck()), true);
            // Sliders only: scrolling a page raises this too, and comparing
            // every value on each step of a scroll is what made it lag.
            AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, e) =>
            {
                if (e.OriginalSource is not ScrollBar) QueueRecheck();
            }), true);

            // The hotkey, the folders and the colours are set by buttons and
            // pickers rather than by a control's own value, so a click or a
            // key anywhere is a reason to look again too.
            AddHandler(PreviewMouseUpEvent, new MouseButtonEventHandler((_, _) => QueueRecheck()), true);
            AddHandler(PreviewKeyUpEvent, new KeyEventHandler((_, _) => QueueRecheck()), true);

            // The Keybindings rows are data, not controls the walk below can
            // read, so the page says when they change.
            KeybindingsEdited += QueueRecheck;
        });

        // Green is a confirmation, so it goes of its own accord — or sooner if
        // the user has already moved on to another tab or another window.
        SettingsTabs.SelectionChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, SettingsTabs)) ClearSaved();
        };
        Deactivated += (_, _) => ClearSaved();
        Closed += (_, _) => StopSavedTimer();
    }

    /// <summary>
    /// Records that the page is saved, without the button changing colour.
    /// </summary>
    /// <remarks>
    /// For the saves that happen by themselves. Green is a confirmation of a
    /// press, and there was no press.
    /// </remarks>
    private void MarkSavedQuietly() => _savedSnapshot = Snapshot();

    /// <summary>Called by Save once the values are applied.</summary>
    private void MarkSaved()
    {
        _savedSnapshot = Snapshot();
        _beforeSaved = _saveState;
        SetSaveState(SaveState.Saved);

        // Restarted rather than left running, so a second save holds the full
        // few seconds instead of inheriting what was left of the first.
        StopSavedTimer();
        _savedTimer = new DispatcherTimer { Interval = SavedHold };
        _savedTimer.Tick += (_, _) => ClearSaved();
        _savedTimer.Start();
    }

    /// <summary>
    /// Back to exactly the colour the button had before it went green.
    /// </summary>
    /// <remarks>
    /// The state it was in, not the state the page is in now. Computed from
    /// the page, a save that left nothing outstanding would hand the button
    /// back to the theme's own primary colour — which is correct, and is not
    /// what it looked like a moment earlier. Green is a confirmation laid over
    /// the button for a few seconds; lifting it should put back what it
    /// covered.
    /// </remarks>
    private void ClearSaved()
    {
        StopSavedTimer();
        if (_saveState != SaveState.Saved) return;

        SetSaveState(_beforeSaved);
    }

    private void StopSavedTimer()
    {
        _savedTimer?.Stop();
        _savedTimer = null;
    }

    private void QueueRecheck()
    {
        if (_recheckQueued || _savedSnapshot is null) return;
        _recheckQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _recheckQueued = false;
            var changed = Snapshot() != _savedSnapshot;
            if (changed) SetSaveState(SaveState.Changed);
            else if (_saveState == SaveState.Changed) SetSaveState(SaveState.Clean);
        });
    }

    private void SetSaveState(SaveState state)
    {
        _saveState = state;
        switch (state)
        {
            case SaveState.Changed:
                SaveButton.Background = ChangedFill;
                SaveButton.BorderBrush = ChangedEdge;
                SaveButton.Foreground = Brushes.White;
                break;
            case SaveState.Saved:
                SaveButton.Background = SavedFill;
                SaveButton.BorderBrush = SavedEdge;
                SaveButton.Foreground = Brushes.White;
                break;
            default:
                SaveButton.SetResourceReference(BackgroundProperty, "PrimaryButton");
                SaveButton.SetResourceReference(BorderBrushProperty, "PrimaryButtonBorder");
                SaveButton.SetResourceReference(ForegroundProperty, "OnPrimaryButton");
                break;
        }
    }

    /// <summary>
    /// Every value on the page as one string: the controls on each tab, and
    /// what the Advanced tab holds outside them.
    /// </summary>
    /// <remarks>
    /// The Advanced tab's own rows are left out. Each shows a value that lives
    /// in a control on another tab or in <see cref="Extras"/>, both of which
    /// are read here — and its rows come and go as it is built.
    /// </remarks>
    private string Snapshot()
    {
        var sb = new StringBuilder();
        Collect(SettingsTabs, sb);

        if (Extras is { } x)
        {
            sb.Append('|').Append(x.SaveToFolder)
              .Append('|').Append(x.QuickSaveFolder)
              .Append('|').Append(x.PlaylistFolder)
              .Append('|').Append(x.Hotkey)
              .Append('|').Append(x.BlockHotkeyInPlayer)
              .Append('|').Append(x.View)
              .Append('|').Append(x.SeekbarColor)
              .Append('|').Append(x.SeekbarBorderColor)
              .Append('|').Append(x.SeekbarTrackColor)
              .Append('|').Append(x.SeekbarMarkColor)
              .Append('|').Append(x.SeekbarPlayheadColor)
              .Append('|').Append(x.SeekbarWaveformColor);
            foreach (var pair in x.ButtonColors.OrderBy(p => p.Key, StringComparer.Ordinal))
                sb.Append('|').Append(pair.Key).Append('=').Append(pair.Value);
        }

        foreach (var pair in Keybindings.OrderBy(p => p.Key, StringComparer.Ordinal))
            sb.Append("|key:").Append(pair.Key).Append('=').Append(pair.Value);
        foreach (var id in GlobalKeybindings.OrderBy(i => i, StringComparer.Ordinal))
            sb.Append("|global:").Append(id);

        return sb.ToString();
    }

    private void Collect(object node, StringBuilder sb)
    {
        if (node is not DependencyObject element) return;
        if (ReferenceEquals(element, AdvancedTab) || ReferenceEquals(element, KeybindingsTab)) return;

        switch (element)
        {
            case TextBox t: sb.Append('|').Append(t.Text); return;
            case ComboBox c: sb.Append('|').Append(c.SelectedIndex); return;
            case ToggleButton b: sb.Append('|').Append(b.IsChecked); break;
            case RangeBase r: sb.Append('|').Append(r.Value); return;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(element))
            Collect(child, sb);
    }
}
