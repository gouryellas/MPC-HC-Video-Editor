using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.ViewModels;

/// <summary>
/// The keys bound to actions: which command each action is, and the two ways
/// a press arrives — the system-wide hook for the global ones, the window's
/// own input bindings for the rest.
/// </summary>
public partial class MainViewModel
{
    /// <summary>
    /// Every bindable action's command, by the action's id.
    /// </summary>
    /// <remarks>
    /// Built on demand rather than held, because the commands the source
    /// generator makes are properties on this object and this runs after
    /// they exist. An id in the catalogue with no command here is skipped
    /// rather than bound, so a row that does nothing is the worst a mismatch
    /// can produce.
    /// </remarks>
    public IReadOnlyDictionary<string, ICommand> ActionCommands => new Dictionary<string, ICommand>
    {
        // While watching.
        ["InsertBookmark"]      = InsertBookmarkCommand,
        ["QuickSaveLast"]       = QuickSaveLastBookmarkCommand,
        ["UndoLastBookmark"]    = UndoLastBookmarkCommand,
        ["SplitAtPlayhead"]     = SplitAtPlayheadCommand,
        ["SaveCurrentFrame"]    = SaveCurrentFrameCommand,
        ["BringEditorToFront"]  = ShowFullViewCommand,
        ["BringPlayerToFront"]  = BringMpcToFrontCommand,
        ["TogglePause"]         = TogglePauseCommand,

        // Bookmarks.
        ["SelectAll"]           = SelectAllCommand,
        ["SelectNone"]          = SelectNoneCommand,
        ["ToggleSelectAll"]     = ToggleSelectAllCommand,
        ["DeleteSelected"]      = DeleteSelectedCommand,
        ["UndoEdit"]            = UndoEditCommand,
        ["RedoEdit"]            = RedoEditCommand,
        ["SaveBookmarks"]       = SaveBookmarksCommand,
        ["EnterTimeManual"]     = EnterTimeManualCommand,
        ["EditBookmarks"]       = EditBookmarksCommand,
        ["PlaySelected"]        = PlaySelectedCommand,
        ["PlayAll"]             = PlayAllCommand,
        ["DetectBookmarks"]     = DetectBookmarksCommand,
        ["ScanEditPoints"]      = ScanEditPointsCommand,
        ["ExportCutList"]       = ExportCutListCommand,
        ["ImportCutList"]       = ImportCutListCommand,
        ["SyncBookmarks"]       = SyncBookmarksCommand,

        // Operations.
        ["MergeSelected"]       = MergeSelectedCommand,
        ["SplitSelected"]       = SplitSelectedCommand,
        ["ConvertFiles"]        = ConvertFilesCommand,
        ["StripAudio"]          = StripAudioCommand,
        ["RemoveSilences"]      = RemoveSilencesCommand,
        ["CompressToSize"]      = CompressToSizeCommand,
        ["ExportAnimation"]     = ExportAnimationCommand,
        ["SaveThumbnails"]      = SaveThumbnailsCommand,
        ["ExportChapters"]      = ExportChaptersCommand,
        ["AddWatermark"]        = AddWatermarkCommand,
        ["StripMetadata"]       = StripMetadataCommand,

        // Clip effects.
        ["CropSelected"]        = CropSelectedCommand,
        ["RotateSelected"]      = RotateSelectedCommand,
        ["ToggleFlip"]          = ToggleFlipCommand,
        ["FadeIn"]              = FadeInCommand,
        ["FadeOut"]             = FadeOutCommand,
        ["ToggleFade"]          = ToggleFadeCommand,
        ["ToggleMute"]          = ToggleMuteCommand,

        // Files and tools.
        ["OpenFile"]            = OpenFileCommand,
        ["OpenBookmarkFile"]    = OpenBookmarkFileCommand,
        ["RevealVideo"]         = RevealVideoCommand,
        ["FindDuplicates"]      = FindDuplicatesCommand,
        ["BulkRename"]          = BulkRenameCommand,
        ["OrganizeFiles"]       = OrganizeFilesCommand,
        ["ConvertImages"]       = ConvertImagesCommand,
        ["ResizeImages"]        = ResizeImagesCommand,
        ["RotateImages"]        = RotateImagesCommand,
        ["SortImages"]          = SortImagesCommand,
        ["OpenSettings"]        = OpenSettingsCommand,

        // View.
        ["ShowFullView"]        = ShowFullViewCommand,
        ["ToggleSeekbar"]       = ToggleSeekbarCommand,
        ["ToggleToolbar"]       = ToggleToolbarCommand,
        ["ToggleMenubar"]       = ToggleMenubarCommand,
        ["ShowListView"]        = ShowListViewCommand,
        ["ShowSlidesView"]      = ShowSlidesViewCommand,
        ["ShowCompactView"]     = ShowCompactViewCommand,
        ["ShowFilmView"]        = ShowFilmViewCommand,
        ["ShowDetailedView"]    = ShowDetailedViewCommand,

        // Playlists.
        ["LoadPlaylistFile"]    = LoadPlaylistFileCommand,
        ["AddCurrentToPlaylist"] = AddCurrentToPlaylistCommand,
    };

    /// <summary>
    /// Raised when the bindings change, for the window to rebuild its own
    /// input bindings from <see cref="EditorBindings"/>.
    /// </summary>
    public event Action? KeybindingsChanged;

    /// <summary>Whether the user has made this action global.</summary>
    private bool IsGlobal(string id) =>
        _settings.Current.GlobalKeybindings.Contains(id, StringComparer.Ordinal);

    /// <summary>The bindings on actions that are not global, as key combinations.</summary>
    public IReadOnlyList<(string Id, HotkeyBinding Binding, ICommand Command)> EditorBindings
    {
        get
        {
            var commands = ActionCommands;
            var result = new List<(string, HotkeyBinding, ICommand)>();

            foreach (var (id, binding) in StoredBindings())
            {
                if (BindableActions.ById(id) is null || IsGlobal(id)) continue;
                if (binding.Kind != HotkeyBinding.HotkeyKind.Keyboard) continue;
                if (!commands.TryGetValue(id, out var command)) continue;
                result.Add((id, binding, command));
            }

            return result;
        }
    }

    /// <summary>What is stored, as bindings, skipping anything unreadable.</summary>
    private IEnumerable<(string Id, HotkeyBinding Binding)> StoredBindings()
    {
        foreach (var pair in _settings.Current.Keybindings)
        {
            var binding = HotkeyBinding.Parse(pair.Value);
            if (binding.Kind == HotkeyBinding.HotkeyKind.None) continue;
            yield return (pair.Key, binding);
        }
    }

    /// <summary>
    /// Hands the bindings to the hook and tells the window to rebuild its
    /// own. Called at startup and whenever Settings is saved.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every binding goes to the hook, window-only ones included, each marked
    /// with which it is. The hook runs the global ones; for the rest it is
    /// only there to keep the key from the player, which "prevent duplicate
    /// MPC-HC keybind" asks for whatever kind of action the key is on — MPC-HC
    /// hears its own global keys from behind this window too. The window still
    /// matches those itself whenever the key is not being swallowed.
    /// </para>
    /// <para>
    /// The hook is restarted rather than left alone: a mouse button bound to
    /// an action needs the mouse hook installed, which it may not be if the
    /// timestamp hotkey is a key.
    /// </para>
    /// </remarks>
    public void ApplyKeybindings()
    {
        var commands = ActionCommands;
        var actions = new List<(string, HotkeyBinding, bool)>();

        foreach (var (id, binding) in StoredBindings())
        {
            if (BindableActions.ById(id) is null) continue;
            if (!commands.ContainsKey(id)) continue;
            actions.Add((id, binding, IsGlobal(id)));
        }

        _hotkeys.Actions = actions;

        // Nothing to listen for and no timestamp hotkey either: no reason for
        // a hook at all. Otherwise make sure the right ones are installed.
        if (actions.Count == 0 && _hotkeys.Binding.Kind == HotkeyBinding.HotkeyKind.None)
            _hotkeys.Stop();
        else
            _hotkeys.Start();

        KeybindingsChanged?.Invoke();
    }

    /// <summary>
    /// Tells the hook which window is ours and whether a box in it has the
    /// focus, both of which it needs to decide whether to swallow a press.
    /// </summary>
    public void SetEditorWindow(IntPtr handle) => _hotkeys.EditorWindow = handle;

    /// <inheritdoc cref="SetEditorWindow"/>
    public void SetTyping(bool typing) => _hotkeys.Typing = typing;

    /// <summary>Runs the action a global binding fired.</summary>
    /// <remarks>
    /// Only while MPC-HC or this window is in front — the timestamp hotkey's
    /// own rule. The hook hears every press on the machine, and without this
    /// a global action went off in whatever program happened to have the
    /// focus: a key bound to Merge, pressed while typing in a browser, merged.
    ///
    /// And not while this window is typing into a box, for the same reason
    /// the timestamp hotkey stands aside there.
    /// </remarks>
    private void OnBoundAction(string id)
    {
        var ownWindowActive = Application.Current?.MainWindow?.IsActive == true;
        if (!_mpc.IsForeground() && !ownWindowActive) return;

        if (ownWindowActive &&
            System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)
            return;

        if (!ActionCommands.TryGetValue(id, out var command)) return;
        if (!command.CanExecute(null)) return;
        command.Execute(null);
    }

    /// <summary>
    /// Quick saves the most recent finished bookmark, so a clip can be cut
    /// and written without leaving the player.
    /// </summary>
    /// <remarks>
    /// The last complete one rather than the selected one: nothing is
    /// selected while the player is in front, and the one just closed is the
    /// one the press is about.
    /// </remarks>
    [RelayCommand]
    private async Task QuickSaveLastBookmark()
    {
        var last = _inserted is { IsValid: true } && Session.Bookmarks.Contains(_inserted)
            ? _inserted
            : Session.Bookmarks.LastOrDefault(b => b.IsValid);
        if (last is null)
        {
            _toast.Show("Nothing to save", "No finished bookmark yet", "⚠", force: true);
            return;
        }

        await QuickSaveClipAsync(last);
    }
}
