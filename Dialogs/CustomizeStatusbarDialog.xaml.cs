using System.Windows;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// What the status bar shows.
/// </summary>
/// <remarks>
/// The counterpart to <see cref="CustomizeSeekbarDialog"/>, for the other bar
/// at the foot of the window: what is on it, rather than what colour it is —
/// the colours are next door in <see cref="StatusbarColorsDialog"/>, which is
/// how the seekbar divides the same question.
///
/// The console log is not here. It has its own section in the menu and its
/// own pair of windows; three of the four controls on this page used to be
/// its, in a window named after something else.
/// </remarks>
public partial class CustomizeStatusbarDialog : Window
{
    /// <summary>Whether the status bar is shown.</summary>
    public bool ShowStatusbar { get; private set; }

    /// <summary>Whether the clock sits at its right-hand end.</summary>
    public bool ShowClock { get; private set; }

    /// <summary>How tall the bar is, in pixels.</summary>
    public double StatusbarHeight { get; private set; }

    /// <summary>Whether it flashes and crawls.</summary>
    public bool Animations { get; private set; }


    public CustomizeStatusbarDialog(AppSettings current)
    {
        InitializeComponent();

        ShowStatusbarCheck.IsChecked = current.ShowStatusbar;
        ClockCheck.IsChecked = current.ShowStatusbarClock;
        HeightSlider.Value = current.StatusbarHeight;
        AnimateCheck.IsChecked = current.StatusbarFlash;
        foreach (var box in new[] { ShowStatusbarCheck, ClockCheck, AnimateCheck })
        {
            box.Checked += (_, _) => Push();
            box.Unchecked += (_, _) => Push();
        }

        HeightSlider.ValueChanged += (_, _) => Push();
    }

    /// <summary>Shows the settings as they stand on the window behind.</summary>
    /// <remarks>
    /// The window is the preview, the way the background picture's dialog
    /// uses the bookmark panel: a sample of a bar is a worse view of the bar
    /// itself, which is a few pixels away and full size. Nothing is written
    /// until Save; the caller puts it back on Cancel.
    /// </remarks>
    private void Push() => Preview?.Invoke(ShowStatusbarCheck.IsChecked == true,
                                           ClockCheck.IsChecked == true,
                                           Math.Round(HeightSlider.Value),
                                           AnimateCheck.IsChecked == true);

    /// <summary>Set by the caller, to repaint the real bar as this changes.</summary>
    public Action<bool, bool, double, bool>? Preview { get; init; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ShowStatusbar = ShowStatusbarCheck.IsChecked == true;
        ShowClock = ClockCheck.IsChecked == true;
        StatusbarHeight = Math.Round(HeightSlider.Value);
        Animations = AnimateCheck.IsChecked == true;

        DialogResult = true;
    }
}
