using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

/// <summary>
/// The scene grouping, on pictures built to be obviously alike or obviously
/// not. Nothing here tests the judgement on real photographs — that is a
/// judgement, and the dialog exists so a person makes it.
/// </summary>
public class SceneSorterTests
{
    private static string Scratch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mve-scenes-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A plain 64 × 64 PNG of one colour, with one corner darkened.</summary>
    private static void WritePng(string dir, string name, byte grey, bool corner = false)
    {
        const int side = 64;
        var pixels = new byte[side * side];

        for (var i = 0; i < pixels.Length; i++) pixels[i] = grey;

        if (corner)
            for (var y = 0; y < side / 2; y++)
                for (var x = 0; x < side / 2; x++)
                    pixels[y * side + x] = (byte)(grey > 127 ? 0 : 255);

        var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Gray8, null, pixels, side);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        using var stream = File.Create(Path.Combine(dir, name));
        encoder.Save(stream);
    }

    [Fact]
    public void Pictures_that_look_alike_land_in_one_scene_and_others_start_a_new_one()
    {
        var dir = Scratch();
        try
        {
            // Three of one arrangement, then two of a different one.
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "a3.png", 48, corner: true);
            WritePng(dir, "b1.png", 200);
            WritePng(dir, "b2.png", 205);

            var plan = SceneSorter.Plan(dir, recursive: false, SceneSorter.DefaultSensitivity);

            Assert.Equal(2, plan.Scenes.Count);
            Assert.Equal(3, plan.Scenes[0].Photos.Count);
            Assert.Equal(2, plan.Scenes[1].Photos.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_proposed_names_sort_into_the_same_order_as_the_scenes()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "b1.png", 200);

            var plan = SceneSorter.Plan(dir, recursive: false, SceneSorter.DefaultSensitivity);

            var proposed = plan.Scenes.SelectMany(s => s.Photos).Select(p => p.NewName).ToList();

            Assert.Equal(new[] { "scene-01_001.png", "scene-01_002.png", "scene-02_001.png" },
                         proposed);

            // The whole point: name order is scene order.
            Assert.Equal(proposed, proposed.OrderBy(n => n, StringComparer.Ordinal).ToList());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void An_unticked_scene_is_left_exactly_as_it_was()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "b1.png", 200);

            var plan = SceneSorter.Plan(dir, recursive: false, SceneSorter.DefaultSensitivity);
            Assert.Equal(2, plan.Scenes.Count);

            plan.Scenes[1].IsChecked = false;

            var result = SceneSorter.Apply(plan);

            Assert.Equal(1, result.Renamed);
            Assert.Empty(result.Failures);
            Assert.True(File.Exists(Path.Combine(dir, "scene-01_001.png")));
            Assert.True(File.Exists(Path.Combine(dir, "b1.png")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Each_scene_can_be_put_in_a_folder_of_its_own()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "b1.png", 200);

            var plan = SceneSorter.Plan(dir, false, SceneSorter.DefaultSensitivity, intoFolders: true);
            var result = SceneSorter.Apply(plan);

            Assert.Equal(3, result.Renamed);
            Assert.Empty(result.Failures);

            Assert.True(File.Exists(Path.Combine(dir, "Scene 01", "scene-01_001.png")));
            Assert.True(File.Exists(Path.Combine(dir, "Scene 01", "scene-01_002.png")));
            Assert.True(File.Exists(Path.Combine(dir, "Scene 02", "scene-02_001.png")));

            // Nothing left loose in the folder that was picked.
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// The point of the numbering: it follows when each shot was taken, not
    /// what the file happens to be called.
    /// </summary>
    [Fact]
    public void Numbering_follows_the_time_taken_rather_than_the_filename()
    {
        var dir = Scratch();
        try
        {
            // One scene, named in the opposite order to the order they were
            // taken in — which is what a re-copied or hand-renamed folder
            // looks like.
            WritePng(dir, "zzz.png", 40, corner: true);
            WritePng(dir, "aaa.png", 44, corner: true);

            var first = new DateTime(2026, 4, 17, 8, 0, 0);
            File.SetLastWriteTime(Path.Combine(dir, "zzz.png"), first);
            File.SetLastWriteTime(Path.Combine(dir, "aaa.png"), first.AddMinutes(1));

            var plan = SceneSorter.Plan(dir, false, SceneSorter.DefaultSensitivity);
            var photos = plan.Scenes.SelectMany(s => s.Photos).ToList();

            Assert.Equal("zzz.png", photos[0].Name);
            Assert.Equal("scene-01_001.png", photos[0].NewName);
            Assert.Equal("aaa.png", photos[1].Name);
            Assert.Equal("scene-01_002.png", photos[1].NewName);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// The case the staged rename exists for: running twice must not lose a
    /// picture to a name the folder already holds.
    /// </summary>
    [Fact]
    public void Running_it_twice_keeps_every_picture()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "b1.png", 200);

            SceneSorter.Apply(SceneSorter.Plan(dir, false, SceneSorter.DefaultSensitivity));
            SceneSorter.Apply(SceneSorter.Plan(dir, false, SceneSorter.DefaultSensitivity));

            Assert.Equal(3, Directory.GetFiles(dir, "*.png").Length);
        }
        finally { Directory.Delete(dir, true); }
    }
}
