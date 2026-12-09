using System.Reflection;
using System.Windows;
using System.Windows.Media;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Pushes a <see cref="ThemePalette"/> into the application's resources, so
/// every <c>DynamicResource</c> in the XAML repaints.
/// </summary>
/// <remarks>
/// <para>
/// The brush keys are the palette's own property names, discovered by
/// reflection rather than listed here. A new color is then one property on the
/// record and one <c>DynamicResource</c> in the XAML — there is no third place
/// to remember to update, and no way for this file to fall behind the palette.
/// </para>
/// <para>
/// Brushes are frozen. An unfrozen brush handed to controls on the UI thread is
/// mutable shared state, and freezing also lets WPF skip change tracking on
/// several hundred references.
/// </para>
/// </remarks>
public static class ThemeService
{
    private static readonly PropertyInfo[] ColorProperties =
        typeof(ThemePalette)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string))
            .Where(p => p.Name is not (nameof(ThemePalette.Key) or nameof(ThemePalette.Display)))
            .ToArray();

    /// <summary>The palette currently applied.</summary>
    public static ThemePalette Current { get; private set; } = ThemePalette.Graphite;

    /// <summary>Raised after <see cref="Apply"/> changes the palette.</summary>
    public static event Action<ThemePalette>? Changed;

    /// <summary>
    /// Applies a palette. Safe to call before any window exists, which is what
    /// startup does — the resources are in place before the first window is
    /// measured, so nothing flashes in the previous theme first.
    /// </summary>
    public static void Apply(ThemePalette palette)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;

        foreach (var property in ColorProperties)
        {
            if (property.GetValue(palette) is not string hex) continue;

            try
            {
                var brush = Paint(hex);
                brush.Freeze();
                resources[property.Name] = brush;

                // The raw color too: a few places need a Color rather than a
                // Brush, and deriving one at the point of use would mean
                // parsing the same string again. A gradient answers with the
                // one colour that stands for it.
                resources[property.Name + "Color"] =
                    (Color)ColorConverter.ConvertFromString(ThemePalette.SolidHex(hex));
            }
            catch
            {
                // A malformed hex in the palette should not take the app down;
                // that key simply keeps whatever it had.
            }
        }

        Current = palette;
        Changed?.Invoke(palette);
    }

    /// <summary>
    /// A palette value as a brush: a gradient where it says so, a flat colour
    /// otherwise.
    /// </summary>
    /// <remarks>
    /// Vertical, top to bottom, which is the only direction a surface is lit
    /// from in this interface. The offsets are written into the spec rather
    /// than spread evenly, because a chrome ramp is mostly about where the
    /// bright band sits and how abruptly it ends.
    /// </remarks>
    private static Brush Paint(string spec)
    {
        if (!spec.StartsWith(ThemePalette.GradientPrefix, StringComparison.Ordinal))
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(spec));

        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };

        var stops = spec[ThemePalette.GradientPrefix.Length..]
                        .Split(',', StringSplitOptions.RemoveEmptyEntries);

        for (var i = 0; i < stops.Length; i++)
        {
            var text = stops[i].Trim();
            var at = text.IndexOf('@');

            var hex = at < 0 ? text : text[..at];
            var offset = at < 0
                ? (stops.Length == 1 ? 0 : (double)i / (stops.Length - 1))
                : double.Parse(text[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture);

            brush.GradientStops.Add(
                new GradientStop((Color)ColorConverter.ConvertFromString(hex.Trim()), offset));
        }

        return brush;
    }

    /// <summary>Applies the theme named in settings, or the default.</summary>
    public static void ApplyFromKey(string? key) => Apply(ThemePalette.FromKey(key));

    /// <summary>
    /// A palette brush by role name, for the handful of places that build
    /// controls in code rather than XAML.
    /// </summary>
    /// <remarks>
    /// Falls back to the current text color rather than throwing: a mistyped
    /// key should show up as an oddly-colored label, not take a menu down
    /// while it is being built.
    /// </remarks>
    public static Brush Brush(string role)
    {
        if (Application.Current?.Resources[role] is Brush brush) return brush;
        if (Application.Current?.Resources[nameof(ThemePalette.TextPrimary)] is Brush fallback) return fallback;
        return Brushes.Gray;
    }
}
