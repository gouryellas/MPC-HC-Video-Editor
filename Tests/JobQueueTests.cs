using System.IO;
using MpcHcVideoEditor.Dialogs;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

/// <summary>Order, failures, waiting on another job, deleting originals and keeping the queue.</summary>
public class JobQueueTests
{
    private static QueueJob Job(string input, string output, string title = "Test") => new()
    {
        Title = title,
        Steps = new() { new QueueStep { Kind = StepKind.Convert, Inputs = new() { input }, Output = output } }
    };

    /// <summary>A paused queue that records what ran and fails the titles asked to.</summary>
    private static (JobQueue Queue, List<string> Ran, Func<Task> Drain) Make(string? file = null)
    {
        var queue = new JobQueue(file) { Paused = true };
        var ran = new List<string>();
        queue.Run = (job, _) =>
        {
            ran.Add(job.Title);
            return job.Title.StartsWith("bad") ? throw new InvalidOperationException("no") : Task.CompletedTask;
        };

        async Task Drain()
        {
            var idle = new TaskCompletionSource();
            queue.Idle += _ => idle.TrySetResult();
            queue.Paused = false;
            await idle.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        return (queue, ran, Drain);
    }

    [Fact]
    public async Task Jobs_run_in_order_and_a_failure_does_not_stop_the_rest()
    {
        var (queue, ran, drain) = Make();
        queue.Add(Job("a", "1", "first"));
        queue.Add(Job("b", "2", "bad"));
        queue.Add(Job("c", "3", "last"));

        await drain();

        Assert.Equal(new[] { "first", "bad", "last" }, ran);
        Assert.Equal(new[] { JobState.Done, JobState.Failed, JobState.Done }, queue.Jobs.Select(j => j.State));
    }

    [Fact]
    public async Task A_job_waiting_on_a_failed_one_is_skipped()
    {
        var (queue, ran, drain) = Make();
        var first = Job("a", "made", "bad");
        var then = Job("made", "small", "then");
        then.After = first.Id;
        queue.Add(first);
        queue.Add(then);

        await drain();

        Assert.Equal(new[] { "bad" }, ran);
        Assert.Equal(JobState.Canceled, then.State);
    }

    [Fact]
    public async Task An_original_is_handed_out_only_when_every_job_reading_it_is_done()
    {
        var (queue, _, drain) = Make();
        var deletes = Job("video", "1");
        deletes.DeleteSources.Add("video");
        var later = Job("video", "2");
        queue.Add(deletes);
        queue.Add(later);
        var seen = new List<int>();
        queue.Succeeded += _ => seen.Add(queue.TakeDeletions().Sources.Count);

        await drain();

        Assert.Equal(new[] { 0, 1 }, seen);
    }

    [Fact]
    public async Task A_failed_job_keeps_the_original()
    {
        var (queue, _, drain) = Make();
        var deletes = Job("video", "1");
        deletes.DeleteSources.Add("video");
        queue.Add(deletes);
        queue.Add(Job("video", "2", "bad"));
        var taken = new List<string>();
        queue.Succeeded += _ => taken.AddRange(queue.TakeDeletions().Sources);

        await drain();

        Assert.Empty(taken);
        Assert.Empty(deletes.DeleteSources);
    }

    [Fact]
    public async Task The_count_is_of_jobs_still_to_finish()
    {
        var (queue, _, drain) = Make();
        queue.Add(Job("a", "1"));
        queue.Add(Job("b", "2", "bad"));
        Assert.Equal(2, queue.UnfinishedCount);

        await drain();

        Assert.Equal(0, queue.UnfinishedCount);
    }

    [Fact]
    public void Waiting_jobs_hold_their_output_names()
    {
        var (queue, _, _) = Make();
        var job = Job("a", @"C:\x\out.mp4");
        queue.Add(job);

        Assert.True(queue.IsPlanned(@"C:\X\OUT.mp4"));
        queue.Cancel(job);
        Assert.False(queue.IsPlanned(@"C:\x\out.mp4"));
    }

    [Fact]
    public void Unfinished_jobs_come_back_paused_with_everything_they_need()
    {
        var file = Path.Combine(Path.GetTempPath(), "mve-queue-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        var (queue, _, _) = Make(file);
        var job = Job("a", "b", "kept");
        job.Steps[0].Cuts.Add(CutData.From(new Bookmark { Index = 2, StartSeconds = 1, EndSeconds = 5, Speed = 2 }));
        job.Steps[0].Silence = new SilenceSettings(-40, 1, 0.2);
        job.Steps[0].Watermark = new FFmpegService.WatermarkSpec("text", null,
            FFmpegService.WatermarkPosition.Center, 5, 0.5);
        queue.Add(job);
        queue.Close(keep: true);

        var again = new JobQueue(file);
        Assert.Equal(1, again.Load());

        Assert.True(again.Paused);
        var step = again.Jobs[0].Steps[0];
        Assert.Equal(job.Steps[0].Cuts[0], step.Cuts[0]);
        Assert.Equal(job.Steps[0].Silence, step.Silence);
        Assert.Equal(job.Steps[0].Watermark, step.Watermark);
        File.Delete(file);
    }
}
