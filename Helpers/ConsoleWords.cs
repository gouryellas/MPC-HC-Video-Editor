using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Helpers;

/// <summary>
/// Writes a console line into a TextBlock, one run per colour.
/// </summary>
public static class ConsoleWords
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached(
        "Line", typeof(ConsoleLine), typeof(ConsoleWords), new PropertyMetadata(null, Draw));

    public static void SetLine(TextBlock target, ConsoleLine? value) => target.SetValue(LineProperty, value);

    public static ConsoleLine? GetLine(TextBlock target) => (ConsoleLine?)target.GetValue(LineProperty);

    public static readonly DependencyProperty ColorizeProperty = DependencyProperty.RegisterAttached(
        "Colorize", typeof(bool), typeof(ConsoleWords), new PropertyMetadata(true, Draw));

    public static void SetColorize(TextBlock target, bool value) => target.SetValue(ColorizeProperty, value);

    public static bool GetColorize(TextBlock target) => (bool)target.GetValue(ColorizeProperty);

    private static void Draw(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock target) return;

        target.Inlines.Clear();

        var colorize = GetColorize(target);

        // Set on the block itself, which outranks the style's level colours;
        // cleared again to give them back.
        if (colorize) target.ClearValue(TextBlock.ForegroundProperty);
        else target.SetResourceReference(TextBlock.ForegroundProperty, "ConsoleLogText");

        if (GetLine(target) is not { } line) return;

        foreach (var (text, brush) in line.Parts)
        {
            var run = new Run(text);

            // A reference rather than the brush, so a theme change reaches it.
            // No key means the run takes the line's own colour.
            if (colorize && brush is not null) run.SetResourceReference(TextElement.ForegroundProperty, brush);

            target.Inlines.Add(run);
        }
    }
}
