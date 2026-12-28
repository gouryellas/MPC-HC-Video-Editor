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

    private static void Draw(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock target) return;

        target.Inlines.Clear();
        if (e.NewValue is not ConsoleLine line) return;

        foreach (var (text, brush) in line.Parts)
        {
            var run = new Run(text);

            // A reference rather than the brush, so a theme change reaches it.
            // No key means the run takes the line's own colour.
            if (brush is not null) run.SetResourceReference(TextElement.ForegroundProperty, brush);

            target.Inlines.Add(run);
        }
    }
}
