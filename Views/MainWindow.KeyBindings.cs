using System.Windows;
using System.Windows.Input;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Views;

public partial class MainWindow
{
    /// <summary>
    /// The two key bindings written into the XAML, which are the program's
    /// own and are never taken away by a user binding.
    /// </summary>
    private readonly List<InputBinding> _builtInBindings = new();

    /// <summary>
    /// Rebuilds the window's key bindings from the user's list.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Editor-scope actions go here rather than on the system-wide hook: the
    /// window is where the focus is, so WPF can route the press itself, and
    /// nothing is taken from any other program.
    /// </para>
    /// <para>
    /// Rebuilt whole every time rather than patched. Removing one binding and
    /// adding another is the same work, and starting from the built-in pair
    /// means a user binding can never be left behind by a change that
    /// cleared it.
    /// </para>
    /// </remarks>
    private void ApplyKeybindings()
    {
        if (_vm is null) return;

        if (_builtInBindings.Count == 0 && InputBindings.Count > 0)
            foreach (InputBinding existing in InputBindings) _builtInBindings.Add(existing);

        InputBindings.Clear();
        foreach (var built in _builtInBindings) InputBindings.Add(built);

        foreach (var (_, binding, command) in _vm.EditorBindings)
        {
            if (binding.Key is not { } key) continue;
            InputBindings.Add(new KeyBinding(command, key, binding.Modifiers));
        }
    }
}
