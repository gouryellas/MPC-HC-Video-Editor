# MPC-HC Video Editor (C# / WPF)

<p align="center"><img src="Assets/logo.png" alt="MVE" width="200"></p>

Create bookmarks with a hotkey to merge, split, and trim video clips via ffmpeg with MPC-HC. There are also a lot of other features that allow you to: compress video to a target size, add a watermark, remove silences, strip audio, strip metadata, convert video, crop video, apply video effects (flip, mute, fade, rotate), extract frame thumbnails, export clips as gifs, bulk image convert, bulk image resize, bulk image rotate, sort a folder of images into sets, organize a folder by file type, rename a folder by your own rules, find duplicate files, extract image metadata, create custom anchors for filename tags, create explorer shortcuts, create and manage playlists, rebind every key, customize the look and view, and more.

![The main window showing three bookmarked clips as rows, with their times, lengths and speed sliders, the waveform timeline with a bracket at each end of every cut, and the first and last frame of the selected clip](Assets/screenshots/view-list.png)

**Which MPC-HC.** Every mention of MPC-HC here means [clsid2's fork](https://github.com/clsid2/mpc-hc), the actively maintained one. That is the build this editor is written against.

**Portable.** No installer. Some backup data is stored in appdata, but it still retains its portability.

## Multiple Views

![The storyboard in the cards layout: each cut is a card with its frame, the checkbox and number over the top left of the picture, the chapter name along the foot of it, and the times and length centred underneath](Assets/screenshots/view-cards.png)

![The storyboard in the contact sheet layout: a row of small frames, each with the checkbox and number over its top left and the times and length along a bar at its foot](Assets/screenshots/view-contact-sheet.png)

![The storyboard in the detail layout: one cut per full-width row, the frame on the left and the number, name, times, length and speed beside it](Assets/screenshots/view-detail.png)

![The storyboard in the filmstrip layout: each cut shows its opening and closing frame next to each other, with the start time, length and end time underneath](Assets/screenshots/view-filmstrip.png)

## Customization

Right-click the seekbar for its own settings, or Options for the rest.

![The Customize seekbar window, offering four ways to mark a cut — classic brackets, plain lines, chevrons, or nothing — with a transparency slider and a switch for the filled position bar](Assets/screenshots/customize-seekbar.png)

![The Seekbar colors window, with a live preview at the top and separate palettes for the position bar, the border, the background, the brackets and the waveform, each able to follow the theme or take a colour of its own](Assets/screenshots/seekbar-colors.png)

![The Save thumbnails window, asking how often to take a frame and how wide each should be, whether to write one image per frame or a single tiled sheet, and where they should go](Assets/screenshots/save-thumbnails.png)

![The Convert images window, with the output format chosen from a list and a choice of writing each file beside its original, into the Save to folder, or somewhere else](Assets/screenshots/convert-images.png)

![The Export as animation window, offering GIF or animated WebP with the trade-offs of each spelled out, and fields for the frame rate and width](Assets/screenshots/export-animation.png)

![The Resize images window, with standard sizes from a list, a choice of fitting inside, filling and cropping, or stretching, and where the resized copies should be written](Assets/screenshots/resize-images.png)

![The Scan for cuts window, with silence, black frames and scene changes as the three things that can mark the end of a clip, the thresholds for each, and a list of proposed clips to review before accepting](Assets/screenshots/find-clips.png)

![The Crop window, showing a frame from the video with nothing drawn on it yet and the instruction to drag a box on the picture, a row of shape presets, and a choice between cropping the marked cuts or the whole video](Assets/screenshots/crop.png)

**Upgrading keeps your settings.** A spare `settings.json` is kept in
`%APPDATA%\MPC-HC Video Editor\` and restored only when none is found beside the
executable — so delete-and-unpack upgrades carry over, and a deliberately fresh
copy stays fresh.

<details>
<summary>Settings, in seven tabs</summary>

**Keybindings** rebinds every action, and **Advanced** puts every setting in the
program on one page. The five below have their own screenshots.

<table>
<tr>
<td width="50%"><strong>General</strong> — theme, run mode, instances</td>
<td width="50%"><strong>Output</strong> — format, quality, encoder</td>
</tr>
<tr>
<td><img src="Assets/screenshots/settings-general.png" alt="The Settings window on the General tab, showing the color theme picker, the run mode and the single-instance options" width="100%"></td>
<td><img src="Assets/screenshots/settings-output.png" alt="The Output tab, showing the default output format, the encoding quality and the H.264 encoder choice with unavailable GPU encoders grayed out" width="100%"></td>
</tr>
<tr>
<td><strong>Cleanup</strong> — what is deleted, and where it goes</td>
<td><strong>Player</strong> — web interface port, polling, ffmpeg</td>
</tr>
<tr>
<td><img src="Assets/screenshots/settings-cleanup.png" alt="The Cleanup tab, showing what happens to the original video and the bookmarks file after an operation, and the Recycle Bin option" width="100%"></td>
<td><img src="Assets/screenshots/settings-player.png" alt="The Player tab, showing the detected MPC-HC web interface port, the polling speed and the ffmpeg folder" width="100%"></td>
</tr>
<tr>
<td colspan="2" align="center"><strong>Overlay</strong> — corner, opacity, click-to-seek</td>
</tr>
<tr>
<td colspan="2" align="center"><img src="Assets/screenshots/settings-overlay.png" alt="The Overlay tab, showing the corner the compact overlay parks in and its background opacity" width="50%"></td>
</tr>
</table>

</details>

---

## Bookmarks

A bookmark is a **timestamp pair**: the hotkey opens it, the hotkey closes it.

- **Cuts may touch but not overlap**, and new marks must land at or after the
  latest one. Refused marks are not added, and the reason appears over the
  player.
- Closing a bookmark at or before its start is refused; the bookmark stays open.
- **Undo last bookmark** removes the last single timestamp, not the pair.
- **Enter time / range…** accepts `90`, `1:30`, `1:02:03`, `22s`, `5m`, `1h`,
  `1m30s` and ranges like `1:00 - 2:30`.
- **Edit bookmarks** opens the CSV in a text editor; changes are picked up when
  the window regains focus.
- **Scan for cuts…** scans for silence, black frames or scene changes
  and proposes cuts to review before accepting — appended or replacing.
- **Play all** / **Play selected** seek the player to each cut and play it for
  its effective duration.
- Per cut: a **speed slider** (0.25x–2.0x), and **Flip**, **Rotate**, **Mute**,
  **Fade** and **Crop**. These act on the checked cuts, or on the highlighted row
  when nothing is checked.
- Only complete pairs can be checked. Clicking a timestamp seeks the player.
- **Ctrl+Z / Ctrl+Y** step back and forward through changes to the cuts.
- The **timeline** carries position, length, a bracket at each end of every cut
  and the audio waveform behind it. Click to seek.

The CSV format matches the original AutoHotkey version, is saved next to the
video, and is never created empty.

---

## Actions

Output filenames use the active **naming tag** — `vacation.mp4` →
`vacation[done].mp4` — or the source's own name when the tag is **None**.

**Video**

- **Merge** — the checked cuts, all of them, or files you pick when nothing is
  loaded. Always available. Files picked from Explorer are listed in the
  bookmarks area with a step tracker, and are written to your Save-to folder.
- **Split** — one clip per cut.
- **Crop** — drag the area to keep on a still frame, per cut or across a whole
  video.
- **Convert files to MP4…** — several files at once.
- **Compress to size…** — pick videos and a target of 10, 25, 50 or 100 MB, or
  your own. Each is re-encoded to fit under it, shrinking the picture only if it
  has to. Videos already under the size are left alone.
- **Add watermark…** — text or an image, in a corner or the centre, with its own
  size and transparency. Sizes are a share of the picture, so one setting suits
  videos of any size.
- **Remove silences…** — finds the silent stretches and writes a copy without
  them. You set how quiet counts as silent, how long a silence must be, and how
  much padding to keep either side.
- **Export as chapters…** (Bookmarks ▸ Edit) — one file with the cuts as chapter
  marks, streams copied, so it is lossless.

**Audio**

- **Strip audio…** — an MP3, a silent copy of the video, or both. The silent
  copy is not re-encoded. The source is untouched.

**Files**

- **Find duplicates…** — pick a folder, optionally with subfolders, and scan by
  kind: images, videos, audio, documents, executables, or everything. Deep scan
  looks harder and takes longer. It can also report folders sharing a name. The
  steps show as a checklist that rules each one through as it finishes, the step
  under way can be skipped, and every result says how sure it is.
- **Organize files…** — sorts a folder into one folder per kind: Images, Videos,
  Audio, Documents, Applications, Archives, Other. Shortcuts and programs both
  land in Applications.
- **Rename files…** — pick a folder and apply naming rules to all of it. Simple
  does the basic tidying: lower case, odd characters removed, spaces closed up.
  Custom builds rules and conditions of your own, saved for reuse. Three match
  modes: **Precise** is exact, **Variant** matches "wave" to "waves", "waved"
  and "waving", **Irregular** matches "go" to "goes", "going", "gone" and
  "went". Regex is supported if you turn it on.
- **Strip metadata…** — writes copies of videos and photos without their hidden
  details: location, camera, dates, titles and comments. Nothing is re-encoded.
  The original can be deleted afterwards, following your delete settings.

**Images**

- **Save the frame on screen…** — the current frame as a full-size PNG.
- **Save thumbnails…** — a frame every *n* seconds, as separate images or one
  tiled sheet.
- **Export bookmarks as GIF / WebP…** — each checked cut as an animation, no
  sound. Frame rate and width decide the size.
- **Image conversion** — PNG, JPG, JPEG, BMP, GIF, TIFF, ICO.
- **Resize images…** — standard sizes from VGA to 4K, or your own, fitting
  inside, filling and cropping, or stretching.
- **Rotate images…** — turns a batch the same way, a quarter or a half turn.
- **Sort images…** — groups a jumbled folder into sets of similar pictures and
  renames them so name order is set order. Pictures are ordered by the time they
  were taken, not by filename. The grouping is shown before anything is renamed
  and can be corrected: drag a set onto another to join them, drag a picture
  between sets, right-click a picture to start a new set there. A sensitivity
  slider sets how readily a set is broken, and an offset moves every boundary by
  a number of pictures. ▶ on a set header runs that one set on its own. Each set
  can go in a folder of its own, or you can ignore the grouping and number the
  whole folder in one run. It does not always succeed.
- **Image info…** — dimensions, camera and EXIF, plus PNG text chunks and the
  generation settings written by ComfyUI and A1111.

Convert and Resize ask where to write: beside each source, the Save-to folder,
or somewhere else.

### Toolbar

Drag a button onto another to reorder the row; the order is saved. A press that
does not move is still a click.

**Right-click the toolbar ▸ Customize toolbar** (also under Options) opens the
editor: your toolbar above, every available action below, drag between the two
or double-click. Spacers, an expander and row breaks sit with the actions. A
button added in a later release waits there rather than appearing on a toolbar
you have arranged. **Reset toolbar order** puts it back.

Every action can go on the toolbar, the newer ones included — Compress to size,
Add watermark, Remove silences, Strip metadata, Find duplicates, Rename files,
Organize files, Rotate images, Sort images and Processing order. Your folder
shortcuts can go there too; they keep the folder icon and the shortcut's name
even with small buttons on.

**Change button colors** paints each family — video, audio, images, everything
else — a colour, the theme's colour, or none. **Small button icons** (Settings)
drops the labels.

### Filenames

When a name is taken you are asked to **Overwrite**, **Increment** (`[done]` →
`[done2]`) or **Rename**, repeating until the name is free.

Names the app writes allow letters, numbers, dash, underscore, brackets and
parentheses — no spaces, no doubled punctuation. A name that breaks the rules
prompts for a replacement with a correction pre-filled. Source files are never
renamed.

---

## Views

**View ▸ Switch views automatically** is the whole of the view control, and is on
by default. A compact overlay lists the bookmarks while MPC-HC is active; the
full window returns the moment it is not. The overlay never takes focus and
appears on the monitor the player is on.

- **X** over the overlay brings the full window back, leaving a fullscreen
  player's fullscreen on the way.
- With the setting off the full window stays up, and the hotkey confirms each
  press with a brief on-screen message.
- **Settings ▸ Overlay** sets the corner, the background opacity, and whether
  the overlay's timestamps seek — on, at the cost of that corner no longer
  passing clicks through to the video.

Running an action shows progress above the status bar: file *n* of *m*, the
current step, percentage, elapsed and remaining. Routine messages go to the
status bar; dialogs are kept for destructive actions, real failures and input.

---

## Files and folders

- **Save to:** — where merge, split, convert and strip audio write. Follows the
  video's folder until you pick one, then holds for the session. **Working
  directory** sets it to the folder the loaded video came from.
- **Quick save:** — used only by the one-click save button on each row.
  Persisted.
- **Quick save shortcuts** (File menu) point Quick save at a folder.
  **Shortcuts** (own menu) just open folders in Explorer.
- **History** lists recently played videos. Dead entries are pruned when clicked.
- **Drag and drop** a video, `.csv` or playlist onto the window to load it. With
  nothing loaded, each heading in the right-hand panel offers an open icon.

---

## Playlists

Reads `.pls`, `.m3u8` and `.m3u` from the playlist folder.

- **Load playlist…** makes that playlist the active one in the editor. It does
  not open a video in MPC-HC. The active playlist is where **Add current video**
  and **+ to playlist** send things.
- **Open all** loads the whole playlist into MPC-HC's own queue, missing entries
  notwithstanding, and plays the first video.
- Each playlist expands to its videos. **View playlist content** opens the file
  in a text editor.
- **Add current video** appends to the active playlist, or asks which one.
  **Add files…** takes files you pick in Explorer. **Add selected clips to…**
  sends the clips you have just processed straight to a playlist of your choice.
- **Find moved files…** repoints entries whose files have moved; **Remove missing
  entries** drops the ones that are gone. Entries on a disconnected drive are
  left alone either way.
- Dropping a playlist onto the window loads it, and asks whether to add its
  videos to MPC-HC as well.

---

## Options and settings

- **Naming tags** — click one to activate it (marked ✓), or **None**. Add and
  manage them here; **Settings ▸ Output** also has a filename template with
  variables for the clip number, start, end and length.
- **Themes** — five, light and dark, applied as you pick them.
- **UI scale** — 75% to 200%.
- **Output** — container, quality, H.264 encoder, fade length, and loudness
  evening-out across clips (EBU R128).
- **Cut accuracy** — **Fast** copies without re-encoding, **Precise** cuts
  exactly on the marked frame, and **Smart** does both: it starts where you
  marked but re-encodes only the first second or two and copies the rest. Nearly
  as fast as Fast, nearly as accurate as Precise. Smart is the default, and
  applies to H.264 video — anything else, or a cut carrying crop, flip, speed,
  fade or mute, is re-encoded in full as before.
- **Translations** — foreign words in filenames are turned into English when a
  file is named or renamed. Spanish, Russian and French lists download under
  **Settings ▸ Output**. A word that is already English is left alone.
- **Cleanup** — what happens to the source and the bookmark file afterwards.
  **Delete files to the Recycle Bin** is on by default and covers every deletion,
  including the automatic ones. Volumes without a Recycle Bin delete outright.
- **Player** — web interface port, polling speed, ffmpeg folder.
- **Running** — as an ordinary window or in the notification area, and whether a
  second launch opens a second copy.
- **Settings ▸ Advanced** — every setting in the program on one page.
- **Help ▸ About** lists every release with its notes; **Help ▸ Licenses** is
  separate. **Help ▸ Check for updates** asks GitHub whether a newer release
  exists.

Setting something from a menu leaves the menu open rather than closing it.

## Keybindings

**Settings ▸ Keybindings** rebinds every action in the program. Click the globe
beside an action to make that one global, so it fires while another window has
focus.

A key can be set from four places and each refuses what the others have taken —
another action, the timestamp hotkey, or the window's own undo and redo.
**Prevent duplicate MPC-HC keybind** covers every binding rather than only the
global ones, since MPC-HC hears its own global keys from behind this window.

## Hotkey

**Set timestamp hotkey…** captures any key, combination, or the middle and side
mouse buttons. The binding persists.

It is global, but fires only while **MPC-HC or this program is active, with a
video open** — everywhere else the press is passed along untouched, so the
default middle-mouse binding still opens links in a browser. With the seekbar's
hover preview, a cut can be marked from either window without switching focus
between them.

---

## Requirements

- **.NET 8 SDK** to build. The published build is self-contained.
- **`ffmpeg.exe` and `ffprobe.exe`** beside the executable, in an `ffmpeg\`
  subfolder, or on `PATH` — searched in that order, and validated by running
  them rather than merely found.
- **MPC-HC** ([clsid2's fork](https://github.com/clsid2/mpc-hc)) for anything
  that reads or drives the player.

## Building

See [BUILD.md](BUILD.md) for the portable publish command.

```bash
dotnet restore
dotnet build -c Release
```

## Project layout

```
Dialogs/     Settings, CustomizeToolbar, ButtonColors, Crop, Thumbnails,
             ResizeImages, RotateImages, ConvertImages, SortImages,
             OrganizeFiles, BulkRename, RenameWords, RuleTest, Duplicates,
             Compress, Watermark, RemoveSilences, ImageInfo, ExportAnimation,
             StripAudio, DetectBookmarks, ProcessingOrder, CaptureHotkey,
             About, Diagnostics, RenameFile, Conflict, and the rest
Helpers/     Converters, Diagnostics, FileNameRules, NameTemplate,
             PortablePaths, RecycleBin, ShellIcons, TimelineRanges,
             ToolbarRowPanel, UiScale, UndoHistory
Models/      BindableAction, Bookmark, EditSession, HotkeyBinding,
             MergeFileItem, ShortcutEntry, SuffixEntry, ToolbarItem,
             WindowPlacement
Services/    Bookmark, BookmarkDetection, ButtonColors, Changelog,
             DuplicateScanner, FFmpeg, FileCategories, FileOrganizer,
             FilenameRules, Hotkey, ImageConversion, ImageMetadata,
             MetadataStripper, MpcHc, Playlist, SceneSorter, ScreenFit,
             Settings, Theme, Thumbnail, Toast, Translations, TrayIcon,
             UpdateCheck
ViewModels/  MainViewModel — all commands and menu enablement
Views/       MainWindow, MinimalWindow, ToastWindow
```
