using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
            PreviewKeyDown += RunUserBinding;
        }
    }

    private void RunUserBinding(object sender, KeyEventArgs e)
    {
        if (_userBindings.Count == 0 || e.Handled) return;

        // Typing into a box keeps every key it types. A plain letter bound to
        // an action would otherwise never reach a cut's name.
        if (Keyboard.FocusedElement is TextBoxBase) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        foreach (var (boundKey, boundModifiers, command) in _userBindings)
        {
            if (boundKey != key || boundModifiers != modifiers) continue;

            if (command.CanExecute(null)) command.Execute(null);
            e.Handled = true;
            return;
        }
    }
}
