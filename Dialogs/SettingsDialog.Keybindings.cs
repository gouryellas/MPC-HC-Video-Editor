using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>One line of the Keybindings page: an action and the key on it.</summary>
public sealed class KeybindingRow : INotifyPropertyChanged
{
    public required BindableAction Action { get; init; }

    public string Name => Action.Name;
    public string Group => Action.Group;

    /// <summary>Whether this row prints its group's heading above itself.</summary>
    public required bool ShowsGroup { get; init; }

    private HotkeyBinding _binding = HotkeyBinding.None;

    /// <summary>What is bound, or <see cref="HotkeyBinding.None"/>.</summary>
    public HotkeyBinding Binding
    {
        get => _binding;
        set
        {
            _binding = value;
            Changed(nameof(Binding));
            Changed(nameof(Shown));
            Changed(nameof(HasBinding));
            Changed(nameof(IsMouse));
        }
    }

    public bool HasBinding => _binding.Kind != HotkeyBinding.HotkeyKind.None;

    /// <summary>Whether a mouse button is bound, which only the hook can hear.</summary>
    public bool IsMouse => _binding.Kind == HotkeyBinding.HotkeyKind.Mouse;

    private bool _isGlobal;

    /// <summary>
    /// Whether the action is heard while MPC-HC is in front as well as in
    /// this window. The globe beside the row.
    /// </summary>
    public bool IsGlobal
    {
        get => _isGlobal;
        set { _isGlobal = value; Changed(nameof(IsGlobal)); }
    }

    private bool _capturing;

    /// <summary>Set while the row is waiting for a key to be pressed.</summary>
    public bool Capturing
    {
        get => _capturing;
        set { _capturing = value; Changed(nameof(Capturing)); Changed(nameof(Shown)); }
    }

    /// <summary>
    /// The cell's text: what it is waiting for, what is bound, or that
    /// nothing is.
    /// </summary>
    /// <remarks>
    /// "(not set)" rather than an empty box. An empty cell in a list of
    /// bindings reads as a row that failed to load; saying so is the answer,
    /// and it is the answer for almost every row, since nothing is bound
    /// until somebody binds it.
    /// </remarks>
    public string Shown =>
        Capturing ? "press a key…"
        : HasBinding ? _binding.Display
        : "(not set)";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public partial class SettingsDialog
{
    private List<KeybindingRow>? _keybindingRows;

    /// <summary>
    /// What the page holds, as the settings dictionary — read by the caller
    /// on Save.
    /// </summary>
    public Dictionary<string, string> Keybindings { get; private set; } = new();

    /// <summary>Opens the dialog on the Keybindings page rather than the first one.</summary>
    public bool StartOnKeybindings
    {
        init
        {
            if (value) SettingsTabs.SelectedItem = KeybindingsTab;
        }
    }

    /// <summary>The actions made global, read by the caller on Save.</summary>
    public List<string> GlobalKeybindings { get; private set; } = new();

    private void BuildKeybindingList(IReadOnlyDictionary<string, string> current,
                                     IReadOnlyCollection<string> global)
    {
        _keybindingRows = new List<KeybindingRow>();
        string? lastGroup = null;

        foreach (var action in BindableActions.All)
        {
            var row = new KeybindingRow
            {
                Action = action,
                ShowsGroup = action.Group != lastGroup
            };
            lastGroup = action.Group;

            if (current.TryGetValue(action.Id, out var stored))
                row.Binding = HotkeyBinding.Parse(stored);

            row.IsGlobal = global.Contains(action.Id);

            _keybindingRows.Add(row);
        }

        KeybindingList.ItemsSource = _keybindingRows;
        ReadKeybindings();
    }

    /// <summary>Collects the rows into <see cref="Keybindings"/>.</summary>
    private void ReadKeybindings()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var global = new List<string>();
        foreach (var row in _keybindingRows ?? new List<KeybindingRow>())
        {
            if (row.HasBinding) map[row.Action.Id] = row.Binding.ToSettingsString();
            if (row.IsGlobal) global.Add(row.Action.Id);
        }

        Keybindings = map;
        GlobalKeybindings = global;
        KeybindingsEdited?.Invoke();
    }

    /// <summary>Raised when the page's bindings change, for the Save button's colour.</summary>
    private event Action? KeybindingsEdited;

    /// <summary>Makes an action global, or local again.</summary>
    /// <remarks>
    /// Making one local is refused while a mouse button is on it. The
    /// window's own bindings are keyboard only, so the button would stay
    /// stored and shown and never fire — the binding has to change first.
    /// </remarks>
    private void KeybindingGlobe_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not KeybindingRow row) return;

        if (row.IsGlobal && row.IsMouse)
        {
            ShowKeybindingWarning(
                $"“{row.Name}” uses a mouse button, which only works globally. " +
                "Clear it or set a key first.");
            return;
        }

        row.IsGlobal = !row.IsGlobal;
        ShowKeybindingWarning(null);
        ReadKeybindings();
    }

    private void KeybindingSet_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not KeybindingRow row) return;

        // Only one row can be waiting at a time, or a press would be claimed
        // by whichever happened to have the focus.
        foreach (var other in _keybindingRows ?? new List<KeybindingRow>())
            other.Capturing = false;

        row.Capturing = true;
        ShowKeybindingWarning(null);

        // The cell beside the button, which is what the press is read from.
        if (((FrameworkElement)sender).Parent is FrameworkElement panel &&
            panel.Parent is Grid grid)
        {
            foreach (var child in grid.Children)
                if (child is TextBox box && box.DataContext == row) { box.Focus(); break; }
        }
    }

    private void KeybindingClear_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not KeybindingRow row) return;

        row.Capturing = false;
        row.Binding = HotkeyBinding.None;
        ShowKeybindingWarning(null);
        ReadKeybindings();
    }

    private void Keybinding_KeyDown(object sender, KeyEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not KeybindingRow { Capturing: true } row) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // A modifier on its own is the start of a combination, not the end.
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        row.Capturing = false;

        // Escape on its own backs out, leaving the row as it was.
        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) return;

        Claim(row, HotkeyBinding.FromKeyboard(Keyboard.Modifiers, key));
    }

    private void Keybinding_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not KeybindingRow { Capturing: true } row) return;

        HotkeyBinding.MouseButtonKind? button = e.ChangedButton switch
        {
            MouseButton.Middle => HotkeyBinding.MouseButtonKind.MButton,
            MouseButton.XButton1 => HotkeyBinding.MouseButtonKind.XButton1,
            MouseButton.XButton2 => HotkeyBinding.MouseButtonKind.XButton2,
            _ => null
        };
        if (button is null) return;

        e.Handled = true;
        row.Capturing = false;
        Claim(row, HotkeyBinding.FromMouse(button.Value));
    }

    private void Keybinding_LostFocus(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is KeybindingRow row) row.Capturing = false;
    }

    /// <summary>
    /// Puts a combination on a row, unless something else already has it.
    /// </summary>
    /// <remarks>
    /// Refused rather than moved. Taking it off the other row would be a
    /// second change nobody asked for, and one of the two could easily be a
    /// row scrolled off the screen — so the binding that exists wins and the
    /// page says which one it is.
    ///
    /// A mouse button bound to an editor action is refused as well. The
    /// window's own input bindings are keyboard only, so a mouse binding
    /// there would be stored, shown, and never fire.
    /// </remarks>
    private void Claim(KeybindingRow row, HotkeyBinding binding)
    {
        if (binding.Kind == HotkeyBinding.HotkeyKind.Mouse && !row.IsGlobal)
        {
            ShowKeybindingWarning(
                $"A mouse button only works on a global action. Click the globe beside " +
                $"“{row.Action.Name}” first.");
            return;
        }

        if (binding.Display == HotkeyBinding.Parse(TimestampHotkeyDisplay).Display &&
            !string.IsNullOrEmpty(TimestampHotkeyDisplay))
        {
            ShowKeybindingWarning(
                $"{binding.Display} is the timestamp hotkey. Change that first if you want it here.");
            return;
        }

        var clash = (_keybindingRows ?? new List<KeybindingRow>())
            .FirstOrDefault(r => r != row && r.HasBinding && r.Binding.Display == binding.Display);

        if (clash is not null)
        {
            ShowKeybindingWarning($"{binding.Display} is already on “{clash.Name}”.");
            return;
        }

        row.Binding = binding;
        ShowKeybindingWarning(null);
        ReadKeybindings();
    }

    /// <summary>
    /// The timestamp hotkey as it stands on the Advanced tab, so this page
    /// can refuse a combination already spoken for.
    /// </summary>
    private string TimestampHotkeyDisplay => Extras?.Hotkey.Display ?? "";

    private void ShowKeybindingWarning(string? message)
    {
        if (KeybindingWarning is null) return;

        KeybindingWarning.Text = message ?? "";
        KeybindingWarning.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
