namespace MpcHcVideoEditor.Models;

/// <summary>Where a binding listens.</summary>
public enum ActionScope
{
    /// <summary>
    /// Anywhere, through the system-wide hook — but only while the player or
    /// this program is the window in front, the same gate the timestamp
    /// hotkey has always had.
    /// </summary>
    Global,

    /// <summary>Only while this program's own window has the focus.</summary>
    Editor
}

/// <summary>One action a key can be bound to.</summary>
/// <param name="Id">
/// The settings key. Stable for the life of the program — a binding somebody
/// has set is stored under it, and renaming one silently drops that binding.
/// </param>
/// <param name="Name">What the Keybindings page calls it.</param>
/// <param name="Group">The heading it sits under there.</param>
/// <param name="Scope">See <see cref="ActionScope"/>.</param>
public sealed record BindableAction(string Id, string Name, string Group, ActionScope Scope);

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
        // ---- Global: worth taking from the whole machine, because the point
        // ---- of them is not having to leave the player.
        new("QuickSaveLast",      "Quick save the last bookmark", "While watching", ActionScope.Global),
        new("UndoLastBookmark",   "Undo the last bookmark",       "While watching", ActionScope.Global),
        new("SplitAtPlayhead",    "Split at the playhead",        "While watching", ActionScope.Global),
        new("SaveCurrentFrame",   "Save the current frame",       "While watching", ActionScope.Global),
        new("BringEditorToFront", "Bring this window to the front","While watching", ActionScope.Global),
        new("BringPlayerToFront", "Bring MPC-HC to the front",    "While watching", ActionScope.Global),
        new("TogglePause",        "Play / pause",                 "While watching", ActionScope.Global),

        // ---- Everything below only while this window has the focus.
        new("SelectAll",          "Select all",                   "Bookmarks", ActionScope.Editor),
        new("SelectNone",         "Select none",                  "Bookmarks", ActionScope.Editor),
        new("ToggleSelectAll",    "Toggle the selection",         "Bookmarks", ActionScope.Editor),
        new("DeleteSelected",     "Delete the selected bookmarks","Bookmarks", ActionScope.Editor),
        new("UndoEdit",           "Undo",                         "Bookmarks", ActionScope.Editor),
        new("RedoEdit",           "Redo",                         "Bookmarks", ActionScope.Editor),
        new("SaveBookmarks",      "Save the bookmarks file",      "Bookmarks", ActionScope.Editor),
        new("EnterTimeManual",    "Enter a time or range",        "Bookmarks", ActionScope.Editor),
        new("EditBookmarks",      "Edit bookmarks",               "Bookmarks", ActionScope.Editor),
        new("PlaySelected",       "Play the selected bookmarks",  "Bookmarks", ActionScope.Editor),
        new("PlayAll",            "Play all bookmarks",           "Bookmarks", ActionScope.Editor),
        new("DetectBookmarks",    "Scan for bookmarks",           "Bookmarks", ActionScope.Editor),
        new("ScanEditPoints",     "Mark bookmarks",               "Bookmarks", ActionScope.Editor),
        new("ExportCutList",      "Export bookmarks",             "Bookmarks", ActionScope.Editor),
        new("ImportCutList",      "Import bookmarks",             "Bookmarks", ActionScope.Editor),

        new("MergeSelected",      "Merge",                        "Operations", ActionScope.Editor),
        new("SplitSelected",      "Split",                        "Operations", ActionScope.Editor),
        new("ConvertFiles",       "Convert to MP4",               "Operations", ActionScope.Editor),
        new("StripAudio",         "Strip audio",                  "Operations", ActionScope.Editor),
        new("RemoveSilences",     "Remove silences",              "Operations", ActionScope.Editor),
        new("CompressToSize",     "Compress to a size",           "Operations", ActionScope.Editor),
        new("ExportAnimation",    "Export as GIF / WebP",         "Operations", ActionScope.Editor),
        new("SaveThumbnails",     "Save thumbnails",              "Operations", ActionScope.Editor),
        new("ExportChapters",     "Export chapters",              "Operations", ActionScope.Editor),
        new("AddWatermark",       "Add a watermark",              "Operations", ActionScope.Editor),
        new("StripMetadata",      "Strip metadata",               "Operations", ActionScope.Editor),

        new("CropSelected",       "Crop",                         "Clip effects", ActionScope.Editor),
        new("RotateSelected",     "Rotate",                       "Clip effects", ActionScope.Editor),
        new("ToggleFlip",         "Flip",                         "Clip effects", ActionScope.Editor),
        new("FadeIn",             "Fade in",                      "Clip effects", ActionScope.Editor),
        new("FadeOut",            "Fade out",                     "Clip effects", ActionScope.Editor),
        new("ToggleFade",         "Fade both ends",               "Clip effects", ActionScope.Editor),
        new("ToggleMute",         "Mute",                         "Clip effects", ActionScope.Editor),

        new("OpenFile",           "Open a video",                 "Files and tools", ActionScope.Editor),
        new("OpenBookmarkFile",   "Open a bookmarks file",        "Files and tools", ActionScope.Editor),
        new("RevealVideo",        "Show the video in Explorer",   "Files and tools", ActionScope.Editor),
        new("FindDuplicates",     "Find duplicates",              "Files and tools", ActionScope.Editor),
        new("BulkRename",         "Rename files",                 "Files and tools", ActionScope.Editor),
        new("ConvertImages",      "Convert images",               "Files and tools", ActionScope.Editor),
        new("ResizeImages",       "Resize images",                "Files and tools", ActionScope.Editor),
        new("OpenSettings",       "Settings",                     "Files and tools", ActionScope.Editor),

        new("ShowFullView",       "Show the full view",           "View", ActionScope.Editor),
        new("ToggleSeekbar",      "Show or hide the seekbar",     "View", ActionScope.Editor),
        new("ToggleToolbar",      "Show or hide the toolbar",     "View", ActionScope.Editor),

        new("LoadPlaylistFile",   "Load a playlist",              "Playlists", ActionScope.Editor),
        new("AddCurrentToPlaylist","Add the current video",       "Playlists", ActionScope.Editor),
    };

    /// <summary>The action with this id, or null — a settings file can name one that no longer exists.</summary>
    public static BindableAction? ById(string id) =>
        All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));
}
