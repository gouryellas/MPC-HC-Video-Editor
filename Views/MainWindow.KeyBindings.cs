using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Views;

public partial class MainWindow
{
    /// <summary>The user's keys on actions that are not global, read on every key press.</summary>
    private IReadOnlyList<(Key Key, ModifierKeys Modifiers, ICommand Command)> _userBindings =
        Array.Empty<(Key, ModifierKeys, ICommand)>();

    private bool _userBindingsHooked;

    /// <summary>
    /// Takes the user's list of keys for actions that only work in this window.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Matched by hand on PreviewKeyDown rather than added as KeyBindings.
    /// WPF's KeyGesture refuses a letter or digit with no modifier ("None+Q"
    /// throws), and a plain letter is a perfectly good key to choose for an
    /// action in a window that has nothing to type into most of the time.
    /// </para>
    /// <para>
    /// The two bindings written in the XAML (Ctrl+Z, Ctrl+Y) are left where
    /// they are. They are the program's own, and nothing here touches them.
    /// </para>
    /// </remarks>
    private void ApplyKeybindings()
    {
        if (_vm is null) return;

        var list = new List<(Key, ModifierKeys, ICommand)>();
        foreach (var (_, binding, command) in _vm.EditorBindings)
            if (binding.Key is { } key) list.Add((key, binding.Modifiers, command));

        _userBindings = list;

        if (!_userBindingsHooked)
        {
            _userBindingsHooked = true;

            // handledEventsToo, for Alt and Alt alone. WPF treats a bare Alt
            // as the way into menu mode and marks the press handled before
            // the window is asked, so an ordinary PreviewKeyDown handler
            // never hears the one key the menu bar's binding ships with.
            // Everything else still defers to Handled — see RunUserBinding.
            AddHandler(PreviewKeyDownEvent, new KeyEventHandler(RunUserBinding), handledEventsToo: true);
            AddHandler(PreviewKeyUpEvent, new KeyEventHandler(RunModifierBinding), handledEventsToo: true);

            // Alt+Tab takes the window away mid-chord and the key-up never
            // arrives here. Without this the press stays armed and the next
            // Alt release, whatever it was for, would fire.
            Deactivated += (_, _) => _heldModifier = null;

            // Both are for the hook's benefit: which window is ours, and
            // whether a box in it is being typed into. It cannot read either
            // for itself — the focus lives on this thread, and the hook runs
            // on its own, ahead of every keystroke on the machine.
            Keyboard.AddGotKeyboardFocusHandler(this, (_, e) =>
                _vm?.SetTyping(e.NewFocus is TextBoxBase));

            if (new WindowInteropHelper(this).Handle is var handle && handle != IntPtr.Zero)
                _vm.SetEditorWindow(handle);
            else
                SourceInitialized += (_, _) =>
                    _vm?.SetEditorWindow(new WindowInteropHelper(this).Handle);
        }
    }

    private void RunUserBinding(object sender, KeyEventArgs e)
    {
        if (_userBindings.Count == 0) return;

        // Typing into a box keeps every key it types. A plain letter bound to
        // an action would otherwise never reach a cut's name.
        if (Keyboard.FocusedElement is TextBoxBase) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        // Something already dealt with it. Not asked of a modifier key: WPF
        // marks a bare Alt handled on its way into menu mode, which is a
        // claim on the menu, not on the key.
        if (e.Handled && Implied(key) == ModifierKeys.None) return;

        // Held down, a key repeats. An action that toggles something would
        // flicker on and off for as long as the finger stayed there.
        if (e.IsRepeat) return;

        // A modifier bound as the key itself — Alt on the menu bar is the one
        // that ships — waits for the release, and only fires if nothing else
        // was pressed in between. On the press it would fire on the way into
        // Alt+Tab and every other chord the key starts.
        if (Implied(key) != ModifierKeys.None)
        {
            if (_userBindings.Any(b => b.Key == key)) _heldModifier = key;
            return;
        }

        // Any other key cancels an armed modifier: it is a chord now.
        _heldModifier = null;

        foreach (var (boundKey, boundModifiers, command) in _userBindings)
        {
            if (boundKey != key || boundModifiers != modifiers) continue;

            if (command.CanExecute(null)) command.Execute(null);
            e.Handled = true;
            return;
        }
    }

    /// <summary>The key that is a modifier, armed on its press.</summary>
    private Key? _heldModifier;

    /// <summary>
    /// Runs a binding whose key is itself a modifier, on the release of a
    /// press that stayed alone.
    /// </summary>
    private void RunModifierBinding(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_heldModifier != key) return;

        // The press was ours, so the release is too, Handled or not.

        _heldModifier = null;

        if (Keyboard.FocusedElement is TextBoxBase) return;

        foreach (var (boundKey, boundModifiers, command) in _userBindings)
        {
            // Stored with no modifiers of its own: the key is the whole
            // binding. Alt+Alt is not a thing anybody can press.
            if (boundKey != key || boundModifiers != ModifierKeys.None) continue;

            if (command.CanExecute(null)) command.Execute(null);
            e.Handled = true;
            return;
        }
    }

    /// <summary>The modifier a key is, for the keys that are one.</summary>
    private static ModifierKeys Implied(Key key) => key switch
    {
        Key.LeftAlt or Key.RightAlt => ModifierKeys.Alt,
        Key.LeftCtrl or Key.RightCtrl => ModifierKeys.Control,
        Key.LeftShift or Key.RightShift => ModifierKeys.Shift,
        Key.LWin or Key.RWin => ModifierKeys.Windows,
        _ => ModifierKeys.None
    };
}
