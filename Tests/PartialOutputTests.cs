using System.IO;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using MpcHcVideoEditor.Tests.Fixtures;
using Xunit;

namespace MpcHcVideoEditor.Tests;

/// <summary>
/// Outputs are built under a temporary name and renamed once complete, and a
/// run works from copies of the cuts.
/// </summary>
public class PartialOutputTests
{
    private static FFmpegService Service() => new(TestVideos.FfmpegFolder);

    private static Bookmark Cut() => new() { Index = 1, StartSeconds = 0.2, EndSeconds = 1.2 };

    private static string NewFolder() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mve-partial-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    [Fact]
    public async Task A_finished_cut_replaces_the_target_and_leaves_nothing_else()
    {
        var folder = NewFolder();
        var target = Path.Combine(folder, "out.mp4");
        File.WriteAllText(target, "old");

        await Service().MergeBookmarksAsync(TestVideos.ConstantRate, target, new[] { Cut() });

        Assert.True(new FileInfo(target).Length > 1024);
        Assert.Equal(new[] { target }, Directory.GetFiles(folder));
    }

    [Fact]
    public async Task A_canceled_cut_leaves_the_existing_file_as_it_was()
    {
        var folder = NewFolder();
        var target = Path.Combine(folder, "out.mp4");
        File.WriteAllText(target, "old");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().MergeBookmarksAsync(
            TestVideos.ConstantRate, target, new[] { Cut() }, null, new CancellationToken(true)));

        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal(new[] { target }, Directory.GetFiles(folder));
    }

    [Fact]
    public async Task The_source_cannot_be_the_output()
    {
        var source = Path.Combine(NewFolder(), "in.mp4");
        File.Copy(TestVideos.ConstantRate, source);
        var before = new FileInfo(source).Length;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service().MergeBookmarksAsync(source, source, new[] { Cut() }));

        Assert.Equal(before, new FileInfo(source).Length);
    }

    [Fact]
    public void A_snapshot_does_not_follow_later_edits()
    {
        var row = Cut();
        var copy = row.Snapshot();

        row.StartSeconds = 0.5;

        Assert.Equal(0.2, copy.StartSeconds);
    }
}
