using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Tracks a multi-file operation for the progress panel: what is running,
/// which file of how many, what step, percent complete, and elapsed/remaining
/// time. One instance is reused for every job.
/// </summary>
public partial class JobProgress : ObservableObject
{
    private readonly Stopwatch _clock = new();

    /// <summary>
    /// Drives the elapsed display while a job runs.
    /// </summary>
    /// <remarks>
    /// The stopwatch always kept real time; nothing read it. The only call to
    /// <see cref="UpdateClock"/> was the percentage changing, so the clock on
    /// screen advanced at the rate ffmpeg happened to report — which is to say
    /// it froze for exactly as long as the machine was busiest, then jumped,
    /// and showed the least movement when the user most wanted to know
    /// something was still happening.
    ///
    /// Half a second rather than one, so the displayed second turns over
    /// within half a second of really doing so. A whole-second tick drifts
    /// against the value it is printing and visibly skips one now and then.
    /// </remarks>
    private readonly DispatcherTimer _tick;

    public JobProgress()
    {
        // Bound to the UI dispatcher explicitly. This is constructed with the
        // view model, which is built by the XAML on the UI thread — but a
        // DispatcherTimer silently attaches to whatever thread creates it, and
        // one attached to a worker would simply never fire.
        _tick = new DispatcherTimer(DispatcherPriority.Normal,
                                    Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _tick.Tick += (_, _) => UpdateClock();
    }

    /// <summary>
    /// Bumped by every <see cref="Begin"/>. <see cref="CompleteAsync"/> captures
    /// it before its hold and checks it after, so a job started while the
    /// finished bar is still on screen is not hidden out from under itself.
    /// </summary>
    private int _generation;

    /// <summary>
    /// Raised once when a job completes successfully. Set by the view model,
    /// which owns the decision of what — if anything — that should do;
    /// <see cref="End"/> deliberately does not raise it, since a cancelled or
    /// failed job has nothing to announce.
    /// </summary>
    public Action? Finished;

    /// <summary>True while a job is running — drives the panel's visibility.</summary>
    [ObservableProperty] private bool _isRunning;

    /// <summary>The operation, e.g. "Convert video".</summary>
    [ObservableProperty] private string _action = string.Empty;

    /// <summary>The file being worked on right now.</summary>
    [ObservableProperty] private string _currentFile = string.Empty;

    /// <summary>What is happening to it, e.g. "Encoding segment 2/3".</summary>
    [ObservableProperty] private string _step = string.Empty;

    /// <summary>
    /// What a finished job produced — clips, length, size, whether the audio
    /// lines up. Empty while one is running.
    /// </summary>
    /// <remarks>
    /// Said here as well as in the toast because the toast is anchored to
    /// MPC-HC's window and gone in two seconds: it is built for a hotkey
    /// press during fullscreen playback, which is the opposite of where
    /// someone watching a merge finish is looking. This panel is already on
    /// screen in the editor, already holds for a few seconds afterwards, and
    /// already flashes when the job lands.
    /// </remarks>
    [ObservableProperty] private string _summary = string.Empty;

    [ObservableProperty] private int _fileIndex;
    [ObservableProperty] private int _fileCount;
    [ObservableProperty] private double _percent;

    [ObservableProperty] private string _elapsedDisplay = "0:00";

    /// <summary>How long the run has taken, for a line written at the end of it.</summary>
    /// <remarks>
    /// The clock itself rather than <see cref="ElapsedDisplay"/>, which is
    /// only refreshed on a tick and so can be a second behind at the moment
    /// something finishes.
    /// </remarks>
    public TimeSpan Elapsed => _clock.Elapsed;

    /// <summary>That span as "m:ss", the way the panel writes it.</summary>
    public string TookDisplay => FormatElapsed(_clock.Elapsed);
    [ObservableProperty] private string _remainingDisplay = "—";

    /// <summary>
    /// Whether this job has a measurable percentage to show. False hides the
    /// bar, the percentage and the elapsed/remaining line, leaving the headline
    /// and the file.
    /// </summary>
    /// <remarks>
    /// For work whose progress cannot honestly be reported. Building a
    /// thumbnail sheet is one picture, written at the very end: a bar for it
    /// can only sit at nothing and then jump to everything, and an estimate of
    /// the time remaining is a number made up out of nowhere. A plain "this
    /// will take a moment" says exactly as much and does not pretend.
    /// </remarks>
    [ObservableProperty] private bool _showsProgress = true;

    /// <summary>
    /// Action and current step on one line, e.g. "Merging files · Preparing".
    /// Joined rather than shown on separate rows because the step alone is
    /// rarely a sentence and the two together read as one.
    /// </summary>
    public string HeadlineDisplay =>
        string.IsNullOrWhiteSpace(Step) ? Action : $"{Action} · {Step}";

    /// <summary>"4/10" — blank for a single-file job.</summary>
    /// <remarks>
    /// <see cref="FileIndex"/> counts what is <em>finished</em>, not what is
    /// being started, so this always matches the numerator behind
    /// <see cref="Percent"/>. Counting the item in progress instead put the
    /// counter a whole step ahead of the bar: a five-file merge read "5/5" at
    /// 67% and then sat there for the join.
    /// </remarks>
    public string FileProgressDisplay => FileCount > 1 ? $"{FileIndex}/{FileCount}" : string.Empty;

    public string PercentDisplay => $"{Percent:0}%";

    /// <summary>Percent as 0–1, for the progress bar's horizontal scale.</summary>
    public double PercentFraction => Percent / 100.0;

    partial void OnActionChanged(string value) => OnPropertyChanged(nameof(HeadlineDisplay));
    partial void OnStepChanged(string value) => OnPropertyChanged(nameof(HeadlineDisplay));
    partial void OnFileIndexChanged(int value) => OnPropertyChanged(nameof(FileProgressDisplay));
    partial void OnFileCountChanged(int value) => OnPropertyChanged(nameof(FileProgressDisplay));
    partial void OnPercentChanged(double value)
    {
        OnPropertyChanged(nameof(PercentDisplay));
        OnPropertyChanged(nameof(PercentFraction));
        Reestimate(value);
        UpdateClock();
    }

    /// <summary>Starts a job and shows the panel.</summary>
    /// <param name="showsProgress">
    /// False for work with no honest percentage; see
    /// <see cref="ShowsProgress"/>.
    /// </param>
    public void Begin(string action, int fileCount = 1, bool showsProgress = true, string? logLine = null)
    {
        _generation++;
        _completing = false;
        Action = action;
        FileCount = fileCount;
        ShowsProgress = showsProgress;

        // Nothing is finished yet. This used to open at 1, which read as "one
        // done" before any work had started and left every counter in the app
        // one step ahead of its own progress bar for the whole job.
        FileIndex = 0;
        CurrentFile = string.Empty;
        Step = string.Empty;
        Summary = string.Empty;
        Percent = 0;
        ElapsedDisplay = "0:00";
        RemainingDisplay = "—";
        _remainingSeconds = null;
        _lastCountdownAt = TimeSpan.Zero;
        _clock.Restart();
        _tick.Start();
        IsRunning = true;

        // The log can say more than the panel, which names the file already.
        Started?.Invoke(logLine ?? action);
    }

    /// <summary>Raised as a job begins, with its name.</summary>
    public event Action<string>? Started;

    /// <summary>
    /// Names the file being worked on, and how many are finished behind it.
    /// </summary>
    /// <param name="finished">
    /// How many items are <em>complete</em> — not the position of the one
    /// starting. Callers in a loop pass the count done so far, so the counter
    /// and the percentage always tell the same story.
    /// </param>
    public void SetFile(int finished, string fileName)
    {
        if (_completing) return;

        FileIndex = finished;
        CurrentFile = fileName;
    }

    /// <summary>Reports the current step and overall percent.</summary>
    public void Report(string step, double percent)
    {
        if (_completing) return;

        Step = step;
        Percent = Math.Clamp(percent, 0, 100);
    }

    /// <summary>
    /// Set from the moment a job starts finishing until the next one begins.
    /// </summary>
    /// <remarks>
    /// <see cref="Progress{T}"/> delivers on the UI thread by posting, not by
    /// calling, so the last few reports of an operation are still queued when
    /// the await on it returns. They used to arrive after the panel had been
    /// set to its finished state and put the step text back — a completed job
    /// reading "Concatenating segments…" under a full green bar, which is the
    /// one moment the panel is making a claim about the past rather than the
    /// present.
    ///
    /// Ignored rather than ordered, because there is nothing useful a report
    /// about a finished job could say.
    /// </remarks>
    private bool _completing;

    /// <summary>
    /// Finishes a job on a full green bar and holds the panel there before
    /// hiding it, so the outcome stays readable instead of vanishing the
    /// instant the last file is written.
    /// </summary>
    /// <param name="headline">What happened, e.g. "Merged 10 files into".</param>
    /// <param name="createdFile">The file produced, shown under the headline.</param>
    /// <param name="holdMs">How long the finished bar stays up.</param>
    public async Task CompleteAsync(string headline, string? createdFile = null, int holdMs = 3000, string? summary = null)
    {
        var generation = _generation;

        // Finishing the job comes first, and announcing it second. The order
        // used to be the other way around, and it was load-bearing in the worst
        // way: Finished is raised into whatever the app has subscribed — a
        // sound, a flourish, a coloured strip — and one of those throwing took
        // the rest of this method with it. CompleteAsync is called fire and
        // forget, so there was nothing to observe the exception; the panel was
        // simply left with its clock running and its headline frozen on
        // whatever step it had reached, for every operation in the program at
        // once.
        //
        // Nothing below this line can be skipped by a handler now, and the
        // handlers run inside a catch besides.
        _completing = true;

        // Both stop together, here and in End: the elapsed time is the length
        // of the job, so it stops when the job does and not a tick later.
        _clock.Stop();
        _tick.Stop();
        if (FileCount > 0) FileIndex = FileCount;
        if (createdFile != null) CurrentFile = createdFile;
        if (summary != null) Summary = summary;
        Action = headline;
        Step = string.Empty;

        // Percent last of the three: setting it runs UpdateClock, which would
        // otherwise overwrite RemainingDisplay with "—" on a stopped clock.
        Percent = 100;
        RemainingDisplay = "0:00";

        // Every successful operation in the app ends here, which makes this the
        // one place a "finished" sound can be raised from without nine callers
        // having to remember it. Raised before the hold, not after: the sound is
        // for whoever is not watching the panel.
        try { Finished?.Invoke(); }
        catch
        {
            // A notification that cannot be delivered is not a job that did not
            // finish. Swallowed rather than surfaced: by this point the work is
            // done and the file is written, and there is nothing the user could
            // usefully do about a chime.
        }

        await Task.Delay(holdMs);

        // Another job claimed the panel during the hold; it owns it now.
        if (_generation != generation) return;

        IsRunning = false;
        Percent = 0;
    }

    /// <summary>
    /// Fire-and-forget form of <see cref="CompleteAsync"/>, for callers with
    /// follow-up work — a cleanup prompt, an error dialog — that should not be
    /// made to sit through the hold. The generation check makes it safe to
    /// leave running unattended.
    /// </summary>
    public void Complete(string headline, string? createdFile = null, int holdMs = 3000, string? summary = null)
    {
        // Faulted deliberately rather than discarded. `_ = CompleteAsync(…)`
        // leaves an unobserved task, which is how a throw in here stayed
        // invisible through an entire release: no dialog, no log line, nothing
        // in the output window, only a progress panel that never went away.
        // Nothing inside should throw any more, and if something does, this is
        // where it becomes visible to anyone debugging.
        _ = CompleteAsync(headline, createdFile, holdMs, summary)
            .ContinueWith(t => Debug.Fail("JobProgress.CompleteAsync threw: " + t.Exception),
                          TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Ends the job and hides the panel immediately. For cancellation and
    /// failure — successful jobs should finish through <see cref="CompleteAsync"/>.
    /// </summary>
    public void End(string? finalStep = null)
    {
        _clock.Stop();
        _tick.Stop();
        if (finalStep != null) Step = finalStep;

        // After the step, so a parting word survives it, and before IsRunning
        // so a late report cannot land between the two.
        _completing = true;

        Percent = 0;
        IsRunning = false;
    }

    /// <summary>
    /// Refreshes elapsed and projects remaining from the rate so far. The
    /// estimate is deliberately withheld below 3% — early on it is dominated
    /// by startup cost and swings wildly enough to be worse than nothing.
    /// </summary>
    /// <remarks>
    /// A countdown, not a recomputed projection.
    ///
    /// It used to divide elapsed time by the percentage on every tick, which
    /// made it count <em>upwards</em> for most of a job's life. The percentage
    /// arrives in steps — one per segment, or one per whole percent out of
    /// ffmpeg — and between two steps the elapsed time grows while the
    /// percentage does not, so "time at this rate" grows with it. The figure
    /// rose steadily, dropped when the bar moved, and rose again: an estimate
    /// that is wrong in a different direction every second is worse than no
    /// estimate, because it still looks like information.
    ///
    /// So the remaining time is held as a number that the clock walks down in
    /// real time, and each step of the percentage corrects it. The correction
    /// is blended rather than applied outright — a single slow segment should
    /// bend the estimate, not replace it — and it is allowed to walk the
    /// figure back up, which is how a job that genuinely slows down tells the
    /// truth about it. What it cannot do any more is grow simply because
    /// nothing has happened yet.
    /// </remarks>
    private void UpdateClock()
    {
        var elapsed = _clock.Elapsed;
        ElapsedDisplay = FormatElapsed(elapsed);

        if (!_clock.IsRunning || _remainingSeconds is not { } left)
        {
            RemainingDisplay = "—";
            return;
        }

        // Walked down by real time since the last tick rather than by the
        // tick interval, so a dispatcher that ran late does not leave the
        // countdown behind the clock beside it.
        var now = _clock.Elapsed;
        var step = (now - _lastCountdownAt).TotalSeconds;
        _lastCountdownAt = now;

        left = Math.Max(0, left - Math.Max(0, step));
        _remainingSeconds = left;

        // An estimate that has run out while the job is still going is an
        // estimate that was wrong, and "0:00" on a job that is plainly still
        // working is the same useless figure as one that climbs — it just
        // lies in the other direction. Held back until the percentage moves
        // and gives the countdown something new to go on.
        RemainingDisplay = left <= 0 ? "—" : FormatElapsed(TimeSpan.FromSeconds(left));
    }

    /// <summary>
    /// Where the countdown stands, in seconds, or null while there is not yet
    /// enough of a job behind us to say.
    /// </summary>
    private double? _remainingSeconds;

    /// <summary>When the countdown was last walked down.</summary>
    private TimeSpan _lastCountdownAt;

    /// <summary>
    /// Re-estimates from the rate so far, each time the percentage moves.
    /// </summary>
    /// <remarks>
    /// Withheld below 3%, where the figure is dominated by startup cost and
    /// swings wildly enough to be worse than nothing — and at 100%, where
    /// what is left is the part no percentage was ever tracking.
    ///
    /// Withheld for the first couple of seconds too, and that guard matters
    /// more than the percentage one. The first estimate is the only one not
    /// blended with anything, so it sets where the countdown starts — and a
    /// percentage that arrives while the clock still reads almost nothing
    /// divides by almost nothing and anchors the whole job at "0:00". It then
    /// takes a third of the error off per step to climb back out, which is
    /// several steps of a job claiming to be finished.
    ///
    /// Blended at a third thereafter, which is enough for a job that has
    /// genuinely changed pace to be believed within a few steps and not so
    /// much that one slow segment throws the figure.
    /// </remarks>
    private static readonly TimeSpan MinimumEvidence = TimeSpan.FromSeconds(2);

    private void Reestimate(double value)
    {
        if (!_clock.IsRunning) return;

        if (value < 3 || value >= 100)
        {
            if (value < 3) _remainingSeconds = null;
            return;
        }

        if (_clock.Elapsed < MinimumEvidence) return;

        var elapsed = _clock.Elapsed.TotalSeconds;
        var estimate = elapsed * (100.0 - value) / value;

        _remainingSeconds = _remainingSeconds is { } current
            ? current * 2.0 / 3.0 + estimate / 3.0
            : estimate;

        _lastCountdownAt = _clock.Elapsed;
    }

    /// <summary>
    /// A duration as the status bar writes it: minutes and seconds, with
    /// hours only once there are any.
    /// </summary>
    /// <remarks>
    /// Internal rather than private so the duplicate scan can show its
    /// elapsed time the same way. Two clocks in one program that disagree
    /// about how to write four and a half minutes is the sort of difference
    /// nobody can unsee once noticed.
    /// </remarks>
    internal static string FormatElapsed(TimeSpan t) =>
        t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{t.Minutes}:{t.Seconds:D2}";
}
