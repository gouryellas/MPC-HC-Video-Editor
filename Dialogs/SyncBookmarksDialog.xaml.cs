using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using MpcHcVideoEditor.Helpers;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Pairs a folder's videos with bookmark files left behind by a rename.
/// </summary>
/// <remarks>
/// <para>
/// Built to the same shape as the rename window, because it is the same
/// job seen from a different side: choose a folder, scan it, look at what
/// is proposed, untick what is wrong, press the one button that acts.
/// Nothing is touched until that button.
/// </para>
/// <para>
/// Every pairing is a judgement made from circumstance — where the old
/// file was, what it was called, what the file records about it — so each
/// one carries its reasons. The one case that is not a judgement, a file
/// whose recorded size matches the video exactly, is taken on load rather
/// than here.
/// </para>
/// </remarks>
public partial class SyncBookmarksDialog : Window
{
    private readonly BookmarkService _bookmarks;
    private readonly Func<string, bool> _isVideo;

    /// <summary>One proposed pairing, and what has become of it.</summary>
    public sealed class Row : INotifyPropertyChanged
    {
        public required BookmarkSync.Pair Pair { get; init; }

        private bool _isChecked = true;

        /// <summary>Whether this pairing is carried out.</summary>
        /// <remarks>
        /// Ticked to begin with: everything here cleared the bar for being
        /// offered at all, and the usual answer is yes to the lot.
        /// </remarks>
        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                Changed();
                Edited?.Invoke();
            }
        }

        private bool _done;

        /// <summary>Whether the pairing has been made.</summary>
        public bool Done
        {
            get => _done;
            set
            {
                if (_done == value) return;
                _done = value;
                Changed(nameof(Done));
                Changed(nameof(ActionVisibility));
                Changed(nameof(DoneVisibility));
                Changed(nameof(CsvName));
            }
        }

        /// <summary>Raised for the window to re-count what is ticked.</summary>
        public Action? Edited { get; init; }

        public string VideoName => Pair.VideoName;

        /// <summary>
        /// The file as it now stands: its old name until the pairing is
        /// made, the video's name afterwards.
        /// </summary>
        public string CsvName => Done
            ? Path.GetFileName(Path.ChangeExtension(Pair.VideoName, ".csv"))
            : Pair.Match.CsvName;

        public string CutsLine => $"{Pair.Match.Cuts} bookmark(s)";

        public string WhyLine => Pair.Match.ClaimedVideo is null
            ? Pair.Match.Why
            : $"{Pair.Match.Why} — was \"{Path.GetFileName(Pair.Match.ClaimedVideo)}\"";

        /// <summary>The tick box, until the decision has been carried out.</summary>
        public Visibility ActionVisibility => Done ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>The tick, once it has.</summary>
        public Visibility DoneVisibility => Done ? Visibility.Visible : Visibility.Collapsed;

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Changed([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Whether anything was actually paired while this was open.</summary>
    /// <remarks>
    /// Read by the caller afterwards: the video on screen may have just
    /// been given a bookmark file of its own.
    /// </remarks>
    public bool Paired { get; private set; }

    /// <summary>The folder that was scanned.</summary>
    public string Folder { get; private set; } = string.Empty;

    private readonly ObservableCollection<Row> _rows = new();
    private CancellationTokenSource? _running;
    private bool _scanning;
    private bool _finished;
    private string _tookTime = "";
    private int _dots;
    private int _seen;
    private int _total;

    private readonly Stopwatch _clock = new();
    private readonly System.Windows.Threading.DispatcherTimer _tick = new()
    {
        Interval = TimeSpan.FromMilliseconds(250)
    };

    public SyncBookmarksDialog(BookmarkService bookmarks, Func<string, bool> isVideo, string? startIn = null)
    {
        _bookmarks = bookmarks;
        _isVideo = isVideo;

        InitializeComponent();

        RowList.ItemsSource = _rows;
        SelectionButton.SetFollowsSelection(SyncButton, true);

        _tick.Tick += (_, _) => ShowWorking();
        RecurseCheck.Click += (_, _) => { if (!_scanning) Scan(); };

        if (!string.IsNullOrWhiteSpace(startIn) && Directory.Exists(startIn))
        {
            Folder = startIn!;
            FolderText.Text = startIn!;
        }
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Folder of videos to pair" };
        if (!string.IsNullOrWhiteSpace(Folder)) dlg.InitialDirectory = Folder;
        if (dlg.ShowDialog(this) != true) return;

        Folder = dlg.FolderName;
        FolderText.Text = Folder;

        Scan();
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => Scan();

    /// <summary>
    /// Reads the folder, off the UI thread and stoppable.
    /// </summary>
    /// <remarks>
    /// The work is one <see cref="BookmarkSync.ScanFolder"/> call, which
    /// reads every orphaned bookmark file once and then weighs each video
    /// against the lot — a recursive folder of thousands is a real wait,
    /// and a window that cannot be stopped during it is the wrong answer.
    /// </remarks>
    private async void Scan()
    {
        // The same button, mid-read, is the stop button.
        if (_scanning)
        {
            _running?.Cancel();
            return;
        }

        if (string.IsNullOrWhiteSpace(Folder) || !Directory.Exists(Folder))
        {
            Show("Choose a folder first.");
            return;
        }

        _running?.Cancel();
        _running = new CancellationTokenSource();
        var ct = _running.Token;

        // Last run's outcome refers to a list that is about to be replaced.
        ResultPanel.Visibility = Visibility.Collapsed;
        _rows.Clear();
        _finished = false;
        Paired |= false;

        ShowScanning(true);
        EmptyText.Visibility = Visibility.Collapsed;

        ProgressPanel.Visibility = Visibility.Visible;
        _dots = 0;
        _seen = 0;
        _total = 0;
        _clock.Restart();
        _tick.Start();
        ShowWorking();

        try
        {
            var folder = Folder;
            var recurse = RecurseCheck.IsChecked == true;

            var pairs = await Task.Run(() => BookmarkSync.ScanFolder(
                folder, recurse, _bookmarks, _isVideo, ct,
                (seen, total) => { _seen = seen; _total = total; }), ct);

            foreach (var pair in pairs)
                _rows.Add(new Row { Pair = pair, Edited = Recount });

            _tookTime = Elapsed;
            _finished = true;
            Recount();

            if (_rows.Count == 0)
                Show("Nothing to pair — every video here either has its bookmarks "
                     + "or has nothing waiting for it.");
            else
                EmptyText.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
            Say("", "Stopped.", Elapsed);

            if (_rows.Count == 0) Show("Stopped before anything was read.");
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("SyncBookmarks.Scan", ex);
            Say("", "That folder could not be read.", Elapsed);
            Show("That folder could not be read.");
        }
        finally
        {
            _tick.Stop();
            _clock.Stop();
            ShowScanning(false);
        }
    }

    /// <summary>The read's own clock, written the way the status bar writes one.</summary>
    private string Elapsed => JobProgress.FormatElapsed(_clock.Elapsed);

    /// <summary>Turns the one button into whichever of its two jobs applies.</summary>
    private void ShowScanning(bool scanning)
    {
        _scanning = scanning;
        ScanButton.Content = scanning ? "Stop" : "Scan";

        if (scanning)
        {
            ScanButton.Background = new SolidColorBrush(Color.FromRgb(0xB3, 0x31, 0x2C));
            ScanButton.BorderBrush = new SolidColorBrush(Color.FromRgb(0x8E, 0x26, 0x22));
            ScanButton.Foreground = Brushes.White;

            // Tag is the hover shade the filled template reads. Left alone,
            // a red Stop would hover to the theme's own colour.
            ScanButton.Tag = new SolidColorBrush(Color.FromRgb(0xC9, 0x3A, 0x34));
        }
        else
        {
            ScanButton.SetResourceReference(BackgroundProperty, "PrimaryButton");
            ScanButton.SetResourceReference(BorderBrushProperty, "PrimaryButtonBorder");
            ScanButton.SetResourceReference(ForegroundProperty, "OnPrimaryButton");
            ScanButton.SetResourceReference(TagProperty, "PrimaryButtonBorder");
        }
    }

    /// <summary>What the read has to say for itself right now.</summary>
    private void ShowWorking()
    {
        // Three dots down to none, then round again.
        var dots = new string('.', 3 - _dots % 4);
        _dots++;

        if (_total > 0)
        {
            var seen = Math.Clamp(_seen, 0, _total);
            Say($"Reading files{dots}", $"{seen:N0} of {_total:N0}", Elapsed);
            return;
        }

        Say($"Finding files{dots}", "", Elapsed);
    }

    /// <summary>
    /// Writes the status line: a stage in the fixed slot, the figures
    /// beside it, the clock against the right edge.
    /// </summary>
    private void Say(string stage, string info, string elapsed = "")
    {
        StageText.Width = stage.Length == 0 ? 0 : 158;
        StageText.Text = stage;
        InfoText.Text = info;
        ElapsedText.Text = elapsed;
    }

    private void Show(string message)
    {
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
    }

    /// <summary>Nothing ticked is nothing to do, and the button says so.</summary>
    private void Recount()
    {
        var ready = _rows.Count(r => r.IsChecked && !r.Done);
        var done = _rows.Count(r => r.Done);

        SyncButton.IsEnabled = ready > 0;

        if (_finished)
        {
            Say("",
                $"Finished! Read {_rows.Count} pair(s).   {ready} selected"
                + (done > 0 ? $" - {done} paired" : ""),
                _tookTime);
        }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows) if (!row.Done) row.IsChecked = true;
        Recount();
    }

    private void DeselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows) row.IsChecked = false;
        Recount();
    }

    /// <summary>
    /// Makes the pairings that are ticked.
    /// </summary>
    /// <remarks>
    /// No confirmation. The list is the confirmation: nothing here is
    /// ticked that was not looked at first, and the button says what it
    /// does. A bookmark file is renamed and rewritten to name its video;
    /// the video itself is never touched.
    /// </remarks>
    private async void Sync_Click(object sender, RoutedEventArgs e)
    {
        var rows = _rows.Where(r => r.IsChecked && !r.Done).ToList();
        if (rows.Count == 0) return;

        SyncButton.IsEnabled = false;

        var failures = new List<string>();
        var done = 0;

        ConsoleLog.Line($"Pairing {rows.Count} video(s) with their bookmarks", StatusLevel.Title);

        await Task.Run(() =>
        {
            foreach (var row in rows)
            {
                try
                {
                    BookmarkSync.Adopt(row.Pair.Match.CsvPath, row.Pair.VideoPath, _bookmarks);

                    ConsoleLog.Line(
                        $"Paired \"{row.Pair.VideoName}\" with \"{row.Pair.Match.CsvName}\" " +
                        $"({row.Pair.Match.Cuts} bookmark(s))", StatusLevel.Ok);

                    done++;
                }
                catch (Exception ex)
                {
                    Diagnostics.Swallowed("BookmarkSync.Adopt", ex);
                    failures.Add($"{row.Pair.VideoName} — {ex.Message}");

                    ConsoleLog.Line(
                        $"Could not pair \"{row.Pair.VideoName}\" with " +
                        $"\"{row.Pair.Match.CsvName}\"", StatusLevel.Failed);
                }
            }
        });

        // Marked rather than removed, as a renamed row is: the row keeps
        // the pairing on screen and turns green, so the list reads as a
        // record of what was done instead of emptying itself as it goes.
        foreach (var row in rows)
            if (!failures.Any(f => f.StartsWith(row.Pair.VideoName + " —", StringComparison.Ordinal)))
                row.Done = true;

        Paired |= done > 0;

        Recount();
        Report(done, failures);

        ConsoleLog.Line(
            failures.Count == 0
                ? $"Paired {done} video(s) with their bookmarks"
                : $"Paired {done} video(s), {failures.Count} could not be paired",
            failures.Count == 0 ? StatusLevel.Ok : StatusLevel.Warning);
    }

    /// <summary>
    /// Puts the outcome in the window, under the list it refers to.
    /// </summary>
    private void Report(int done, IReadOnlyList<string> failures)
    {
        ResultHeadline.Text = failures.Count == 0
            ? $"{Count(done)} paired."
            : $"{Count(done)} paired, {failures.Count} left alone:";

        ResultHeadline.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
            failures.Count == 0 ? "StatusOk" : "StatusWarn");

        ResultPanel.SetResourceReference(BorderBrushProperty,
            failures.Count == 0 ? "StatusOk" : "StatusWarn");

        ResultList.ItemsSource = failures;
        ResultScroll.Visibility = failures.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ResultPanel.Visibility = Visibility.Visible;
    }

    private static string Count(int n) => n == 1 ? "1 video" : $"{n} videos";

    private void DismissResult_Click(object sender, RoutedEventArgs e) =>
        ResultPanel.Visibility = Visibility.Collapsed;

    /// <summary>A read still running when the window closes is stopped.</summary>
    protected override void OnClosed(EventArgs e)
    {
        _running?.Cancel();
        _tick.Stop();
        base.OnClosed(e);
    }
}
