using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MpcHcVideoEditor.Dialogs;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.ViewModels;

/// <summary>
/// Insert bookmark: pick a gap between pairs, or the inside of one, then mark
/// the new pair there with the usual hotkey while the player is held in it.
/// </summary>
/// <remarks>
/// The half-made pair is kept here rather than in the list, so canceling has
/// nothing to undo and every other action sees the bookmarks as they were.
/// </remarks>
public partial class MainViewModel
{
    /// <summary>What the banner says. Empty while nothing is being inserted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInserting))]
    private string _insertBanner = string.Empty;

    public bool IsInserting => _gap is not null;

    private InsertGap? _gap;
    private double? _insertStart;
    private DispatcherTimer? _insertTimer;

    private bool _insertChecking;
    private DateTime _snapHoldUntil;

    /// <summary>
    /// Where the player landed after being pushed up to the gap, or NaN until
    /// read. A seek can land short on a keyframe, and pushing again while it
    /// plays forward from there would never let it arrive.
    /// </summary>
    private double? _landedShort;

    /// <summary>
    /// The pair last inserted. It sits in the middle of the list, so "the last
    /// bookmark" is this one and not the bottom row. Forgotten as soon as
    /// anything else is added.
    /// </summary>
    private Bookmark? _inserted;

    [RelayCommand(CanExecute = nameof(CanSetTimestamp))]
    private async Task InsertBookmark()
    {
        // Run again: cancels before the start is set, sets the end after it.
        if (_gap is not null)
        {
            if (_insertStart is null) CancelInsert();
            else MarkInsert();
            return;
        }

        if (IsBusy || IsPlayingCuts)
        {
            Warn("Another operation is running — wait for it to finish.");
            return;
        }
        if (!_mpc.IsRunning)
        {
            Warn("Open a video in MPC-HC first.");
            return;
        }
        if (OpenBookmark is { } open)
        {
            Warn($"Not added — close bookmark {open.Index} first.");
            ShowRefusal("Bookmark not added", $"Close bookmark {open.Index} first.");
            return;
        }

        var gaps = InsertGaps();
        if (!gaps.Any(g => g.Fits))
        {
            var why = gaps.Count == 0 ? "there are no bookmarks to insert between"
                                      : "there is no room between the bookmarks";
            Warn($"Not added — {why}.");
            ShowRefusal("Bookmark not added", char.ToUpper(why[0]) + why[1..] + ".");
            return;
        }

        var video = Session.VideoPath;
        var before = CaptureBookmarks();

        var dialog = new InsertGapDialog(gaps) { Owner = InsertDialogOwner() };
        if (dialog.ShowDialog() != true || dialog.Gap is not { } gap) return;

        // The list or the video can change behind an open window.
        if (_gap is not null || Session.VideoPath != video || !before.SequenceEqual(CaptureBookmarks()))
            return;

        _gap = gap;
        _insertStart = null;
        _landedShort = null;
        InsertBanner = $"Inserting {gap.Where}";

        _mpc.BringToFront();
        _snapHoldUntil = DateTime.UtcNow.AddSeconds(1);
        if (!await _mpc.SeekToAsync(gap.Jump))
            Warn($"Seek failed — {_mpc.LastSeekFailureReason}");

        if (_gap != gap) return;

        _insertTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background,
            (_, _) => HoldInGap(), Application.Current.Dispatcher);
        _insertTimer.Start();
    }

    /// <summary>
    /// Everywhere a pair can go, in time order: before the first, between each
    /// two, and inside each one. A pair inside another is kept as its own
    /// bookmark and the outer one is left whole.
    /// </summary>
    private List<InsertGap> InsertGaps()
    {
        var pairs = Session.Bookmarks.Where(b => b.IsValid).OrderBy(b => b.StartSeconds).ToList();
        var gaps = new List<InsertGap>();

        for (var i = 0; i < pairs.Count; i++)
        {
            var pair = pairs[i];

            // Pairs still open around this one hold it; the rest are behind it.
            var earlier = pairs.Take(i).ToLookup(p => p.EndSeconds >= pair.EndSeconds);
            var from = Math.Max(
                earlier[true].Select(p => p.StartSeconds).DefaultIfEmpty(0).Max(),
                earlier[false].Select(p => p.EndSeconds).DefaultIfEmpty(0).Max());

            // Named by the numbers either side, which is what the new pair
            // will sit between. Listed even with no room, as "too short".
            gaps.Add(new InsertGap(
                i == 0 ? "before " + pair.Index
                       : $"between {pairs[i - 1].Index} and {pair.Index}",
                from, pair.StartSeconds, from + 1));

            gaps.Add(Inside(pair, pairs));
        }

        return gaps;
    }

    /// <summary>The inside of one pair, jumping to the first stretch of it still free.</summary>
    private static InsertGap Inside(Bookmark outer, IReadOnlyList<Bookmark> pairs)
    {
        var held = pairs.Where(p => !ReferenceEquals(p, outer)
                                    && p.StartSeconds >= outer.StartSeconds
                                    && p.EndSeconds <= outer.EndSeconds);

        var free = outer.StartSeconds;
        foreach (var inner in held)
        {
            if (inner.StartSeconds - free >= 2) break;
            free = Math.Max(free, inner.EndSeconds);
        }

        var jump = outer.EndSeconds - free >= 2 ? free + 1 : outer.EndSeconds;

        return new InsertGap("inside " + outer.Index, outer.StartSeconds, outer.EndSeconds, jump);
    }

    /// <summary>
    /// The pair already in the stretch that [start, end] would run into, if
    /// any. One that holds the whole stretch is what is being inserted into.
    /// </summary>
    private Bookmark? InTheWay(InsertGap gap, double start, double end) =>
        Session.Bookmarks.FirstOrDefault(b =>
            b.IsValid
            && !(b.StartSeconds <= gap.From && b.EndSeconds >= gap.To)
            && (start == end ? start >= b.StartSeconds && start < b.EndSeconds
                             : start < b.EndSeconds && b.StartSeconds < end));

    /// <summary>The list position of a pair starting at <paramref name="start"/>.</summary>
    private int InsertPosition(double start)
    {
        var later = Session.Bookmarks.ToList().FindIndex(b => b.StartSeconds > start);
        return later < 0 ? Session.Bookmarks.Count : later;
    }

    private static Window? InsertDialogOwner() =>
        Editor() is { IsVisible: true, WindowState: not WindowState.Minimized } editor ? editor : null;

    /// <summary>Sends the player back if it has left the gap.</summary>
    private async void HoldInGap()
    {
        if (_gap is not { } gap || _insertChecking) return;

        if (!_mpc.IsRunning)
        {
            CancelInsert();
            return;
        }

        // Not while the mouse is down: that is a seekbar being dragged.
        if (DateTime.UtcNow < _snapHoldUntil || (GetAsyncKeyState(0x01) & 0x8000) != 0) return;

        _insertChecking = true;
        try
        {
            var (position, duration, _) = await _mpc.GetFreshPositionAsync();
            if (_gap != gap || duration <= 0) return;

            var playing = _mpc.GetPlaybackState().State == MpcHcService.PlaybackState.Playing;

            if (position > gap.To + 0.25 || (playing && position >= gap.To))
            {
                // Reached the next pair: stop there. Pausing when unsure does no
                // harm, and playing on from the edge would only cross it again.
                if (playing || position > gap.To + 0.25)
                {
                    _mpc.Pause();
                    SetVideoPlaying(false);
                }
                if (position > gap.To + 0.25) await SnapTo(Math.Floor(gap.To));
            }
            else if (position < gap.From - 0.5)
            {
                if (_landedShort is { } landed && double.IsNaN(landed))
                    _landedShort = position;
                else if (_landedShort is null || position < _landedShort - 0.5)
                {
                    _landedShort = double.NaN;
                    await SnapTo(Math.Ceiling(gap.From));
                }
            }
            else
            {
                _landedShort = null;
            }
        }
        finally
        {
            _insertChecking = false;
        }
    }

    private async Task SnapTo(double seconds)
    {
        _snapHoldUntil = DateTime.UtcNow.AddMilliseconds(600);
        await _mpc.SeekToAsync(seconds);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    /// <summary>The bookmark hotkey while inserting: the start, then the end.</summary>
    private void MarkInsert()
    {
        if (_gap is not { } gap) return;

        var (current, duration) = _mpc.GetPlaybackPosition();
        if (duration > 0 || current > 0) Session.CurrentTimeSeconds = current;
        var time = Session.CurrentTimeSeconds <= 0 ? 1 : Session.CurrentTimeSeconds;

        if (time < gap.From - 0.5 || time > gap.To + 0.5)
        {
            var why = $"{Bookmark.FormatTime(time)} is not {gap.Where}";
            Warn($"Not added — {why}.");
            ShowRefusal("Bookmark not added", why + ".");
            return;
        }

        time = Math.Clamp(time, gap.From, gap.To);

        if (_insertStart is not { } start)
        {
            if (time > gap.To - 1)
            {
                Warn($"Not added — no room left before {Bookmark.FormatTime(gap.To)}.");
                ShowRefusal("Bookmark not added", "Start earlier.");
                return;
            }

            if (InTheWay(gap, time, time) is { } held)
            {
                Warn($"Not added — {Bookmark.FormatTime(time)} is inside bookmark {held.Index}.");
                ShowRefusal("Bookmark not added", $"That is inside bookmark {held.Index}.");
                return;
            }

            _insertStart = time;
            var next = InsertPosition(time) + 1;
            InsertBanner = $"Inserting {gap.Where} — start {Bookmark.FormatTime(time)}";
            Log($"Bookmark {next} set at {Bookmark.FormatTime(time)}  (press again to close)", StatusLevel.Blue);
            _toast.Show($"Bookmark {next} set",
                        $"{Bookmark.FormatTime(time)} — press again to close",
                        force: NeedsHotkeyToast);
            return;
        }

        var number = InsertPosition(start) + 1;

        if (time <= start)
        {
            Warn($"Cannot close bookmark {number} at {Bookmark.FormatTime(time)} — seek past its start and press again.");
            ShowRefusal($"Bookmark {number} still open",
                        $"A closing time has to come after {Bookmark.FormatTime(start)}");
            return;
        }

        if (InTheWay(gap, start, time) is { } clash)
        {
            Warn($"Closing at {Bookmark.FormatTime(time)} would run over bookmark {clash.Index} — " +
                 $"bookmark {number} is still open");
            ShowRefusal($"Would overlap bookmark {clash.Index}", $"Close it before {clash.StartDisplay}");
            return;
        }

        // Ended before the list is touched: a change to it cancels an insert.
        EndInsert();

        var bookmark = new Bookmark { Index = number, StartSeconds = start, EndSeconds = time };
        Session.Bookmarks.Insert(number - 1, bookmark);
        Renumber();
        _inserted = bookmark;
        SaveBookmarks();
        Session.NotifyDurationChanged();

        Log($"Bookmark {bookmark.Index} closed ({bookmark.DurationDisplay})", StatusLevel.Blue);
        _toast.Show($"Bookmark {bookmark.Index} closed",
                    $"{bookmark.StartDisplay} → {bookmark.EndDisplay}  ({bookmark.DurationDisplay})",
                    "✅",
                    force: NeedsHotkeyToast);
    }

    /// <summary>Drops the insert and lets the player go anywhere again.</summary>
    [RelayCommand]
    public void CancelInsert()
    {
        if (_gap is null) return;

        EndInsert();
        Warn("Insert bookmark canceled");
    }

    private void EndInsert()
    {
        _insertTimer?.Stop();
        _gap = null;
        _insertStart = null;
        InsertBanner = string.Empty;
    }
}
