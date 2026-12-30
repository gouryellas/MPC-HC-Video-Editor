using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>A bookmarks file ready to delete, what it held, and the videos its jobs read.</summary>
public sealed record BookmarkFileDeletion(string Csv, string? Content, List<string> Reads);

/// <summary>
/// Runs jobs one at a time, in order. Knows nothing about ffmpeg or the
/// window: whoever owns it supplies <see cref="Run"/>. Used from the UI thread.
/// </summary>
public sealed partial class JobQueue : ObservableObject
{
    private readonly string? _file;
    private CancellationTokenSource? _cancel;
    private bool _closing;

    /// <param name="file">Where unfinished jobs are kept between sessions; null keeps none.</param>
    public JobQueue(string? file = null) => _file = file;

    public ObservableCollection<QueueJob> Jobs { get; } = new();

    /// <summary>Does the work of one job. Throwing fails it.</summary>
    public Func<QueueJob, CancellationToken, Task> Run { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>False while something outside the queue is using ffmpeg.</summary>
    public Func<bool> CanStart { get; set; } = () => true;

    /// <summary>A job succeeded.</summary>
    public event Action<QueueJob>? Succeeded;

    /// <summary>Nothing left to run. Carries the jobs that ran since the last time.</summary>
    public event Action<IReadOnlyList<QueueJob>>? Idle;

    /// <summary>A job was taken off the list by hand.</summary>
    public event Action<QueueJob>? Removed;

    private readonly List<QueueJob> _ran = new();

    [ObservableProperty] private bool _paused;
    [ObservableProperty] private QueueJob? _running;

    public int WaitingCount => Jobs.Count(j => j.State == JobState.Waiting);

    /// <summary>Jobs not yet finished: the running one and those waiting.</summary>
    public int UnfinishedCount => Jobs.Count(j => j.State is JobState.Waiting or JobState.Running);

    /// <summary>Something is running or will run.</summary>
    public bool IsBusy => Running is not null || (!Paused && WaitingCount > 0);

    /// <summary>Something is running or waiting, paused or not.</summary>
    public bool HasUnfinished => Running is not null || WaitingCount > 0;

    /// <summary>For the status bar.</summary>
    public string Summary
    {
        get
        {
            var waiting = WaitingCount;
            var failed = Jobs.Count(j => j.State == JobState.Failed);
            var parts = new List<string>();
            if (Running is not null) parts.Add("1 running");
            if (waiting > 0) parts.Add($"{waiting} waiting");
            if (failed > 0) parts.Add($"{failed} failed");
            if (Paused && waiting > 0) parts.Add("paused");
            return parts.Count == 0 ? "Task list" : "Task list: " + string.Join(", ", parts);
        }
    }

    partial void OnPausedChanged(bool value)
    {
        Changed();
        if (!value) Pump();
    }

    public void Add(QueueJob job)
    {
        Jobs.Add(job);
        Changed();
        Pump();
    }

    /// <summary>Whether a job still to run is going to write this file.</summary>
    public bool IsPlanned(string path) => Jobs
        .Where(j => j.State is JobState.Waiting or JobState.Running)
        .SelectMany(j => j.Steps)
        .Any(s => !s.Finished && Same(s.Output, path));

    /// <summary>Starts the next job if nothing is running.</summary>
    public async void Pump()
    {
        if (Running is not null || _closing) return;

        SkipOrphans();
        if (Paused || !CanStart()) return;

        var job = Jobs.FirstOrDefault(j => j.State == JobState.Waiting && Ready(j));
        if (job is null)
        {
            if (_ran.Count > 0)
            {
                var ran = _ran.ToList();
                _ran.Clear();
                Idle?.Invoke(ran);
            }
            return;
        }

        Running = job;
        using var cancel = _cancel = new CancellationTokenSource();
        job.Note = string.Empty;
        job.State = JobState.Running;
        Changed();

        try
        {
            await Run(job, cancel.Token);
            if (_closing) return;
            job.State = JobState.Done;
            Succeeded?.Invoke(job);
        }
        catch (OperationCanceledException)
        {
            if (_closing) return;
            job.State = JobState.Canceled;
            KeepFiles(job);
        }
        catch (Exception ex)
        {
            if (_closing) return;
            job.Note = ex.Message;
            job.State = JobState.Failed;
            KeepFiles(job);
        }

        _ran.Add(job);
        _cancel = null;
        Running = null;
        Changed();

        if (ReferenceEquals(job, _discard))
        {
            _discard = null;
            Remove(job);
        }

        // Posted rather than called, so a run of jobs that finish at once
        // does not build up on the stack.
        await Task.Yield();
        Pump();
    }

    private bool Ready(QueueJob job) =>
        job.After is not { } id || Jobs.All(j => j.Id != id) || Jobs.Any(j => j.Id == id && j.State == JobState.Done);

    /// <summary>A job waiting on one that will not now produce its file is dropped.</summary>
    private void SkipOrphans()
    {
        bool skipped;
        do
        {
            skipped = false;
            foreach (var job in Jobs.Where(j => j.State == JobState.Waiting && j.After is not null).ToList())
            {
                var before = Jobs.FirstOrDefault(j => j.Id == job.After);
                if (before?.State is not (JobState.Failed or JobState.Canceled)) continue;

                job.Note = "skipped, the job before it did not finish";
                job.State = JobState.Canceled;
                KeepFiles(job);
                skipped = true;
            }
        } while (skipped);
    }

    public void Cancel(QueueJob job)
    {
        if (ReferenceEquals(job, Running)) { _cancel?.Cancel(); return; }
        if (job.State != JobState.Waiting) return;

        job.State = JobState.Canceled;
        KeepFiles(job);
        Changed();
        Pump();
    }

    private QueueJob? _discard;

    /// <summary>Removes a task, stopping it first if it is the one running.</summary>
    public void Discard(QueueJob job)
    {
        if (!ReferenceEquals(job, Running))
        {
            Remove(job);
            return;
        }

        _discard = job;
        _cancel?.Cancel();
    }

    public void Remove(QueueJob job)
    {
        if (ReferenceEquals(job, Running)) return;

        if (job.State != JobState.Done)
        {
            KeepFiles(job);

            // Anything reading its output has nothing to read now.
            foreach (var later in Jobs.Where(j => j.After == job.Id && j.State == JobState.Waiting).ToList())
            {
                later.Note = "skipped, the job before it was removed";
                later.State = JobState.Canceled;
                KeepFiles(later);
            }
        }

        Jobs.Remove(job);
        if (job.State != JobState.Done) Removed?.Invoke(job);
        Changed();
        Pump();
    }

    /// <summary>
    /// Removes every job but the running one. All at once, so that nothing
    /// starts part way through.
    /// </summary>
    public void Clear()
    {
        foreach (var job in Jobs.Where(j => !ReferenceEquals(j, Running)).ToList())
        {
            if (job.State != JobState.Done) KeepFiles(job);
            Jobs.Remove(job);
            if (job.State != JobState.Done) Removed?.Invoke(job);
        }
        Changed();
        Pump();
    }

    public void Retry(QueueJob job)
    {
        if (job.State is not (JobState.Failed or JobState.Canceled)) return;

        job.Note = string.Empty;
        job.State = JobState.Waiting;

        // Back of the line, followed by anything that was skipped because of it.
        Jobs.Move(Jobs.IndexOf(job), Jobs.Count - 1);
        Changed();

        foreach (var later in Jobs.Where(j => j.After == job.Id && j.State == JobState.Canceled).ToList())
            Retry(later);

        Pump();
    }

    public void Move(QueueJob job, int by)
    {
        if (job.State != JobState.Waiting) return;

        var from = Jobs.IndexOf(job);
        for (var to = from + by; to >= 0 && to < Jobs.Count; to += by)
        {
            if (Jobs[to].State != JobState.Waiting) continue;
            Jobs.Move(from, to);
            Changed();
            return;
        }
    }

    public void ClearFinished()
    {
        foreach (var job in Jobs.Where(j => j.State is JobState.Done or JobState.Failed or JobState.Canceled).ToList())
            Remove(job);
    }

    /// <summary>A job is writing under another name: later jobs read that one.</summary>
    public void Redirect(QueueStep step, string output)
    {
        var old = step.Output;
        step.Output = output;

        foreach (var job in Jobs.Where(j => j.State != JobState.Done))
        {
            foreach (var later in job.Steps.Where(s => !ReferenceEquals(s, step)))
                for (var i = 0; i < later.Inputs.Count; i++)
                    if (job.After is not null && Same(later.Inputs[i], old)) later.Inputs[i] = output;
            job.NamesChanged();
        }
        Changed();
    }

    /// <summary>A job that did not finish keeps every original it reads.</summary>
    private void KeepFiles(QueueJob job)
    {
        var read = job.Inputs.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var other in Jobs.Append(job))
        {
            other.DeleteSources.RemoveAll(read.Contains);
            if (other.Inputs.Any(read.Contains)) other.DeleteCsv = null;
        }
    }

    /// <summary>
    /// Originals and bookmark files that nothing left in the queue still needs.
    /// Each is handed out once.
    /// </summary>
    public (List<string> Sources, List<BookmarkFileDeletion> BookmarkFiles) TakeDeletions()
    {
        var unfinished = Jobs.Where(j => j.State != JobState.Done).ToList();
        var done = Jobs.Where(j => j.State == JobState.Done).ToList();

        var sources = done.SelectMany(j => j.DeleteSources)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(s => !unfinished.Any(j => j.Inputs.Any(i => Same(i, s))))
            .ToList();

        var files = done.Where(j => j.DeleteCsv is not null)
            .Where(j => !unfinished.Any(u => u.Inputs.Intersect(j.Inputs, StringComparer.OrdinalIgnoreCase).Any()))
            .GroupBy(j => j.DeleteCsv!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BookmarkFileDeletion(g.Key, g.Last().CsvContent,
                g.SelectMany(j => j.Inputs).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();

        foreach (var job in Jobs)
        {
            job.DeleteSources.RemoveAll(s => sources.Contains(s, StringComparer.OrdinalIgnoreCase));
            if (files.Any(f => Same(f.Csv, job.DeleteCsv))) job.DeleteCsv = null;
        }

        Changed();
        return (sources, files);
    }

    private void Changed()
    {
        var next = Paused && Running is null ? Jobs.FirstOrDefault(j => j.State == JobState.Waiting) : null;
        foreach (var job in Jobs) job.CanResume = ReferenceEquals(job, next);

        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(WaitingCount));
        OnPropertyChanged(nameof(UnfinishedCount));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(HasUnfinished));
        Save();
    }

    private sealed record Saved(List<QueueJob> Jobs);

    /// <summary>Writes the jobs that have not succeeded, or removes the file if there are none.</summary>
    public void Save()
    {
        if (_file is null || _closing) return;

        try
        {
            var keep = Jobs.Where(j => j.State != JobState.Done).ToList();
            if (keep.Count == 0) { File.Delete(_file); return; }

            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(keep),
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception ex) { Helpers.Diagnostics.Swallowed("JobQueue.Save", ex); }
    }

    /// <summary>Brings back the last session's jobs, paused. Returns how many are waiting.</summary>
    public int Load()
    {
        if (_file is null || !File.Exists(_file)) return 0;

        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_file));
            if (saved is null) return 0;

            foreach (var job in saved.Jobs)
            {
                if (job.State == JobState.Running) job.State = JobState.Waiting;
                Jobs.Add(job);
            }
        }
        catch (Exception ex)
        {
            Helpers.Diagnostics.Swallowed("JobQueue.Load", ex);
            return 0;
        }

        if (WaitingCount > 0) Paused = true;
        Changed();
        return WaitingCount;
    }

    /// <summary>
    /// The program is closing. Keeps or drops what is left, then stops the
    /// running job. Nothing starts afterwards.
    /// </summary>
    public void Close(bool keep)
    {
        if (!keep)
        {
            foreach (var job in Jobs.Where(j => j.State != JobState.Done).ToList()) Jobs.Remove(job);
        }

        Save();
        _closing = true;
        _cancel?.Cancel();
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
