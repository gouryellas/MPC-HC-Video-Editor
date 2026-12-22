using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using MpcHcVideoEditor.Helpers;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>One file in a group, with its checkbox.</summary>
public sealed class DuplicateRow : INotifyPropertyChanged
{
    public DuplicateRow(DuplicateFile file) => File = file;

    public DuplicateFile File { get; }

    public string Name => File.Name;
    public string Folder => File.Folder;
    public string Path => File.Path;

    /// <summary>
    /// Size, and running time when it is known.
    /// </summary>
    /// <remarks>
    /// The length is shown because it is half the reason a near-identical
    /// group is a group at all — two files within a kilobyte of each other
    /// prove nothing on their own, and seeing the same duration twice is
    /// what makes the grouping obvious rather than mysterious. Blank for the
    /// exact pass, which never needs to ask.
    /// </remarks>
    public string Size => File.IsFolder
        ? ""
        : File.Seconds > 0
            ? $"{Models.Bookmark.FormatTime(File.Seconds)}   {File.SizeDisplay}"
            : File.SizeDisplay;

    /// <summary>
    /// Whether the row can be marked for deletion — a file can, a folder
    /// cannot. See <see cref="DuplicateFile.IsFolder"/>.
    /// </summary>
    public bool CanDelete => !File.IsFolder;

    /// <summary>What sort of thing this row is, which decides both the
    /// glyph beside it and what clicking that glyph does.</summary>
    public FileCategory Category =>
        File.IsFolder ? FileCategory.Other : FileCategories.Of(File.Path);

    /// <summary>
    /// The icon beside the name: the one Windows itself shows for the file.
    /// </summary>
    /// <remarks>
    /// The shell's own answer, so a JPEG looks like whatever opens JPEGs on
    /// this machine and a program shows its own icon. Null when the shell
    /// has none, and the glyph below stands in.
    /// </remarks>
    public ImageSource? Icon => ShellIcons.For(File.Path, File.IsFolder);

    /// <summary>
    /// A plain character for the row, used only where the shell gave no
    /// icon. Video keeps the play triangle that was always here.
    /// </summary>
    public string Glyph => File.IsFolder ? "▬" : Category switch
    {
        FileCategory.Videos => "▶",
        FileCategory.Images => "◧",
        FileCategory.Audio => "♪",
        FileCategory.Documents => "▤",
        FileCategory.Executables => "◆",
        FileCategory.Archives => "▦",
        _ => "●"
    };

    /// <summary>What clicking the glyph would do, said on hover.</summary>
    public string OpenHint => File.IsFolder ? "Open in Explorer" : Category switch
    {
        FileCategory.Videos or FileCategory.Audio => "Play",
        FileCategory.Executables => "Run, or show its folder",
        _ => "Open"
    };

    private bool _isChecked;

    /// <summary>
    /// Whether this file is marked for deletion. Every copy but the first in
    /// a group is checked when a scan finishes, which is the answer somebody
    /// looking at a list of duplicates almost always wants — and the one
    /// that still leaves a copy of everything.
    /// </summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            // A folder row cannot be checked at all, so neither a click nor
            // the rail's "All" can arm a delete this scan has no grounds for.
            if (value && !CanDelete) return;
            if (_isChecked == value) return;
            _isChecked = value;
            OnPropertyChanged();
            CheckedChanged?.Invoke();
        }
    }

    /// <summary>Raised so the window can keep its footer in step.</summary>
    public Action? CheckedChanged { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One step of a scan, as the checklist shows it.</summary>
public sealed class ScanStep : INotifyPropertyChanged
{
    public ScanStep(int number, string text)
    {
        Number = number;
        Text = text;
    }

    public int Number { get; }
    public string Text { get; }

    /// <summary>
    /// Whether it is the last step of the scan. Passing over the last one
    /// has nothing left to move on to, so its button stops instead.
    /// </summary>
    public bool IsLast { get; set; }

    /// <summary>What the button on this step does, as the button says it.</summary>
    public string ActionLabel => IsLast ? "Stop" : "Skip";

    public string Shown => $"{Number}. {Text}" + (_wasSkipped ? "  — skipped" : "");

    private bool _isDone;

    /// <summary>Whether it is finished, which is what rules the line through.</summary>
    public bool IsDone
    {
        get => _isDone;
        set { _isDone = value; Changed(nameof(IsDone)); }
    }

    private bool _isRunning;

    /// <summary>Whether it is the step under way, which is the one that can be skipped.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        set { _isRunning = value; Changed(nameof(IsRunning)); }
    }

    private bool _wasSkipped;

    /// <summary>Whether the user passed over it rather than letting it run.</summary>
    public bool WasSkipped
    {
        get => _wasSkipped;
        set { _wasSkipped = value; Changed(nameof(WasSkipped)); Changed(nameof(Shown)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A group of matching files, as the list shows it.</summary>
/// <remarks>
/// Everything it shows is worked out from the rows it still holds, not from
/// the group as it was found. Rows disappear as they are deleted, and a
/// heading that still said "3 identical files" over one surviving row was
/// describing a scan that no longer matched what was on screen.
/// </remarks>
public sealed class DuplicateGroupRow : INotifyPropertyChanged
{
    private readonly DuplicateGroup _group;

    public DuplicateGroupRow(DuplicateGroup group)
    {
        _group = group;

        // The scanner hands them over largest first, which is what makes the
        // default — keep the first, check the rest — keep the best copy
        // without having to say so on every row.
        Files = new ObservableCollection<DuplicateRow>(
            group.Files.Select(f => new DuplicateRow(f)));

        Files.CollectionChanged += (_, _) =>
        {
            Changed(nameof(Heading));
            Changed(nameof(Recoverable));
        };

        // How much the group is worth believing, said plainly rather than
        // left to be inferred from which heading it got. See
        // DuplicateGroup.Certainty for how each kind arrives at its number.
        CertaintyValue = group.Certainty;
        Certainty = $"{group.Certainty}% sure";
        CertaintyBrush = group.Certainty >= 90 ? Brush("ValueGreen")
                       : group.Certainty >= 60 ? Brush("ValueYellow")
                       : Brush("TextPrimary");

        HeadingBrush = group.Kind is DuplicateKind.SameFootage or DuplicateKind.SameName
            ? Brush("ValueYellow")
            : Brush("ValueGreen");
    }

    public ObservableCollection<DuplicateRow> Files { get; }

    /// <summary>
    /// What the rows still here have in common.
    /// </summary>
    /// <remarks>
    /// Three headings and only three, keyed to the two outside facts: size
    /// on disk and running time. Both agreeing — the exact pass's byte-equal
    /// groups among them, since equal bytes cannot differ in either — is
    /// "identical"; otherwise the heading names the one that agrees. A group
    /// the exact pass made was never timed, and equal bytes answer for the
    /// length by themselves.
    /// </remarks>
    public string Heading
    {
        get
        {
            var count = Files.Count;
            if (count == 0) return "All gone";

            if (_group.Kind == DuplicateKind.SameName)
                return $"{count} folders named “{Files[0].Name}”";

            var files = Files.Select(r => r.File).ToList();

            var biggest = files.Max(f => f.Bytes);
            var sizes = biggest - files.Min(f => f.Bytes) <= Math.Max(4096, biggest / 1000);
            var timed = files.All(f => f.Seconds > 0);
            var lengths = timed && files.Max(f => f.Seconds) - files.Min(f => f.Seconds) <= 2.0;

            return sizes && (lengths || !timed)
                ? $"{count} identical files"
                : sizes
                    ? $"{count} files size-matched, but the length differs"
                    : $"{count} files length-matched, but size differs";
        }
    }

    public Brush HeadingBrush { get; }

    /// <summary>What keeping one of the rows still here would free.</summary>
    public string Recoverable
    {
        get
        {
            if (_group.Kind == DuplicateKind.SameName) return "Names only";
            if (Files.Count < 2) return "Nothing left to free";

            var bytes = Files.Sum(r => r.File.Bytes) - Files.Max(r => r.File.Bytes);
            return $"{bytes / 1024.0 / 1024:0.#} MB recoverable";
        }
    }

    /// <summary>How sure the scan is about this group, as a percentage.</summary>
    public string Certainty { get; } = "";
    public Brush CertaintyBrush { get; } = Brushes.Gray;

    /// <summary>The same figure, for the overall one to be worked out from.</summary>
    public int CertaintyValue { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static Brush Brush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
}

/// <summary>
/// Finds files in a folder that are copies of each other, and offers to be
/// rid of the ones you pick.
/// </summary>
/// <remarks>
/// Every copy but the first in a group is checked when a scan finishes, so
/// pressing Delete once leaves exactly one of everything. Nothing is deleted
/// without a count being put to the user first.
/// </remarks>
public partial class DuplicatesDialog : Window
{
    private readonly DuplicateScanner _scanner;
    private readonly MpcHcService? _mpc;
    private readonly ObservableCollection<DuplicateGroupRow> _groups = new();
    private CancellationTokenSource? _running;
    private string? _folder;

    /// <summary>Drives the moving dots and the elapsed time.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _tick = new()
    {
        Interval = TimeSpan.FromMilliseconds(450)
    };

    private readonly System.Diagnostics.Stopwatch _clock = new();
    private int _dots;

    /// <param name="mpc">
    /// Used to play a row. It already knows how to find the player and
    /// what to do when it cannot, so this window does not have to.
    /// </param>
    public DuplicatesDialog(FFmpegService ffmpeg, string? startIn = null, MpcHcService? mpc = null)
    {
        InitializeComponent();

        // Grey until something is checked, red once it is — see ShowDeletable.
        // The program-wide pass that reddens every delete button is told to
        // leave this one alone.
        Helpers.NegativeButtons.SetSelfColoured(DeleteButton, true);

        _scanner = new DuplicateScanner(ffmpeg);
        _mpc = mpc;
        GroupList.ItemsSource = _groups;

        _tick.Tick += (_, _) => ShowWorking();

        if (!string.IsNullOrWhiteSpace(startIn) && Directory.Exists(startIn))
            SetFolder(startIn!);
    }

    private void SetFolder(string folder)
    {
        _folder = folder;
        FolderText.Text = folder;
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Folder to scan for duplicates" };
        if (!string.IsNullOrEmpty(_folder)) dlg.InitialDirectory = _folder;

        if (dlg.ShowDialog(this) == true) SetFolder(dlg.FolderName);
    }

    /// <summary>Whether a scan is going, which is what the button means.</summary>
    private bool _scanning;

    /// <summary>What the last finished scan found, for the summary line.</summary>
    private int _foundCopies;
    private string _tookTime = "";
    private bool _finished;

    /// <summary>The kinds the rail's boxes add up to.</summary>
    private DuplicateScanner.FileKinds CheckedKinds()
    {
        if (EverythingCheck.IsChecked == true) return DuplicateScanner.FileKinds.Everything;

        var kinds = DuplicateScanner.FileKinds.None;

        if (ImagesCheck.IsChecked == true) kinds |= DuplicateScanner.FileKinds.Images;
        if (VideosCheck.IsChecked == true) kinds |= DuplicateScanner.FileKinds.Videos;
        if (AudioCheck.IsChecked == true) kinds |= DuplicateScanner.FileKinds.Audio;
        if (DocumentsCheck.IsChecked == true) kinds |= DuplicateScanner.FileKinds.Documents;
        if (ExecutablesCheck.IsChecked == true) kinds |= DuplicateScanner.FileKinds.Executables;

        return kinds;
    }

    /// <summary>
    /// Everything and the boxes below it cannot both be on: Everything takes
    /// them all in, folders included, so one ticked beside it would say
    /// nothing.
    /// </summary>
    private void Everything_Changed(object sender, RoutedEventArgs e)
    {
        if (EverythingCheck.IsChecked != true) return;

        foreach (var box in NamedKinds) box.IsChecked = false;
    }

    /// <inheritdoc cref="Everything_Changed"/>
    private void Kind_Changed(object sender, RoutedEventArgs e)
    {
        if (((System.Windows.Controls.CheckBox)sender).IsChecked != true) return;

        EverythingCheck.IsChecked = false;
    }

    /// <summary>
    /// Every box that narrows the scan — the kinds, and folders. Each is
    /// something Everything already takes in.
    /// </summary>
    private IEnumerable<System.Windows.Controls.CheckBox> NamedKinds
    {
        get
        {
            yield return ImagesCheck;
            yield return VideosCheck;
            yield return AudioCheck;
            yield return DocumentsCheck;
            yield return ExecutablesCheck;
            yield return FoldersCheck;
        }
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        // The same button, mid-scan, is the stop button.
        if (_scanning)
        {
            _running?.Cancel();
            return;
        }

        if (string.IsNullOrWhiteSpace(_folder) || !Directory.Exists(_folder))
        {
            EmptyText.Text = "Choose a folder first.";
            EmptyText.Visibility = Visibility.Visible;
            return;
        }

        if (CheckedKinds() == DuplicateScanner.FileKinds.None && FoldersCheck.IsChecked != true)
        {
            EmptyText.Text = "Pick what to scan for.";
            EmptyText.Visibility = Visibility.Visible;
            return;
        }

        _running?.Cancel();
        _running = new CancellationTokenSource();
        var ct = _running.Token;

        _groups.Clear();

        // A new scan is a new question, so last time's deletions stop being
        // the answer to it.
        _deleted.Clear();
        DeletedPanel.Visibility = Visibility.Collapsed;

        _finished = false;
        Refresh();

        ShowScanning(true);
        EmptyText.Visibility = Visibility.Collapsed;

        ProgressPanel.Visibility = Visibility.Visible;
        _progress = null;
        _fileTotal = 0;
        _dots = 0;
        _clock.Restart();
        _tick.Start();
        ShowWorking();

        // Held and painted on the timer's beat rather than on every
        // report: the scanner reports once per file, and a label that
        // rewrites itself hundreds of times a second is unreadable where
        // one that ticks twice a second is a count going up.
        var progress = new Progress<DuplicateProgress>(p => _progress = p);

        // Everything clears the boxes below it rather than ticking them, so
        // what it takes in is read from Everything itself. Folders answers
        // both of its own questions: how deep the walk goes, and whether
        // folder names are reported.
        var all = EverythingCheck.IsChecked == true;
        var folders = all || FoldersCheck.IsChecked == true;
        var deep = FootageCheck.IsChecked == true;
        var kinds = CheckedKinds();
        var folder = _folder!;

        var list = BuildChecklist(deep, folders);

        try
        {
            var walk = list[0];
            var files = await Step(ct, stepCt => Task.Run(
                () => DuplicateScanner.FindFiles(folder, folders, stepCt, kinds), stepCt), walk);

            // Skipping the walk leaves nothing for the passes to look at, so
            // the whole scan is over rather than four empty steps.
            if (walk.WasSkipped) files = Array.Empty<string>();

            _fileTotal = files.Count;

            var found = new List<DuplicateGroup>();
            var next = 1;

            // Narrowing, pass by pass. Each one only looks at what the ones
            // before it could not account for — a file already known to be a
            // copy is not worth probing, let alone decoding. A pass that
            // reports under two names owns two lines of the checklist.
            found.AddRange(await Step(ct,
                stepCt => _scanner.FindIdenticalAsync(files, progress, stepCt),
                list[next++]));

            found.AddRange(await Step(ct,
                stepCt => _scanner.FindNearIdenticalAsync(Rest(files, found), progress, stepCt),
                list[next], list[next + 1]));
            next += 2;

            if (deep)
            {
                found.AddRange(await Step(ct,
                    stepCt => _scanner.FindSameFootageAsync(Rest(files, found), progress, stepCt),
                    list[next], list[next + 1]));
                next += 2;
            }

            // Last, and apart: a name match is not a copy, so it goes below
            // the groups that are and is not counted among them.
            if (folders)
            {
                found.AddRange(await Step(ct, stepCt => Task.Run(
                    () => DuplicateScanner.FindFoldersByName(folder, true, stepCt), stepCt),
                    list[next++]));
            }

            ClearChecklist();

            foreach (var group in found) Add(group);

            var copies = found.Sum(g => g.Files.Count);

            if (copies == 0)
            {
                Say("", "Finished! Didn't find any.", Elapsed);
            }
            else
            {
                // Everything the line used to say in two places, said
                // once — and kept in step with the selection from here
                // on by Refresh.
                _foundCopies = copies;
                _tookTime = Elapsed;
                _finished = true;
            }

            EmptyText.Text = $"No duplicates found among {files.Count} file(s).";
            EmptyText.Visibility = _groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
            Say("", "Stopped.", Elapsed);

            if (_groups.Count == 0)
            {
                EmptyText.Text = "Stopped before anything was found.";
                EmptyText.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("DuplicatesDialog.Scan", ex);
            Say("", "The scan could not finish.");
            EmptyText.Text = "The scan could not finish: " + ex.Message;
            EmptyText.Visibility = Visibility.Visible;
        }
        finally
        {
            // Whatever ended the scan — finished, stopped or broken — the
            // checklist has done its job and the panel belongs to the
            // results.
            ClearChecklist();

            _tick.Stop();
            _clock.Stop();
            ShowScanning(false);
            Refresh();
        }
    }

    /// <summary>
    /// Turns the one button into whichever of its two jobs applies.
    /// </summary>
    /// <remarks>
    /// Red while it would stop something, the same red the rename
    /// window's Run carries, and back to the theme's own colour when it
    /// would start one.
    /// </remarks>
    private void ShowScanning(bool scanning)
    {
        _scanning = scanning;
        ScanButton.Content = scanning ? "Stop" : "Scan";

        if (scanning)
        {
            ScanButton.Background = new SolidColorBrush(Color.FromRgb(0xB3, 0x31, 0x2C));
            ScanButton.BorderBrush = new SolidColorBrush(Color.FromRgb(0x8E, 0x26, 0x22));
            ScanButton.Foreground = System.Windows.Media.Brushes.White;

            // Tag is the hover shade the filled template reads. Left
            // alone, a red Stop would hover to the theme's own colour.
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

    /// <summary>What no pass has accounted for yet.</summary>
    private static IReadOnlyList<string> Rest(IReadOnlyList<string> all, List<DuplicateGroup> found)
    {
        var settled = found.SelectMany(g => g.Files).Select(f => f.Path)
                           .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return all.Where(f => !settled.Contains(f)).ToList();
    }

    /// <summary>
    /// The scan's own clock, written the way the status bar writes one.
    /// </summary>
    private string Elapsed => JobProgress.FormatElapsed(_clock.Elapsed);

    /// <summary>The scanner's latest word on where it is.</summary>
    private DuplicateProgress? _progress;

    /// <summary>How many files the walk found.</summary>
    private int _fileTotal;

    private readonly ObservableCollection<ScanStep> _steps = new();

    /// <summary>The step under way, so Skip knows what to cut short.</summary>
    private CancellationTokenSource? _stepRunning;

    /// <summary>
    /// The steps this scan is going to take, in order, from what was ticked.
    /// </summary>
    /// <remarks>
    /// One line per stage the scan will report, under the name it reports
    /// it by — so the line that is running and the words in the status bar
    /// are always the same words. A pass can report under two names, and
    /// those are two lines here.
    /// </remarks>
    private IReadOnlyList<ScanStep> BuildChecklist(bool deep, bool folders)
    {
        _steps.Clear();

        ScanStep Add(string text)
        {
            var step = new ScanStep(_steps.Count + 1, text);
            _steps.Add(step);
            return step;
        }

        Add("Finding files");
        Add("Comparing files");
        Add("Reading lengths");
        Add("Checking frames");
        if (deep) { Add("Timing the rest"); Add("Comparing footage"); }
        if (folders) Add("Folder names");

        _steps[^1].IsLast = true;

        StepList.ItemsSource = _steps;
        StepList.Visibility = Visibility.Visible;

        return _steps.ToList();
    }

    /// <summary>Takes the checklist down, which is what results replace.</summary>
    private void ClearChecklist()
    {
        foreach (var step in _steps) step.IsRunning = false;

        StepList.Visibility = Visibility.Collapsed;
        StepList.ItemsSource = null;
        _steps.Clear();
    }

    /// <summary>
    /// Runs one step of the scan, with its own token so it can be passed
    /// over without the rest of the scan stopping.
    /// </summary>
    /// <remarks>
    /// The token is linked to the scan's, so Stop still ends everything. The
    /// difference is read afterwards: the scan's token being the one that
    /// fired means Stop, and anything else means Skip.
    /// </remarks>
    private async Task<IReadOnlyList<T>> Step<T>(CancellationToken scanCt,
                                                 Func<CancellationToken, Task<IReadOnlyList<T>>> work,
                                                 params ScanStep[] owned)
    {
        _owned = owned;
        owned[0].IsRunning = true;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(scanCt);
        _stepRunning = cts;

        try
        {
            return await work(cts.Token);
        }
        catch (OperationCanceledException) when (!scanCt.IsCancellationRequested)
        {
            // Skipping passes over the whole pass, which is every line it
            // owns — they are stages of one search, not separate searches.
            foreach (var step in owned.Where(o => !o.IsDone)) step.WasSkipped = true;
            return Array.Empty<T>();
        }
        finally
        {
            _stepRunning = null;
            _owned = Array.Empty<ScanStep>();

            foreach (var step in owned)
            {
                step.IsRunning = false;
                step.IsDone = true;
            }
        }
    }

    /// <summary>The lines belonging to the pass under way.</summary>
    private IReadOnlyList<ScanStep> _owned = Array.Empty<ScanStep>();

    /// <summary>
    /// Moves the running mark onto the line the scanner is reporting under.
    /// </summary>
    /// <remarks>
    /// Driven from the reported name rather than tracked alongside it, so
    /// the two cannot disagree: whichever line the status bar is naming is
    /// the line shown as running, and the ones before it in the same pass
    /// are finished.
    /// </remarks>
    private void FollowStage(string stage)
    {
        var at = -1;
        for (var i = 0; i < _owned.Count; i++)
            if (_owned[i].Text == stage) { at = i; break; }

        if (at < 0) return;

        for (var i = 0; i < _owned.Count; i++)
        {
            _owned[i].IsDone = i < at;
            _owned[i].IsRunning = i == at;
        }
    }

    private readonly ObservableCollection<DuplicateRow> _deleted = new();

    /// <summary>
    /// Lists what the delete removed, above whatever is left.
    /// </summary>
    /// <remarks>
    /// Added to rather than replaced, so a second delete reads as everything
    /// gone this session rather than only the last handful. Cleared when a
    /// new scan starts, which is a new question.
    /// </remarks>
    private void ShowDeleted(IEnumerable<DuplicateRow> rows)
    {
        foreach (var row in rows) _deleted.Add(row);

        if (_deleted.Count == 0) return;

        var bytes = _deleted.Sum(r => r.File.Bytes);

        DeletedList.ItemsSource = _deleted;
        DeletedHeading.Text = $"Deleted {_deleted.Count:N0} file(s)  ·  "
                            + $"{bytes / 1024.0 / 1024:0.#} MB freed";
        DeletedPanel.Visibility = Visibility.Visible;
    }

    /// <summary>Passes over the step under way and moves on to the next.</summary>
    private void Skip_Click(object sender, RoutedEventArgs e) => _stepRunning?.Cancel();

    /// <summary>
    /// What the scan has to say for itself right now: the step under way
    /// and how many of the folder's files are accounted for, or moving
    /// dots while it has nothing countable to report yet.
    /// </summary>
    /// <remarks>
    /// The step number and that step's own count, and nothing derived
    /// from the folder's total. A count that restarts is a new step, and
    /// saying which step it is explains the restart; subtracting the
    /// step's figures from the folder's would not, because the steps
    /// overlap and do not partition it.
    ///
    /// The stage name goes in its own fixed slot, so the dots can change
    /// width without moving the figures beside them.
    /// </remarks>
    private void ShowWorking()
    {
        // Three dots down to none, then round again.
        var dots = new string('.', 3 - _dots % 4);
        _dots++;

        if (_progress is { Total: > 0 } p)
        {
            FollowStage(p.Stage);

            // Off the checklist, which is the one place that knows what this
            // scan is actually going to do. Counting stage names instead
            // gave a number that disagreed with the list on screen.
            var running = _steps.FirstOrDefault(step => step.IsRunning);

            var where = running is null || _steps.Count == 0
                ? ""
                : $"Step {running.Number}/{_steps.Count} - ";

            Say($"{p.Stage}{dots}", $"{where}{p.Done:N0} of {p.Total:N0}", Elapsed);
            return;
        }

        var what = FootageCheck.IsChecked == true ? "Deep scanning" : "Scanning";
        Say($"{what}{dots}", "", Elapsed);
    }

    /// <summary>
    /// Writes the status line: a stage in the fixed slot, the figures
    /// beside it, the clock against the right edge. A stage of its own
    /// takes the whole line, which is what the finished sentence and the
    /// stopped one want.
    /// </summary>
    private void Say(string stage, string info, string elapsed = "")
    {
        StageText.Width = stage.Length == 0 ? 0 : 158;
        StageText.Text = stage;
        InfoText.Text = info;
        ElapsedText.Text = elapsed;
    }

    private void Add(DuplicateGroup group)
    {
        var row = new DuplicateGroupRow(group);
        foreach (var file in row.Files) file.CheckedChanged = Refresh;

        _groups.Add(row);
        CheckDuplicates(row);
    }

    /// <summary>
    /// Selects every copy in a group but the first, so acting on the list
    /// leaves exactly one of everything.
    /// </summary>
    private static void CheckDuplicates(DuplicateGroupRow group)
    {
        for (int i = 0; i < group.Files.Count; i++)
            group.Files[i].IsChecked = i > 0;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var file in _groups.SelectMany(g => g.Files)) file.IsChecked = true;
        Refresh();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var file in _groups.SelectMany(g => g.Files)) file.IsChecked = false;
        Refresh();
    }

    private void SelectDuplicates_Click(object sender, RoutedEventArgs e)
    {
        foreach (var group in _groups) CheckDuplicates(group);
        Refresh();
    }

    private IReadOnlyList<DuplicateRow> Checked =>
        _groups.SelectMany(g => g.Files).Where(f => f.IsChecked).ToList();

    private void Refresh()
    {
        var selected = Checked;
        var bytes = selected.Sum(f => f.File.Bytes);

        DeleteButton.IsEnabled = selected.Count > 0;
        ShowDeletable(selected.Count > 0);

        // The one line that says it all, kept current as the selection
        // changes rather than split between a header and a footer.
        if (_finished)
        {
            Say("",
                $"Finished! Found {_foundCopies} item(s) separated into " +
                $"{_groups.Count} group(s).{OverallCertainty}   {selected.Count} selected" +
                (selected.Count > 0 ? $" - {bytes / 1024.0 / 1024:0.#} MB" : ""),
                _tookTime);
        }
    }

    /// <summary>
    /// How sure the whole set of results is, as one figure.
    /// </summary>
    /// <remarks>
    /// Weighted by how many rows each group covers, so one shaky group of
    /// two does not drag down twenty certain ones — and so that it moves as
    /// rows are deleted. A group left holding fewer than two rows is no
    /// longer a claim about anything and counts for nothing.
    /// </remarks>
    private string OverallCertainty
    {
        get
        {
            var claims = _groups.Where(g => g.Files.Count > 1).ToList();
            if (claims.Count == 0) return "";

            var rows = claims.Sum(g => g.Files.Count);
            var weighted = claims.Sum(g => (long)g.CertaintyValue * g.Files.Count);

            return $"   {weighted / rows}% sure overall.";
        }
    }

    /// <summary>
    /// Paints the delete button red once it has something to delete.
    /// </summary>
    /// <remarks>
    /// The red is a warning, and a warning about nothing is noise — with
    /// an empty list, or a scanned list with every box clear, there is
    /// nothing for it to be a warning about. This is a state the button
    /// is in rather than the usual "unavailable" dimming: the colour says
    /// what pressing it would cost, so it arrives when the cost does.
    /// </remarks>
    private void ShowDeletable(bool any)
    {
        if (any)
        {
            // The one red every button that destroys something wears, rather
            // than a shade of its own that only looked the same.
            DeleteButton.Background = Helpers.NegativeButtons.Fill;
            DeleteButton.BorderBrush = Helpers.NegativeButtons.Edge;
            DeleteButton.Foreground = Brushes.White;
            DeleteButton.Tag = Helpers.NegativeButtons.Hover;
            return;
        }

        // Back to resource references rather than brushes frozen out of
        // whichever theme was current when this last ran.
        DeleteButton.SetResourceReference(BackgroundProperty, "ControlBackground");
        DeleteButton.SetResourceReference(BorderBrushProperty, "BorderBrush");
        DeleteButton.SetResourceReference(ForegroundProperty, "TextPrimary");
        DeleteButton.SetResourceReference(TagProperty, "ControlHover");
    }

    /// <summary>
    /// Deletes what is checked, after saying how much and whether it can be
    /// undone.
    /// </summary>
    /// <remarks>
    /// Through RecycleBin, which already honours the program's own
    /// "delete permanently" setting — so this cannot be the one place that
    /// quietly bypasses it.
    ///
    /// A group emptied entirely is still shown, with its rows gone. Removing
    /// it would make the list jump about while it is being read.
    /// </remarks>
    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        var rows = Checked;
        if (rows.Count == 0) return;

        var bytes = rows.Sum(f => f.File.Bytes);
        var fate = RecycleBin.SendToBin
            ? "They go to the Recycle Bin and can be put back."
            : "They are deleted permanently and cannot be recovered.";

        // Named outright, because a group holding only copies of each other
        // is exactly where checking every row is an easy mistake.
        var whole = _groups.Count(g => g.Files.All(f => f.IsChecked));
        var warning = whole > 0
            ? $"\n\n{whole} group(s) would have every copy removed, leaving none."
            : "";

        var answer = MessageBox.Show(this,
            $"Delete {rows.Count} file(s), freeing {bytes / 1024.0 / 1024:0.#} MB?\n\n{fate}{warning}",
            "Delete duplicates", MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes) return;

        DeleteButton.IsEnabled = false;
        var failures = new List<string>();
        var gone = new List<DuplicateRow>();
        var freed = 0L;
        var done = 0;

        // Said while it happens. A batch of large files can take a minute,
        // and the window used to sit there saying nothing at all.
        ProgressPanel.Visibility = Visibility.Visible;
        Say("Deleting…", $"0 of {rows.Count:N0}");

        ConsoleLog.Line($"Deleting {rows.Count:N0} duplicate(s)", StatusLevel.Title);

        foreach (var row in rows)
        {
            // Off the UI thread. The shell's own delete is synchronous, and
            // awaiting it here is what locked the window up: the await
            // yielded between files and never during one.
            var (ok, error) = await Task.Run(() => RecycleBin.TryDeleteAsync(row.Path));

            if (ok)
            {
                freed += row.File.Bytes;
                gone.Add(row);
                foreach (var group in _groups) group.Files.Remove(row);

                // One line a file, with where it was. This is the program
                // deleting somebody's files, which is the thing a record
                // exists for above all else.
                ConsoleLog.Line($"Deleted duplicate  {row.Path}", StatusLevel.Deleted);
            }
            else
            {
                row.IsChecked = false;
                failures.Add($"{row.Name} — {error}");

                ConsoleLog.Line($"Could not delete  {row.Path} — {error}", StatusLevel.Failed);
            }

            Say("Deleting…", $"{++done:N0} of {rows.Count:N0}");
        }

        var deleted = rows.Count - failures.Count;

        // A group that has lost all but one of its copies is no longer a
        // group: there is nothing left in it to compare, and leaving it on
        // screen under its old heading is what made the list disagree with
        // itself after a delete.
        foreach (var spent in _groups.Where(g => g.Files.Count < 2).ToList())
            _groups.Remove(spent);

        ShowDeleted(gone);

        // Before the summary, because Refresh writes the status line itself
        // when a finished scan is on screen.
        _finished = false;
        Refresh();

        Say("", failures.Count == 0
            ? $"Deleted {deleted:N0} file(s), freeing {freed / 1024.0 / 1024:0.#} MB."
            : $"Deleted {deleted:N0} of {rows.Count:N0} — {failures.Count:N0} could not be.");

        ConsoleLog.Line(
            $"Deleted {deleted:N0} duplicate(s), freeing " +
            $"{freed / 1024.0 / 1024:0.#} MB" +
            (failures.Count == 0 ? "" : $" — {failures.Count:N0} could not be deleted") +
            (RecycleBin.SendToBin ? " (Recycle Bin)" : " (unlinked)"),
            failures.Count == 0 ? StatusLevel.Deleted : StatusLevel.Warning);

        if (failures.Count > 0)
            MessageBox.Show(this,
                "These could not be deleted:\n\n" + string.Join("\n", failures.Take(10)),
                "Delete duplicates", MessageBoxButton.OK, MessageBoxImage.Warning);

        if (_groups.All(g => g.Files.Count == 0))
        {
            EmptyText.Text = "Done. Scan again to check what is left.";
            EmptyText.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Opens the row's file in the player.
    /// </summary>
    /// <remarks>
    /// Through MpcHcService, which finds mpc-hc itself and shell-executes
    /// the file if it cannot. The first version of this called
    /// Process.Start(path) directly, which cannot work: UseShellExecute
    /// defaults to false on .NET, so handing it a video rather than an
    /// executable throws — and the throw went to the log, leaving a
    /// button that did nothing at all.
    /// </remarks>
    /// <summary>
    /// Opens the row with whatever suits what it is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Video and audio go to MPC-HC, which is the player this program is
    /// built around. Everything else goes to the shell, so a picture opens
    /// in whichever viewer Windows is set to use and a document in whichever
    /// reader — this window has no business overriding that choice.
    /// </para>
    /// <para>
    /// A program is asked about rather than started. Every other row here
    /// opens something to look at; this one would run code, and that is not
    /// a thing to do because somebody clicked the icon beside a filename.
    /// </para>
    /// </remarks>
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not DuplicateRow row) return;

        var path = row.Path;
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            switch (row.Category)
            {
                case FileCategory.Videos or FileCategory.Audio when _mpc is not null:
                    _mpc.LaunchVideo(path);
                    return;

                case FileCategory.Executables when !row.File.IsFolder:
                    AskAboutProgram(path);
                    return;

                default:
                    if (row.File.IsFolder) Reveal(path, itself: true);
                    else Shell(path);
                    return;
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Swallowed("DuplicatesDialog.Open", ex);
            Helpers.Toast.Show(this, "That could not be opened.");
        }
    }

    /// <summary>Run it, show where it lives, or neither.</summary>
    private void AskAboutProgram(string path)
    {
        var answer = MessageBox.Show(this,
            $"Run {System.IO.Path.GetFileName(path)}?\n\nNo opens its folder instead.",
            "Program", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning,
            MessageBoxResult.Cancel);

        if (answer == MessageBoxResult.Yes) Shell(path);
        else if (answer == MessageBoxResult.No) Reveal(path, itself: false);
    }

    /// <summary>Hands a path to whatever Windows opens it with.</summary>
    private static void Shell(string path) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });

    /// <summary>
    /// Opens Explorer on a path — showing the folder itself, or the folder
    /// holding a file with that file picked out.
    /// </summary>
    private static void Reveal(string path, bool itself) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = itself ? $"\"{path}\"" : $"/select,\"{path}\"",
            UseShellExecute = true
        });

    protected override void OnClosed(EventArgs e)
    {
        _running?.Cancel();
        base.OnClosed(e);
    }
}
