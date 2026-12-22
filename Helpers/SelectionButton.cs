using System.Windows;
using System.Windows.Controls;

namespace MpcHcVideoEditor.Helpers;

/// <summary>
/// A button that only acts on a selection: grey while there is nothing
/// selected, the theme's action colour once there is.
/// </summary>
/// <remarks>
/// <para>
/// The colour is the state. "Rename selected" sitting in the theme's action
/// colour with nothing selected looks like the thing to press, and pressing
/// it does nothing — so it wears the ordinary control colour until there is
/// something for it to act on, and takes the action colour at the moment it
/// becomes worth pressing.
/// </para>
/// <para>
/// Grey here is a state, not a fade. The text keeps its full contrast and
/// the fill is the one every ordinary button wears; nothing is dimmed, and
/// the only other thing being disabled does is refuse the click.
/// </para>
/// <para>
/// Opt-in, by the attached property, rather than applied to every disabled
/// button. Most buttons are ordinary ones that should never take the action
/// colour at all, and only the author of a window knows which of its buttons
/// is the one the selection is for.
/// </para>
/// </remarks>
public static class SelectionButton
{
    public static readonly DependencyProperty FollowsSelectionProperty =
        DependencyProperty.RegisterAttached(
            "FollowsSelection", typeof(bool), typeof(SelectionButton),
            new PropertyMetadata(false, OnFollowsSelectionChanged));

    public static void SetFollowsSelection(DependencyObject element, bool value) =>
        element.SetValue(FollowsSelectionProperty, value);

    public static bool GetFollowsSelection(DependencyObject element) =>
        (bool)element.GetValue(FollowsSelectionProperty);

    private static void OnFollowsSelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button) return;

        if ((bool)e.NewValue)
        {
            button.IsEnabledChanged += OnIsEnabledChanged;
            Paint(button);
        }
        else
        {
            button.IsEnabledChanged -= OnIsEnabledChanged;
        }
    }

    private static void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Button button) Paint(button);
    }

    /// <remarks>
    /// Resource references rather than brushes taken once: the theme can
    /// change under an open window, and a frozen brush would hold whichever
    /// theme happened to be current when the button last changed state.
    ///
    /// OnPrimaryButton, not OnAccent: the two are different roles and in a
    /// theme whose accent is white — Black's is — OnAccent is black, which
    /// on this button's dark fill is a label nobody can read.
    /// </remarks>
    private static void Paint(Button button)
    {
        if (button.IsEnabled)
        {
            button.SetResourceReference(Control.BackgroundProperty, "PrimaryButton");
            button.SetResourceReference(Control.BorderBrushProperty, "PrimaryButtonBorder");
            button.SetResourceReference(Control.ForegroundProperty, "OnPrimaryButton");
        }
        else
        {
            button.SetResourceReference(Control.BackgroundProperty, "ControlBackground");
            button.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
            button.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
        }
    }
}
