using System.Linq;
using System.Windows;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// What the console log shows, and how big it is.
/// </summary>
/// <remarks>
/// Its own window rather than a section of the status bar's, because the log
/// is its own thing with its own section in the menu. The colours are next
/// door in <see cref="ConsoleColorsDialog"/>, the same way the bar and the
/// seekbar each divide the question.
/// </remarks>
public partial class CustomizeConsoleDialog : Window
{
    /// <summary>Whether the console log is shown.</summary>
    public bool ShowConsoleLog { get; private set; }

    /// <summary>Whether its lines carry the time.</summary>
    public bool ConsoleLogTimes { get; private set; }

    public bool ColorizeConsoleLog { get; private set; }

    /// <summary>How tall it is, in pixels.</summary>
    public double ConsoleLogHeight { get; private set; }

    /// <summary>Whether it comes back filled after a restart.</summary>
    public bool PersistConsoleLog { get; private set; }

    /// <summary>How many lines it shows.</summary>
    public int ConsoleLogLines { get; private set; }

    public CustomizeConsoleDialog(AppSettings current)
    {
        InitializeComponent();

        ShowConsoleCheck.IsChecked = current.ShowConsoleLog;
        ConsoleTimesCheck.IsChecked = current.ConsoleLogTimes;
        ColorizeCheck.IsChecked = current.ColorizeConsoleLog;
        PersistCheck.IsChecked = current.PersistConsoleLog;
        LinesBox.Text = current.ConsoleLogLines.ToString();
        HeightSlider.Value = current.ConsoleLogHeight;

        // Digits only. A box that takes letters and corrects them on Save is
        // a box that let somebody type the wrong thing first.
        LinesBox.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);

        foreach (var box in new[] { ShowConsoleCheck, ConsoleTimesCheck, ColorizeCheck })
        {
            box.Checked += (_, _) => Push();
            box.Unchecked += (_, _) => Push();
        }

        HeightSlider.ValueChanged += (_, _) => Push();
    }

    /// <summary>Shows the settings as they stand on the window behind.</summary>
    /// <remarks>
    /// The log itself is the preview, full size and a few pixels away.
    /// Nothing is written until Save; the caller puts it back on Cancel.
    /// </remarks>
    private void Push() => Preview?.Invoke(ShowConsoleCheck.IsChecked == true,
                                           ConsoleTimesCheck.IsChecked == true,
                                           ColorizeCheck.IsChecked == true,
                                           Math.Round(HeightSlider.Value));

    /// <summary>Set by the caller, to redraw the real log as this changes.</summary>
    public Action<bool, bool, bool, double>? Preview { get; init; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ShowConsoleLog = ShowConsoleCheck.IsChecked == true;
        ConsoleLogTimes = ConsoleTimesCheck.IsChecked == true;
        ColorizeConsoleLog = ColorizeCheck.IsChecked == true;
        ConsoleLogHeight = Math.Round(HeightSlider.Value);
        PersistConsoleLog = PersistCheck.IsChecked == true;

        // An empty box, or one past the ends, means the nearest number that
        // is a console — not a refusal to close the window.
        ConsoleLogLines = int.TryParse(LinesBox.Text, out var lines)
            ? Math.Clamp(lines, ConsoleLog.Fewest, ConsoleLog.Keep)
            : ConsoleLog.Keep;

        DialogResult = true;
    }
}
