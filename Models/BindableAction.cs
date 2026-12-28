namespace MpcHcVideoEditor.Models;

/// <summary>One action a key can be bound to.</summary>
/// <param name="Id">
/// The settings key. Stable for the life of the program — a binding somebody
/// has set is stored under it, and renaming one silently drops that binding.
/// </param>
/// <param name="Name">What the Keybindings page calls it.</param>
/// <param name="Group">The heading it sits under there.</param>
/// <remarks>
/// Where it listens is not part of it. Whether an action is global — heard
/// through the system-wide hook while MPC-HC is in front, as well as in this
/// window — is the user's choice, made with the globe beside it on the
/// Keybindings page, and off until they make it.
/// </remarks>
public sealed record BindableAction(string Id, string Name, string Group);

/// <summary>
/// Every action a key can be put on, in the order the Keybindings page shows
/// them.
/// </summary>
/// <remarks>
/// <para>
/// Nothing here is bound out of the box. A global binding takes a key or a
/// mouse button away from every other program on the machine, and an editor
/// binding takes one away from whatever the window would otherwise do with
/// it — neither is a thing to hand out by default. The timestamp hotkey is
/// the one exception, and it predates this list.
/// </para>
/// <para>
/// Names and groups only. What each one actually runs is decided in the view
/// model, which is the one place that holds the commands; this list is read
/// by the settings dialog too, which does not.
/// </para>
/// </remarks>
public static class BindableActions
{
    public static IReadOnlyList<BindableAction> All { get; } = new BindableAction[]
    {
        // ---- The ones whose point is not having to leave the player. Grouped
        // ---- together because they are the likeliest to be made global.
        new("InsertBookmark",     "Insert a bookmark",            "While watching"),
        new("QuickSaveLast",      "Quick save the last bookmark", "While watching"),
        new("UndoLastBookmark",   "Undo the last bookmark",       "While watching"),
        new("SplitAtPlayhead",    "Split at the playhead",        "While watching"),
        new("SaveCurrentFrame",   "Save the current frame",       "While watching"),
        new("BringEditorToFront", "Bring this window to the front","While watching"),
        new("BringPlayerToFront", "Bring MPC-HC to the front",    "While watching"),
        new("TogglePause",        "Play / pause",                 "While watching"),

        new("SelectAll",          "Select all",                   "Bookmarks"),
        new("SelectNone",         "Select none",                  "Bookmarks"),
        new("ToggleSelectAll",    "Toggle the selection",         "Bookmarks"),
        new("DeleteSelected",     "Delete the selected bookmarks","Bookmarks"),
        new("UndoEdit",           "Undo",                         "Bookmarks"),
        new("RedoEdit",           "Redo",                         "Bookmarks"),
        new("SaveBookmarks",      "Save the bookmarks file",      "Bookmarks"),
        new("EnterTimeManual",    "Enter a time or range",        "Bookmarks"),
        new("EditBookmarks",      "Edit bookmarks",               "Bookmarks"),
        new("PlaySelected",       "Play the selected bookmarks",  "Bookmarks"),
        new("PlayAll",            "Play all bookmarks",           "Bookmarks"),
        new("DetectBookmarks",    "Scan for bookmarks",           "Bookmarks"),
        new("ScanEditPoints",     "Mark bookmarks",               "Bookmarks"),
        new("ExportCutList",      "Export bookmarks",             "Bookmarks"),
        new("ImportCutList",      "Import bookmarks",             "Bookmarks"),
        new("SyncBookmarks",      "Sync bookmarks",               "Bookmarks"),

        new("MergeSelected",      "Merge",                        "Operations"),
        new("SplitSelected",      "Split",                        "Operations"),
        new("ConvertFiles",       "Convert to MP4",               "Operations"),
        new("StripAudio",         "Strip audio",                  "Operations"),
        new("RemoveSilences",     "Remove silences",              "Operations"),
        new("CompressToSize",     "Compress to a size",           "Operations"),
        new("ExportAnimation",    "Export as GIF / WebP",         "Operations"),
        new("SaveThumbnails",     "Save thumbnails",              "Operations"),
        new("ExportChapters",     "Export chapters",              "Operations"),
        new("AddWatermark",       "Add a watermark",              "Operations"),
        new("StripMetadata",      "Strip metadata",               "Operations"),

        new("CropSelected",       "Crop",                         "Clip effects"),
        new("RotateSelected",     "Rotate",                       "Clip effects"),
        new("ToggleFlip",         "Flip",                         "Clip effects"),
        new("FadeIn",             "Fade in",                      "Clip effects"),
        new("FadeOut",            "Fade out",                     "Clip effects"),
        new("ToggleFade",         "Fade both ends",               "Clip effects"),
        new("ToggleMute",         "Mute",                         "Clip effects"),

        new("OpenFile",           "Open a video",                 "Files and tools"),
        new("OpenBookmarkFile",   "Open a bookmarks file",        "Files and tools"),
        new("RevealVideo",        "Show the video in Explorer",   "Files and tools"),
        new("FindDuplicates",     "Find duplicates",              "Files and tools"),
        new("BulkRename",         "Rename files",                 "Files and tools"),
        new("OrganizeFiles",      "Organize files",               "Files and tools"),
        new("ConvertImages",      "Convert images",               "Files and tools"),
        new("ResizeImages",       "Resize images",                "Files and tools"),
        new("RotateImages",       "Rotate images",                "Files and tools"),
        new("SortImages",         "Sort images",                  "Files and tools"),
        new("OpenSettings",       "Settings",                     "Files and tools"),

        new("ShowFullView",       "Show the full view",           "View"),
        new("ToggleSeekbar",      "Show or hide the seekbar",     "View"),
        new("ToggleToolbar",      "Show or hide the toolbar",     "View"),
        new("ToggleMenubar",      "Show or hide the menu bar",    "View"),

        // The View menu's layouts, under the names it gives them.
        new("ShowListView",       "List",                         "View"),
        new("ShowSlidesView",     "Slides",                       "View"),
        new("ShowCompactView",    "Compact",                      "View"),
        new("ShowFilmView",       "Film",                         "View"),
        new("ShowDetailedView",   "Detailed",                     "View"),

        new("LoadPlaylistFile",   "Load a playlist",              "Playlists"),
        new("AddCurrentToPlaylist","Add the current video",       "Playlists"),
    };

    /// <summary>The action with this id, or null — a settings file can name one that no longer exists.</summary>
    public static BindableAction? ById(string id) =>
        All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));
}
