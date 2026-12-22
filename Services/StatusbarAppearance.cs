using System.Windows;
using System.Windows.Media;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Pushes the status bar's and the console log's chosen colours into the
/// application's resources.
/// </summary>
/// <remarks>
/// The same arrangement <see cref="SeekbarAppearance"/> uses, and for the
/// same reason: the strip and the log are painted from DynamicResource keys,
/// so setting the keys repaints them without anything being rebuilt. A
/// setting of "theme" writes the theme's own brush, which is also what a
/// theme change has to re-run — see <see cref="Reapply"/>.
/// </remarks>
public static class StatusbarAppearance
{
    /// <summary>The key the status bar is filled from.</summary>
    public const string Fill = "StatusbarFill";

    /// <summary>The key its text is painted from.</summary>
    public const string Text = "StatusbarText";

    /// <summary>The key the console log is filled from.</summary>
    public const string LogFill = "ConsoleLogFill";

    /// <summary>The key its text is painted from.</summary>
    public const string LogText = "ConsoleLogText";

    private static AppSettings? _last;

    public static void Apply(AppSettings settings, ThemePalette theme)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;

        _last = settings;

        resources[Fill] = Paint(settings.StatusbarColor, nameof(ThemePalette.PrimaryButton));
        resources[Text] = Paint(settings.StatusbarTextColor, nameof(ThemePalette.OnPrimaryButton));
        resources[LogFill] = Paint(settings.ConsoleLogColor, nameof(ThemePalette.InsetBackground));
        resources[LogText] = Paint(settings.ConsoleLogTextColor, nameof(ThemePalette.ConsoleText));
    }

    /// <summary>
    /// Runs the last settings through again, for a theme change.
    /// </summary>
    /// <remarks>
    /// Anything left following the theme has to be re-read, because the
    /// brush it was given belonged to the theme that has just gone.
    /// </remarks>
    public static void Reapply()
    {
        if (_last is not null) Apply(_last, ThemeService.Current);
    }

    private static Brush Paint(string? setting, string role)
    {
        if (string.IsNullOrWhiteSpace(setting)
            || string.Equals(setting, SeekbarAppearance.FollowTheme, StringComparison.OrdinalIgnoreCase)
            || !ButtonColors.IsColour(setting))
            return ThemeService.Brush(role);

        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(setting));
            brush.Freeze();
            return brush;
        }
        catch
        {
            return ThemeService.Brush(role);
        }
    }
}
