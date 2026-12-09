using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MpcHcVideoEditor.Helpers;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Views;

/// <summary>
/// The picture behind the bookmark list, if one has been chosen.
/// </summary>
/// <remarks>
/// <para>
/// Three settings: the file, how much of it shows, and how hard it is
/// blurred. The panel paints its own background as it always did and the
/// picture goes over it at part opacity, so what ends up on screen is the
/// theme's panel colour with the picture mixed into it. Every theme gets a
/// picture tinted to itself without anyone choosing a picture per theme.
/// </para>
/// <para>
/// Loaded once per change and frozen. A BitmapImage left unfrozen belongs to
/// the thread that made it and is re-decoded on use; frozen it is shared,
/// and the file handle is closed the moment the bytes are in memory — which
/// matters because the file is one the user picked and may want to move.
/// </para>
/// </remarks>
public partial class MainWindow
{
    /// <summary>
    /// The most the picture is allowed to show, as a fraction.
    /// </summary>
    /// <remarks>
    /// All of it: 100 on the slider is the picture exactly as it is on disk,
    /// with the panel colour behind it contributing nothing. It was held at
    /// a little over half so that every point of the slider stayed readable,
    /// which made the top of the range a limit rather than an end — the
    /// readability is the user's to judge, and the blur and the slider are
    /// both there to be judged with.
    /// </remarks>
    public const double MostVisible = 1.0;

    /// <summary>
    /// How much of the wash the accent contributes at full tint.
    /// </summary>
    /// <remarks>
    /// Half. A solid accent over the grey would be a flat rectangle with the
    /// picture lost under it; at a half it still reads as a photograph, in
    /// the theme's colour.
    /// </remarks>
    public const double WashAtFull = 0.5;

    /// <summary>Puts the current setting on screen.</summary>
    public void ApplyWallpaper(string path, double strength, double blur, double tint)
    {
        if (PanelWallpaper is null) return;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Hide(PanelWallpaper);
            Hide(PanelWallpaperGrey);
            PanelWallpaperTint.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            var picture = Load(path);
            var grey = new FormatConvertedBitmap(picture, PixelFormats.Gray32Float, null, 0);
            grey.Freeze();

            var shown = Math.Clamp(strength, 0, 100) / 100.0 * MostVisible;
            var towards = Math.Clamp(tint, 0, 100) / 100.0;
            var radius = Math.Clamp(blur, 0, 40);

            // The colour picture and its grey copy carry complementary
            // shares of the strength, so turning the tint up fades one into
            // the other without the pair ever adding up to more than asked.
            PanelWallpaper.Source = picture;
            PanelWallpaper.Opacity = shown * (1 - towards);
            PanelWallpaperBlur.Radius = radius;
            PanelWallpaper.Visibility = Visibility.Visible;

            PanelWallpaperGrey.Source = grey;
            PanelWallpaperGrey.Opacity = shown * towards;
            PanelWallpaperGreyBlur.Radius = radius;
            PanelWallpaperGrey.Visibility = Visibility.Visible;

            // Background is a DynamicResource, so this follows the theme on
            // its own and never needs re-tinting from here.
            PanelWallpaperTint.Opacity = shown * towards * WashAtFull;
            PanelWallpaperTint.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            // A picture that will not open is not worth a dialog: the panel
            // simply looks as it did before one was chosen.
            Diagnostics.Swallowed("Wallpaper.Load", ex);
            Hide(PanelWallpaper);
            Hide(PanelWallpaperGrey);
            PanelWallpaperTint.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Forces the text over the bookmark list to black or white, or leaves
    /// the theme to it.
    /// </summary>
    /// <remarks>
    /// Done by putting the text roles into that one Grid's own resources.
    /// Every brush in the interface is reached by DynamicResource, and a
    /// DynamicResource is answered by the nearest dictionary up the tree —
    /// so an entry here is found first by everything inside the panel and by
    /// nothing outside it. Clearing the entries hands the lookup back to the
    /// application's, which is the theme.
    ///
    /// All five text roles, not only the primary one: overriding that alone
    /// would leave a white row with the theme's dim grey beside it, which is
    /// the readability problem this is here to solve, moved rather than
    /// fixed. The accent is left alone — it is how a number is told from a
    /// label, and it is not what goes unreadable.
    /// </remarks>
    public void ApplyBookmarkTextColor(string? choice)
    {
        if (BookmarkPanelArea is null) return;

        var roles = new[]
        {
            nameof(ThemePalette.TextPrimary), nameof(ThemePalette.TextBody),
            nameof(ThemePalette.TextDim), nameof(ThemePalette.TextSecondary),
            nameof(ThemePalette.TextMuted)
        };

        foreach (var role in roles) BookmarkPanelArea.Resources.Remove(role);

        var forced = choice?.Trim().ToLowerInvariant() switch
        {
            "black" => Colors.Black,
            "white" => Colors.White,
            _ => (Color?)null
        };

        if (forced is null) return;

        // One brush shared by all five, so the panel reads as one decision
        // rather than five shades that happen to agree.
        var brush = new SolidColorBrush(forced.Value);
        brush.Freeze();

        foreach (var role in roles) BookmarkPanelArea.Resources[role] = brush;
    }

    private static void Hide(System.Windows.Controls.Image image)
    {
        image.Source = null;
        image.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// The file, decoded once and frozen.
    /// </summary>
    /// <remarks>
    /// Frozen so it is shared rather than re-decoded on use, and OnLoad so
    /// the handle is closed the moment the bytes are in memory — the file is
    /// one the user picked and may want to move.
    /// </remarks>
    private static BitmapImage Load(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
