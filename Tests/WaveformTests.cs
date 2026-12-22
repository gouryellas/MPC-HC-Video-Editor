using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MpcHcVideoEditor.Services;
using MpcHcVideoEditor.Tests.Fixtures;
using Xunit;

namespace MpcHcVideoEditor.Tests;

/// <summary>
/// A waveform drawn in pieces has to be the same picture as one drawn whole.
/// </summary>
public class WaveformTests
{
    [Fact]
    public async Task Pieces_join_into_the_picture_one_pass_draws()
    {
        var path = Path.Combine(Path.GetTempPath(), $"waveform-{Guid.NewGuid():N}.m4a");
        try
        {
            // Two minutes of tone, silent for every other stretch.
            var ffmpeg = Path.Combine(TestVideos.FfmpegFolder, "ffmpeg.exe");
            using (var make = Process.Start(new ProcessStartInfo(File.Exists(ffmpeg) ? ffmpeg : "ffmpeg",
                       "-loglevel error -y -f lavfi -i \"aevalsrc='0.5*sin(300*t)*gt(sin(t/3),0)':d=120\" " +
                       $"-c:a aac \"{path}\"") { UseShellExecute = false, CreateNoWindow = true })!)
                await make.WaitForExitAsync();

            var service = new FFmpegService(TestVideos.FfmpegFolder);
            var whole = Columns(await service.RenderWaveformAsync(path, pieces: 1));
            var joined = Columns(await service.RenderWaveformAsync(path, pieces: 8));

            Assert.Equal(1600, joined.Length);

            // The gate and the encoder's padding may move an edge by a pixel
            // or two; anything more is a piece in the wrong place.
            var differing = whole.Zip(joined).Count(p => Math.Abs(p.First - p.Second) > 4);
            Assert.True(differing < 80, $"{differing} of 1600 columns differ");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task With_no_thumbnails_to_wait_for_the_wait_is_short()
    {
        var thumbnails = new ThumbnailService(new FFmpegService(TestVideos.FfmpegFolder));
        var watch = Stopwatch.StartNew();

        await thumbnails.WaitUntilIdleAsync();

        Assert.InRange(watch.ElapsedMilliseconds, 400, 3000);
    }

    [Fact]
    public async Task The_wait_outlasts_thumbnails_asked_for_one_by_one()
    {
        var thumbnails = new ThumbnailService(new FFmpegService(TestVideos.FfmpegFolder));
        var video = TestVideos.ConstantRate;

        async Task Draw()
        {
            for (var i = 0; i < 6; i++) await thumbnails.GetAsync(video, i * 0.2);
        }

        var last = Draw();
        await thumbnails.WaitUntilIdleAsync();

        Assert.True(last.IsCompleted, "the wait ended with thumbnails still to draw");
    }

    /// <summary>How many pixels are painted in each column.</summary>
    private static int[] Columns(byte[]? png)
    {
        Assert.NotNull(png);
        using var input = new MemoryStream(png!);
        var frame = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);

        return Enumerable.Range(0, bgra.PixelWidth)
            .Select(x => Enumerable.Range(0, bgra.PixelHeight).Count(y => pixels[y * stride + x * 4 + 3] > 0))
            .ToArray();
    }
}
