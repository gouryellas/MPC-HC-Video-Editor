using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using MpcHcVideoEditor.Dialogs;
using MpcHcVideoEditor.Helpers;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.ViewModels;

/// <summary>Adding jobs to the queue, and running them.</summary>
public partial class MainViewModel
{
    private readonly JobQueue _queue = new(Path.Combine(PortablePaths.AppFolder, "queue.json"));

    /// <summary>
    /// The queue's own ffmpeg, so a preview or waveform drawn while a job runs
    /// cannot replace that job's settings or warnings.
    /// </summary>
    private FFmpegService _queueFfmpeg = null!;

    public JobQueue Queue => _queue;

    /// <summary>Whether the status bar shows progress.</summary>
    public bool IsWorking => IsBusy || _queue.Running is not null;

    private void InitQueue()
    {
        _queueFfmpeg = new FFmpegService(_settings.Current.FfmpegFolder);
        _queue.Run = RunQueueJobAsync;
        _queue.CanStart = () => !IsBusy;
        _queue.Succeeded += async _ => await DeleteAfterJobsAsync();
        _queue.Idle += OnQueueIdle;
        _queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(JobQueue.Running)) return;
            OnPropertyChanged(nameof(IsWorking));
            OnPropertyChanged(nameof(ClockShown));
        };

        var waiting = _queue.Load();
        if (waiting > 0)
            Warn($"{waiting} job(s) in the task list from last time. It is paused.");

        // After loading, which pauses the list itself and has just said so.
        _queue.Removed += job => LogTask("Removed from the task list", job);
        _queue.PropertyChanged += (_, e) =>
        {
            // Pausing holds the task that is running, not just the ones behind it.
            if (e.PropertyName is nameof(JobQueue.Paused) or nameof(JobQueue.Running))
                _queueFfmpeg.Suspended = _queue.Paused && _queue.Running is not null;
            if (e.PropertyName == nameof(JobQueue.Paused))
                Console.Add(_queue.Paused ? "Task list paused" : "Task list resumed", StatusLevel.Normal);
        };
    }

    [RelayCommand]
    private void ShowQueue() => ShowTaskList = true;

    /// <summary>
    /// For the operations that do not go through the queue and would fight it
    /// for the progress bar, or move a file it needs.
    /// </summary>
    private bool BlockedByQueue()
    {
        if (!_queue.HasUnfinished) return false;
        ShowInfo("Wait for the task list to finish, or clear it, before doing this.", "Task list");
        return true;
    }

    private EncoderSnapshot CurrentEncoder() => new(_settings.Current.VideoEncoder, _settings.GetQualityArgs(),
        _settings.Current.PreciseCuts, _settings.Current.SmartCuts, _settings.Current.NormalizeAudio);

    private static QueueStep NewStep(StepKind kind, string output, params string[] inputs) => new()
    {
        Kind = kind,
        Output = output,
        Inputs = inputs.ToList(),

        // The names offered are free unless the user chose to overwrite.
        MayOverwrite = File.Exists(output)
    };

    private QueueJob NewJob(string title, params QueueStep[] steps) => new()
    {
        Title = title,
        Steps = steps.ToList(),
        Encoder = CurrentEncoder()
    };

    private void Enqueue(QueueJob job)
    {
        var behind = _queue.HasUnfinished || IsBusy;
        LogTask("Added to the task list", job);
        _queue.Add(job);
        if (behind) StatusOnly($"Added to the task list: {job.Title}");
    }

    /// <summary>Adds one job per file, asking once about the originals.</summary>
    private void EnqueueBatch(List<QueueJob> jobs)
    {
        if (jobs.Count == 0) return;

        var sources = jobs.SelectMany(j => j.Inputs).ToList();
        if (AskDeleteVideos(sources))
            foreach (var job in jobs) job.DeleteSources.AddRange(job.Inputs);

        foreach (var job in jobs) Enqueue(job);
    }

    /// <summary>
    /// Asked when the window is about to close with jobs left. False keeps it
    /// open; <paramref name="close"/> is called later if the user chose to
    /// finish first.
    /// </summary>
    public bool ConfirmCloseWithQueue(Action close)
    {
        if (!_queue.HasUnfinished) return true;

        var dlg = new QueueCloseDialog { Owner = DialogOwner };
        AskInFront(dlg);

        switch (dlg.Choice)
        {
            case QueueCloseChoice.Keep:
                _queue.Close(keep: true);
                return true;

            case QueueCloseChoice.Discard:
                _queue.Close(keep: false);
                return true;

            case QueueCloseChoice.Finish:
                if (_closeWhenDrained is null)
                {
                    _closeWhenDrained = () =>
                    {
                        if (_queue.HasUnfinished) return;
                        QueueDrained -= _closeWhenDrained;
                        _closeWhenDrained = null;
                        Application.Current.Dispatcher.BeginInvoke(close);
                    };
                    QueueDrained += _closeWhenDrained;
                }
                _queue.Paused = false;
                return false;

            default:
                return false;
        }
    }

    private Action? _closeWhenDrained;

    private bool AskDeleteVideos(IReadOnlyList<string> sources)
    {
        var mode = _settings.Current.DeleteOriginalVideo;
        if (mode == CleanupMode.Never || sources.Count == 0) return false;
        if (mode != CleanupMode.Ask) return true;

        var what = sources.Count == 1
            ? $"Delete the original video when the job is done?\n\n{Path.GetFileName(sources[0])}"
            : $"Delete the {sources.Count} original video files once their jobs are done?";
        return Confirm($"{what}\n\n{DeletionNote(sources.Count)}", "Delete original");
    }

    /// <summary>Records on a cut job what to delete afterwards, asking now rather than later.</summary>
    private void AskCleanup(QueueJob job, string source, string? csvPath)
    {
        if (AskDeleteVideos(new[] { source })) job.DeleteSources.Add(source);

        var mode = _settings.Current.DeleteBookmarksFile;
        if (mode == CleanupMode.Never || string.IsNullOrWhiteSpace(csvPath) || !File.Exists(csvPath)) return;

        if (mode != CleanupMode.Ask || Confirm(
                $"Delete the bookmarks file when the job is done?\n\n{Path.GetFileName(csvPath)}\n\n{DeletionNote(1)}",
                "Delete bookmarks file"))
        {
            job.DeleteCsv = csvPath;
            job.CsvContent = ReadOrNull(csvPath);
        }
    }

    private static string? ReadOrNull(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------------
    // Running
    // ------------------------------------------------------------------

    private async Task RunQueueJobAsync(QueueJob job, CancellationToken ct)
    {
        var ffmpeg = _queueFfmpeg;
        ffmpeg.Encoder = job.Encoder.Encoder;
        ffmpeg.QualityArgs = job.Encoder.QualityArgs;
        ffmpeg.PreciseCuts = job.Encoder.PreciseCuts;
        ffmpeg.SmartCuts = job.Encoder.SmartCuts;
        ffmpeg.NormalizeAudio = job.Encoder.NormalizeAudio;

        var count = job.Steps.Count;
        var succeeded = false;
        string? summary = null;

        ProgressPercent = 0;
        Job.Begin(job.Title, count, logLine: $"{job.Title} from {SourceList(job.Inputs.ToList())}");

        try
        {
            for (var i = 0; i < count; i++)
            {
                var step = job.Steps[i];
                if (step.Finished) continue;
                ct.ThrowIfCancellationRequested();

                var missing = step.Inputs.FirstOrDefault(p => !File.Exists(p));
                if (missing is not null)
                    throw new FileNotFoundException($"{Path.GetFileName(missing)} is not there any more.");

                if (File.Exists(step.Output) && !step.MayOverwrite)
                {
                    var free = NextFreeName(step.Output);
                    Warn($"{Path.GetFileName(step.Output)} exists now. Saving as {Path.GetFileName(free)}");
                    _queue.Redirect(step, free);
                }

                var name = Path.GetFileName(step.Output);
                Job.SetFile(i, name);
                var what = job.Title == "Splitting clips" ? "Splitting segment" : job.Title;
                StatusText = count > 1
                    ? $"{what} {i + 1}/{count} as {name}{Range(step)}"
                    : $"{what} as {name}{Range(step)}";

                var index = i;
                var progress = new Progress<FFmpegProgressEventArgs>(p =>
                {
                    var percent = (index + p.Percent / 100.0) / count * 100;
                    ProgressPercent = percent;
                    Job.Report(p.Message, percent);

                    // The console line for each segment or file of a merge.
                    if (count == 1 && !step.QuickSave &&
                        step.Kind is StepKind.Cut or StepKind.Join or StepKind.RemoveSilences)
                        StatusText = Said(p);
                    if (p.ItemIndex is { } segment && segment >= 0 && segment < step.Cuts.Count)
                        MarkQueueStep(step, step.Cuts[segment]);
                });

                summary = await RunStepAsync(job, step, progress, ct);
                ct.ThrowIfCancellationRequested();
                step.Finished = true;
                _queue.Save();
            }

            succeeded = true;
        }
        finally
        {
            ProgressPercent = 0;
            ClearStep();
            if (MergeFiles.Count > 0) ClearMergeList();
            if (!succeeded)
            {
                Job.End();
                if (ct.IsCancellationRequested) StatusText = $"{job.Title} canceled.";
                else Fail($"{job.Title} failed");
            }
        }

        if (summary is not null && count == 1) job.Note = summary;
        // Several outputs are summed up by the folder they are in.
        var made = job.Steps.Count > 1 && job.Title != "Stripping audio"
            ? Path.GetDirectoryName(job.Steps[^1].Output)
            : job.Steps[^1].Output;
        Job.Complete(DoneHeadline(job), made, summary: summary);
    }

    private static string DoneHeadline(QueueJob job)
    {
        var count = job.Steps.Count;
        return job.Title switch
        {
            "Merging cuts" => $"Merged {job.Steps[0].Cuts.Count} cuts into",
            "Trimming cut" => "Trimmed cut into",
            "Merging files" => $"Merged {job.Steps[0].Inputs.Count} files into",
            "Splitting clips" => $"Split into {count} clip(s) in",
            "Quick save" => $"Quick saved clip {job.Steps[0].Cuts[0].Index} to",
            "Removing silences" => "Removed silences into",
            "Cropping video" => "Cropped video written to",
            "Adding watermark" => "Watermarked into",
            "Stripping audio" => "Stripped audio into",
            "Removing the audio track" => "Removed the audio into",
            var t when t.StartsWith("Converting") => "Converted into",
            var t when t.StartsWith("Compressing") => "Compressed into",
            var t when t.StartsWith("Exporting") => $"Exported {count} file(s) to",
            var t => $"{t} done"
        };
    }

    private static string Range(QueueStep step) => step.Cuts.Count == 1
        ? $" from {Bookmark.FormatTime(step.Cuts[0].Start)} - {Bookmark.FormatTime(step.Cuts[0].End)}"
        : string.Empty;

    /// <summary>The row on screen matching a cut, when its video is the one open.</summary>
    private Bookmark? RowFor(QueueStep step, CutData cut) =>
        step.Inputs.Count > 0 &&
        string.Equals(step.Inputs[0], Session.VideoPath, StringComparison.OrdinalIgnoreCase)
            ? Session.Bookmarks.FirstOrDefault(b => b.StartSeconds == cut.Start && b.EndSeconds == cut.End)
            : null;

    private Bookmark? _markedByQueue;

    private void MarkQueueStep(QueueStep step, CutData cut)
    {
        var row = RowFor(step, cut);
        if (ReferenceEquals(row, _markedByQueue) && row?.IsCurrentStep == true) return;
        _markedByQueue = row;
        MarkStep(row);
    }

    /// <summary>Writes one step's output. Returns anything worth saying about it.</summary>
    private async Task<string?> RunStepAsync(QueueJob job, QueueStep step,
        IProgress<FFmpegProgressEventArgs> progress, CancellationToken ct)
    {
        var ffmpeg = _queueFfmpeg;
        var input = step.Inputs[0];
        var output = step.Output;
        var format = VideoFormats.FromKey(step.FormatKey);
        var cuts = step.Cuts.Select(c => c.ToBookmark()).ToList();
        string? summary = null;

        // Merge and join write under a temporary name themselves; the rest
        // are given one here.
        Task Safely(Func<string, Task> write) => ffmpeg.WriteViaPartialAsync(output, step.Inputs, write);

        if (cuts.Count == 1) MarkQueueStep(step, step.Cuts[0]);

        switch (step.Kind)
        {
            case StepKind.Cut:
                await ffmpeg.MergeBookmarksAsync(input, output, cuts, progress, ct, format,
                    cuts.Count > 1 ? "Merging" : "Trimming");
                summary = await DescribeCutAsync(output, cuts.Count);
                break;

            case StepKind.Join:
                BeginMergeList(step.Inputs);
                _ = FillMergeListAsync(MergeFiles.ToList(), StoryboardView)
                    .ContinueWith(t => Diagnostics.Swallowed("MergeList.Fill", t.Exception!),
                                  TaskContinuationOptions.OnlyOnFaulted);
                var joining = new Progress<FFmpegProgressEventArgs>(p =>
                {
                    progress.Report(p);
                    if (MergeFiles.Count > 0) MarkMergeStep(p.Current);
                });
                await ffmpeg.ConcatFilesAsync(step.Inputs, output, joining, ct);
                break;

            case StepKind.RemoveSilences:
                summary = await RemoveSilencesStepAsync(job, step, format, progress, ct);
                if (summary is null) return "nothing to remove, so nothing was written";
                break;

            case StepKind.Crop:
                await Safely(o => ffmpeg.CropVideoAsync(input, o, step.CropX, step.CropY,
                                                        step.CropWidth, step.CropHeight, progress, ct));
                break;

            case StepKind.Convert:
                await Safely(o => ffmpeg.ConvertVideoAsync(input, o, format, progress, ct));
                break;

            case StepKind.StripAudio:
                await Safely(o => ffmpeg.StripAudioAsync(input, o, progress, ct));
                break;

            case StepKind.RemoveAudio:
                await Safely(o => ffmpeg.RemoveAudioAsync(input, o, progress, ct));
                break;

            case StepKind.Compress:
                await Safely(o => ffmpeg.CompressToSizeAsync(input, o, step.TargetBytes, progress, ct));
                break;

            case StepKind.Watermark:
                await Safely(o => ffmpeg.AddWatermarkAsync(input, o, step.Watermark!, format, progress, ct));
                break;

            case StepKind.Animation:
                await Safely(o => ffmpeg.ExportAnimationAsync(input, o, cuts[0], step.Webp, step.Fps,
                                                              step.Width, progress, ct));
                break;
        }

        LogCreated(Path.GetFileName(output), Path.GetDirectoryName(output) ?? "");

        if (step.PlaylistPath is { } playlist)
        {
            _playlists.AddFiles(playlist, new[] { output });
            PlaylistsChanged?.Invoke();
            Done($"Added {Path.GetFileName(output)} → {Path.GetFileName(playlist)}");
        }

        if (step.QuickSave && RowFor(step, step.Cuts[0]) is { } row) row.QuickSaved = true;

        return summary;
    }

    /// <summary>Length, size and audio sync of what a cut produced, warning where it is off.</summary>
    private async Task<string> DescribeCutAsync(string output, int cuts)
    {
        var drift = _queueFfmpeg.LastAudioDriftSeconds;
        var driftText = drift is { } d && Math.Abs(d) > FFmpegService.AudioSyncToleranceSeconds
            ? $"audio runs {Math.Abs(d) * 1000:0}ms {(d > 0 ? "longer" : "shorter")} than the video"
            : null;
        var warning = _queueFfmpeg.LastOutputWarning;

        if (warning is not null)
            WarnAboutOutput("Output doesn't match the marked range",
                            driftText is null ? warning : $"{warning} Also, {driftText}.");
        else if (driftText is not null)
            WarnAboutOutput("Audio may drift out of sync",
                            char.ToUpperInvariant(driftText[0]) + driftText[1..] +
                            " — most noticeable near the cut points.");

        var duration = await _queueFfmpeg.GetDurationAsync(output);
        var mb = new FileInfo(output) is { Exists: true } file ? file.Length / 1024.0 / 1024.0 : 0;
        var made = (cuts > 1 ? $"{cuts} cuts · " : "") + $"{Bookmark.FormatTime(duration)} · {mb:0.#} MB";

        return $"{made} · {driftText ?? "audio in sync"}";
    }

    /// <summary>Null when there was nothing to take out.</summary>
    private async Task<string?> RemoveSilencesStepAsync(QueueJob job, QueueStep step, VideoFormats.Format format,
        IProgress<FFmpegProgressEventArgs> progress, CancellationToken ct)
    {
        var source = step.Inputs[0];
        var settings = step.Silence ?? SilenceSettings.Default;

        // The scan is the first fifth of the bar; cutting and joining the rest.
        IProgress<FFmpegProgressEventArgs> Slice(double from, double share) =>
            new Progress<FFmpegProgressEventArgs>(p => progress.Report(new FFmpegProgressEventArgs
            {
                Message = p.Message,
                Current = (int)(from + p.Percent * share),
                Total = 100
            }));

        var duration = await _queueFfmpeg.GetDurationAsync(source);
        var spoken = await _queueFfmpeg.DetectRangesAsync(source,
            new DetectionSettings(DetectionMode.Silence, settings.ThresholdDb, settings.MinSilenceSeconds, 0),
            Slice(0, 0.2), ct);

        var keep = PadAndJoin(spoken, settings.PaddingSeconds, duration);
        var kept = keep.Sum(r => r.Duration);

        if (keep.Count == 0 || (keep.Count == 1 && duration - kept < 0.5))
        {
            job.DeleteSources.Clear();
            Warn(keep.Count == 0
                ? "The whole video is silent at that level, so nothing was written."
                : "No silences long enough to remove, so nothing was written.");
            return null;
        }

        var cuts = keep.Select((r, i) => new Bookmark { Index = i + 1, StartSeconds = r.Start, EndSeconds = r.End })
                       .ToList();

        await _queueFfmpeg.MergeBookmarksAsync(source, step.Output, cuts, Slice(20, 0.8), ct, format, "Keeping");

        return $"Removed {Bookmark.FormatTime(duration - kept)} of silence · {Bookmark.FormatTime(kept)} left";
    }

    // ------------------------------------------------------------------
    // Afterwards
    // ------------------------------------------------------------------

    private async Task DeleteAfterJobsAsync()
    {
        var (sources, bookmarkFiles) = _queue.TakeDeletions();
        var deleted = new List<string>();
        var failed = new List<string>();

        // Cuts added to a video since the job was queued would be lost, so a
        // bookmarks file that has changed is kept, and its video with it.
        var changed = bookmarkFiles.Where(f => File.Exists(f.Csv) && ReadOrNull(f.Csv) != f.Content).ToList();
        foreach (var f in changed)
            Warn($"{Path.GetFileName(f.Csv)} has changed since the job was added, so it and its video were kept.");
        var kept = changed.SelectMany(f => f.Reads).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var playing = sources.FirstOrDefault(p => string.Equals(p, Session.VideoPath, StringComparison.OrdinalIgnoreCase));

        foreach (var path in sources.Where(File.Exists))
        {
            if (kept.Contains(path)) continue;
            if (path == playing) _mpc.CloseFile();
            await RecycleAsync(path, deleted, failed);
        }
        if (playing is not null && deleted.Contains(playing)) ClearLoadedSession();

        foreach (var csv in bookmarkFiles.Except(changed).Select(f => f.Csv).Where(File.Exists))
        {
            var onScreen = string.Equals(csv, Session.CsvPath, StringComparison.OrdinalIgnoreCase);
            if (onScreen) Session.Bookmarks.Clear();

            if (TryDeleteBookmarkFile(out var error, csv))
            {
                deleted.Add(csv);
                if (onScreen) Session.NotifyDurationChanged();
            }
            else failed.Add($"{Path.GetFileName(csv)}: {error}");
        }

        if (deleted.Count > 0)
        {
            StatusOnly(deleted.Count == 1
                ? DeletedNote(Path.GetFileName(deleted[0]))
                : DeletedNote($"{deleted.Count} file(s)"));
            LogDeleted(deleted);
        }

        if (failed.Count > 0)
            MessageBox.Show(string.Join("\n", failed), "Delete after operation",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Raised when the queue runs out of work.</summary>
    public event Action? QueueDrained;

    private void OnQueueIdle(IReadOnlyList<QueueJob> ran)
    {
        var failed = ran.Where(j => j.State == JobState.Failed).ToList();

        if (ran.Count > 1)
            Done($"Task list finished: {ran.Count(j => j.State == JobState.Done)} done, {failed.Count} failed");

        if (failed.Count > 0)
            ShowError(string.Join("\n\n", failed.Select(j => $"{j.Title} — {j.SourceDisplay}\n{j.Note}")),
                      failed.Count == 1 ? $"{failed[0].Title} failed" : $"{failed.Count} jobs failed");

        QueueDrained?.Invoke();
    }

    // ------------------------------------------------------------------
    // "Then…": work on a waiting job's output
    // ------------------------------------------------------------------

    /// <summary>Adds a whole-file job that runs on what <paramref name="before"/> writes.</summary>
    public async void ThenDo(QueueJob before, StepKind kind)
    {
        var inputs = before.Steps.Select(s => s.Output).ToList();
        var format = OutputFormat;
        var template = new QueueStep { Kind = kind, FormatKey = format.Key };
        var extension = format.Extension;
        var title = "";

        switch (kind)
        {
            case StepKind.Compress:
                var compress = new CompressDialog(_lastCompressMegabytes) { Owner = DialogOwner };
                if (compress.ShowDialog() != true) return;
                _lastCompressMegabytes = compress.TargetMegabytes;
                template.TargetBytes = (long)(compress.TargetMegabytes * 1024 * 1024);
                extension = ".mp4";
                title = $"Compressing to {compress.TargetMegabytes:0.##} MB";
                break;

            case StepKind.Watermark:
                var mark = new WatermarkDialog(_lastWatermark) { Owner = DialogOwner };
                if (mark.ShowDialog() != true) return;
                template.Watermark = _lastWatermark = mark.Spec;
                title = "Adding watermark";
                break;

            case StepKind.Convert:
                title = "Converting video";
                break;

            case StepKind.RemoveAudio:
                title = "Removing the audio track";
                break;

            default:
                return;
        }

        BeginNameBatch(inputs.Count);
        var steps = new List<QueueStep>();
        using var claims = new OutputClaims(_claimedOutputs);

        for (var i = 0; i < inputs.Count; i++)
        {
            _batchRemaining = inputs.Count - i;
            var ext = kind == StepKind.RemoveAudio ? Path.GetExtension(inputs[i]) : extension;
            var candidate = GetSuffixedOutputPath(inputs[i], ext, ResolveSaveToDirectory());
            if (string.Equals(candidate, inputs[i], StringComparison.OrdinalIgnoreCase))
                candidate = NextFreeName(candidate);

            var path = await ResolveOutputPathAsync(candidate);
            if (_runCanceled) return;
            if (path is null) continue;
            claims.Add(path);

            var step = NewStep(kind, path, inputs[i]);
            step.FormatKey = template.FormatKey;
            step.TargetBytes = template.TargetBytes;
            step.Watermark = template.Watermark;
            steps.Add(step);
        }

        if (steps.Count == 0) return;

        var job = NewJob(title, steps.ToArray());
        job.After = before.Id;
        Enqueue(job);
    }
}
