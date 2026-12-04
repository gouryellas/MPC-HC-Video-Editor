using System.Windows.Input;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Helpers;

/// <summary>
/// Which keys are already spoken for, and by what. Shared so that every place
/// a binding can be set refuses the same ones and says the same thing.
/// </summary>
/// <remarks>
/// A key can be set from four places — the Keybindings page, either kind of
/// hotkey line on the Advanced tab, and the Hotkey menu — and each used to
/// make up its own mind. The page refused a key the timestamp hotkey held
/// while the Advanced line for the same action allowed it, so the two
/// contradicted each other and whichever was used last won.
/// </remarks>
internal static class BindingClash
{
    /// <summary>
    /// The window's own keys: undo and redo, written into MainWindow.xaml.
    /// </summary>
    /// <remarks>
    /// Worth refusing rather than letting through. The user's bindings are
    /// matched on PreviewKeyDown, which runs before the window's own input
    /// bindings, so one of these put on an action would quietly take the key
    /// away from undo.
    /// </remarks>
    private static readonly (ModifierKeys Modifiers, Key Key, string Owner)[] Reserved =
    {
        (ModifierKeys.Control, Key.Z, "undo"),
        (ModifierKeys.Control, Key.Y, "redo"),
    };

    /// <summary>
    /// Why <paramref name="binding"/> cannot be used because the program
    /// itself has it, or null.
    /// </summary>
    public static string? Owner(HotkeyBinding binding)
    {
        if (binding.Kind != HotkeyBinding.HotkeyKind.Keyboard || binding.Key is not { } key)
            return null;

        foreach (var (modifiers, reserved, owner) in Reserved)
            if (key == reserved && binding.Modifiers == modifiers)
                return $"{binding.Display} is {owner}.";

        return null;
    }

    /// <summary>
    /// The action already holding <paramref name="binding"/>, as a message,
    /// or null.
    /// </summary>
    /// <param name="skip">
    /// The action being set, which cannot clash with itself.
    /// </param>
    public static string? UsedBy(HotkeyBinding binding,
                                 IReadOnlyDictionary<string, string> keybindings,
                                 string? skip = null)
    {
        if (binding.Kind == HotkeyBinding.HotkeyKind.None) return null;

        foreach (var (id, stored) in keybindings)
        {
            if (id == skip) continue;
            if (HotkeyBinding.Parse(stored).Display != binding.Display) continue;

            return $"{binding.Display} is already used by “{BindableActions.ById(id)?.Name ?? id}”.";
        }

        return null;
    }
}
