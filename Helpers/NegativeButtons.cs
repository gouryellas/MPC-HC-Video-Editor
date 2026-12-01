using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MpcHcVideoEditor.Helpers;

/// <summary>
/// Colours every button that says no — Cancel, Close, Delete, Remove, Clear
/// and the like — red, in every window.
/// </summary>
/// <remarks>
/// Done once for the whole program, by the button's label, rather than set on
/// each button: buttons are also built in code (a language's Remove, for one),
/// and a button added later is covered without anybody remembering to.
///
/// A fixed red, so it reads the same under every theme.
/// </remarks>
public static class NegativeButtons
{
    /// <summary>The red every negative button wears.</summary>
    public static readonly Brush Fill = Frozen(0xC6, 0x28, 0x28);

    /// <summary>Its border.</summary>
    public static readonly Brush Edge = Frozen(0x9E, 0x1F, 0x1F);

    /// <summary>The same red, lifted, for a button that lightens under the pointer.</summary>
    public static readonly Brush Hover = Frozen(0xD8, 0x3A, 0x3A);

    /// <summary>
    /// Set on a button that colours itself, to be left alone here.
    /// </summary>
    /// <remarks>
    /// For a button whose red means more than "this one destroys something" —
    /// Find Duplicates' delete, which is grey until there is something to
    /// delete and red once there is. Without this the pass below would paint
    /// it red on its first layout and the grey would never be seen.
    /// </remarks>
    public static readonly DependencyProperty SelfColouredProperty =
        DependencyProperty.RegisterAttached("SelfColoured", typeof(bool), typeof(NegativeButtons));

    public static void SetSelfColoured(DependencyObject element, bool value) =>
        element.SetValue(SelfColouredProperty, value);

    public static bool GetSelfColoured(DependencyObject element) =>
        (bool)element.GetValue(SelfColouredProperty);

    /// <summary>Labels that start with one of these are a negative.</summary>
    private static readonly string[] Words =
    {
        "cancel", "close", "exit", "quit", "delete", "remove", "deny", "decline",
        "reject", "empty", "clear", "discard", "erase", "uninstall", "disable",
        "abort", "overwrite", "no", "not now", "don't", "do not"
    };

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <remarks>
    /// On SizeChanged rather than Loaded. WPF only raises Loaded on an element
    /// that has a Loaded handler of its own — a class handler does not count —
    /// so hooked to Loaded this reached almost no buttons at all. Every button
    /// gets a SizeChanged on its first layout, and again when a new label
    /// changes its size, which also lets a button whose label changes be
    /// looked at again.
    /// </remarks>
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(Button), FrameworkElement.SizeChangedEvent,
                                          new SizeChangedEventHandler(OnSizeChanged));

    /// <summary>Marks a button this coloured, so it can be put back if its label stops being a negative.</summary>
    private static readonly DependencyProperty ColouredProperty =
        DependencyProperty.RegisterAttached("Coloured", typeof(bool), typeof(NegativeButtons));

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Button button) return;
        if (GetSelfColoured(button)) return;
        var coloured = (bool)button.GetValue(ColouredProperty);

        if (IsNegative(LabelOf(button.Content)))
        {
            if (coloured) return;
            button.Background = Fill;
            button.BorderBrush = Edge;
            button.Foreground = Brushes.White;
            button.SetValue(ColouredProperty, true);
        }
        else if (coloured)
        {
            button.ClearValue(Control.BackgroundProperty);
            button.ClearValue(Control.BorderBrushProperty);
            button.ClearValue(Control.ForegroundProperty);
            button.ClearValue(ColouredProperty);
        }
    }

    private static bool IsNegative(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return false;

        // "_Close", "Delete selected…" and "Remove" all start the same way
        // once the access-key marker and the ellipsis are set aside.
        var text = label.Replace("_", "").Replace("…", "").Replace("...", "").Trim().ToLowerInvariant();

        foreach (var word in Words)
        {
            if (!text.StartsWith(word, StringComparison.Ordinal)) continue;

            // A whole word: "No" but not "None", "Close" but not "Closest".
            if (text.Length == word.Length || !char.IsLetter(text[word.Length])) return true;
        }

        return false;
    }

    /// <summary>The words on a button, whether its content is text or a panel holding some.</summary>
    private static string? LabelOf(object? content) => content switch
    {
        string s => s,
        AccessText a => a.Text,
        TextBlock t => t.Text,
        Panel p => p.Children.OfType<object>().Select(LabelOf).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)),
        ContentControl c => LabelOf(c.Content),
        _ => null
    };
}
