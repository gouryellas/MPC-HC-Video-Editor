using System.IO;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Which picture goes behind the bookmark list this session.
/// </summary>
/// <remarks>
/// A folder beats a single file. Chosen once per run rather than per use:
/// the background changing while the program is open would be movement
/// nobody asked for, and the point of the setting is a different one each
/// time you sit down, not a slideshow.
/// </remarks>
public static class BackgroundPicture
{
    private static readonly string[] Kinds =
        { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif", ".tif", ".tiff" };

    private static string? _chosen;
    private static string? _chosenFor;

    /// <summary>The file to show, or empty for none.</summary>
    public static string For(AppSettings settings)
    {
        // Whichever the user said, not whichever happens to be filled in.
        if (!string.Equals(settings.BackgroundImageSource, "folder",
                           StringComparison.OrdinalIgnoreCase))
            return settings.BackgroundImage ?? "";

        var folder = settings.BackgroundImageFolder ?? "";

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return "";

        // Re-drawn when the folder itself changes, so picking a new one in
        // settings shows a picture from it straight away rather than at the
        // next start.
        if (_chosen is not null && string.Equals(_chosenFor, folder, StringComparison.OrdinalIgnoreCase))
            return _chosen;

        _chosenFor = folder;
        _chosen = Draw(folder);
        return _chosen;
    }

    /// <summary>Forgets this session's pick, so the next ask draws again.</summary>
    public static void Reshuffle()
    {
        _chosen = null;
        _chosenFor = null;
    }

    private static string Draw(string folder)
    {
        try
        {
            var pictures = Directory.EnumerateFiles(folder)
                                    .Where(f => Kinds.Contains(Path.GetExtension(f),
                                                               StringComparer.OrdinalIgnoreCase))
                                    .ToList();

            if (pictures.Count == 0) return "";

            return pictures[Random.Shared.Next(pictures.Count)];
        }
        catch (Exception ex)
        {
            // An unreadable folder is the same as an empty one: no picture,
            // and nothing said about it.
            Helpers.Diagnostics.Swallowed("Wallpaper.Folder", ex);
            return "";
        }
    }
}
