using System.IO;

namespace MpcHcVideoEditor.Services;

/// <summary>What sort of thing a file is, by its extension.</summary>
public enum FileCategory
{
    Images,
    Videos,
    Audio,
    Documents,

    /// <summary>
    /// Shortcuts and links that start a program, as opposed to the program
    /// itself.
    /// </summary>
    /// <remarks>
    /// Its own category rather than part of <see cref="Executables"/> because
    /// the duplicate scan filters on these and a shortcut is not a binary —
    /// but both land in one Applications folder, which is what somebody
    /// tidying a desktop means by the word.
    /// </remarks>
    Applications,

    Executables,
    Archives,

    /// <summary>Everything with no category of its own.</summary>
    Other
}

/// <summary>
/// The one list of which extension is which sort of file.
/// </summary>
/// <remarks>
/// Shared because two features ask the same question for different reasons —
/// the duplicate scan filters by it, and Organize files sorts by it — and two
/// copies of a list like this drift the first time one of them gains an
/// extension.
/// </remarks>
public static class FileCategories
{
    /// <summary>The categories in the order they are worth showing in.</summary>
    public static readonly FileCategory[] All =
    {
        FileCategory.Images, FileCategory.Videos, FileCategory.Audio,
        FileCategory.Documents, FileCategory.Applications, FileCategory.Executables,
        FileCategory.Archives, FileCategory.Other
    };

    /// <summary>What a file is, from its extension.</summary>
    public static FileCategory Of(string path)
    {
        var extension = Path.GetExtension(path);

        foreach (var category in All)
        {
            if (category == FileCategory.Other) continue;
            if (Extensions(category).Contains(extension, StringComparer.OrdinalIgnoreCase))
                return category;
        }

        return FileCategory.Other;
    }

    /// <summary>The folder a category's files are gathered into.</summary>
    /// <remarks>
    /// Two categories share one folder. A shortcut and the program it points
    /// at are different things to a duplicate scan and the same thing to
    /// somebody tidying a desktop, so they are kept apart here and put
    /// together on disk.
    /// </remarks>
    public static string FolderName(FileCategory category) => category switch
    {
        FileCategory.Executables => nameof(FileCategory.Applications),
        _ => category.ToString()
    };

    /// <summary>The extensions that make up a category, leading dot included.</summary>
    public static string[] Extensions(FileCategory category) => category switch
    {
        FileCategory.Images => ImageExtensions,
        FileCategory.Videos => VideoExtensions,
        FileCategory.Audio => AudioExtensions,
        FileCategory.Documents => DocumentExtensions,
        FileCategory.Applications => ApplicationExtensions,
        FileCategory.Executables => ExecutableExtensions,
        FileCategory.Archives => ArchiveExtensions,
        _ => Array.Empty<string>()
    };

    private static readonly string[] VideoExtensions =
        { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".mpeg", ".mpg", ".ts", ".m4v", ".flv", ".m2ts" };

    private static readonly string[] ImageExtensions =
        { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".ico",
          ".heic", ".heif", ".avif", ".jfif", ".svg", ".psd", ".raw", ".cr2", ".nef", ".dng" };

    private static readonly string[] AudioExtensions =
        { ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".oga", ".opus",
          ".wma", ".aif", ".aiff", ".ape", ".mka", ".mid", ".midi" };

    private static readonly string[] DocumentExtensions =
        { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".rtf",
          ".odt", ".ods", ".odp", ".csv", ".md", ".epub", ".mobi", ".pages", ".tex", ".xps" };

    /// <summary>
    /// Shortcuts and links. A desktop is mostly these rather than the
    /// programs themselves, and with no category of their own they all fell
    /// into Other.
    /// </summary>
    private static readonly string[] ApplicationExtensions =
        { ".lnk", ".url", ".appref-ms", ".website", ".pif", ".desktop" };

    private static readonly string[] ExecutableExtensions =
        { ".exe", ".msi", ".msix", ".appx", ".dll", ".com", ".bat", ".cmd",
          ".ps1", ".vbs", ".scr", ".jar", ".apk", ".app" };

    private static readonly string[] ArchiveExtensions =
        { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso",
          ".cab", ".tgz", ".zst", ".lz4", ".arj", ".lzh" };
}
