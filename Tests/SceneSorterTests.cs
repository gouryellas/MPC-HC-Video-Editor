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

    /// <summary>
    /// A plain 64 × 64 PNG of one colour, with one quarter blocked out.
    /// </summary>
    /// <param name="corner">Top left, which is one arrangement.</param>
    /// <param name="far">Bottom right, which is a different one.</param>
    private static void WritePng(string dir, string name, byte grey,
                                 bool corner = false, bool far = false)
    {
        const int side = 64;
        var pixels = new byte[side * side];

        for (var i = 0; i < pixels.Length; i++) pixels[i] = grey;

        var block = (byte)(grey > 127 ? 0 : 255);

        if (corner)
            for (var y = 0; y < side / 2; y++)
                for (var x = 0; x < side / 2; x++)
                    pixels[y * side + x] = block;

        if (far)
            for (var y = side / 2; y < side; y++)
                for (var x = side / 2; x < side; x++)
                    pixels[y * side + x] = block;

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
            // Three of one arrangement, then two of a different one. The
            // second pair is patterned too, not plain grey: a picture with
            // no variation in it has no shape to correlate, and a pair of
            // them cannot produce a join the cut can sit under.
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "a3.png", 48, corner: true);
            WritePng(dir, "b1.png", 200, far: true);
            WritePng(dir, "b2.png", 205, far: true);

            // 60 of four joins puts the cut on the strongest join there is,
            // which the run of three clears and the change of arrangement
            // does not.
            var plan = SceneSorter.Plan(dir, recursive: false, 60);

            // The claim: the three alike ones are one scene, and neither of
            // the others is in it.
            Assert.Equal(new[] { "a1.png", "a2.png", "a3.png" },
                         plan.Scenes[0].Photos.Select(p => p.Name));

            Assert.True(plan.Scenes.Count > 1);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// The offset walks every boundary along by a number of pictures,
    /// which is the adjustment no threshold can make.
    /// </summary>
    [Fact]
    public void An_offset_moves_the_boundary_by_that_many_pictures()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "b1.png", 200, far: true);
            WritePng(dir, "b2.png", 205, far: true);
            WritePng(dir, "b3.png", 210, far: true);

            var at = new DateTime(2026, 4, 17, 8, 0, 0);
            var order = new[] { "a1.png", "a2.png", "b1.png", "b2.png", "b3.png" };

            for (var i = 0; i < order.Length; i++)
                File.SetLastWriteTime(Path.Combine(dir, order[i]), at.AddMinutes(i));

            var plain = SceneSorter.Plan(dir, false, 60);
            Assert.True(plain.Scenes.Count > 1);

            var first = plain.Scenes[0].Photos.Count;

            // One more picture in the first scene, taken from the one below.
            var moved = SceneSorter.Plan(dir, false, 60, offset: 1);

            Assert.Equal(plain.Scenes.Count, moved.Scenes.Count);
            Assert.Equal(first + 1, moved.Scenes[0].Photos.Count);

            // And back the other way.
            var back = SceneSorter.Plan(dir, false, 60, offset: -1);
            Assert.Equal(first - 1, back.Scenes[0].Photos.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// Numbered as one run, in list order, with the scenes deciding the
    /// order and no longer appearing in the names.
    /// </summary>
    [Fact]
    public void Everything_can_be_numbered_as_one_sequence()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "b1.png", 200, far: true);
            WritePng(dir, "b2.png", 205, far: true);

            var at = new DateTime(2026, 4, 17, 8, 0, 0);
            var order = new[] { "a1.png", "a2.png", "b1.png", "b2.png" };

            for (var i = 0; i < order.Length; i++)
                File.SetLastWriteTime(Path.Combine(dir, order[i]), at.AddMinutes(i));

            // Several scenes, numbered straight through regardless.
            var plan = SceneSorter.Plan(dir, false, 60, sequential: true);
            Assert.True(plan.Scenes.Count > 1);

            var names = plan.Scenes.SelectMany(s => s.Photos).Select(p => p.NewName).ToList();

            Assert.Equal(new[] { "001.png", "002.png", "003.png", "004.png" }, names);

            var result = SceneSorter.Apply(plan);
            Assert.Equal(4, result.Renamed);
            Assert.Empty(result.Failures);

            // All in the folder that was picked, no scene folders made.
            Assert.Equal(4, Directory.GetFiles(dir).Length);
            Assert.Empty(Directory.GetDirectories(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// The two ends of the slider, which are the only two settings with a
    /// promise attached: nothing broken, and everything broken.
    /// </summary>
    [Fact]
    public void The_ends_of_the_setting_are_one_scene_and_one_scene_per_picture()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "b1.png", 200, far: true);
            WritePng(dir, "b2.png", 205, far: true);

            var loosest = SceneSorter.Plan(dir, false, 0);
            Assert.Single(loosest.Scenes);
            Assert.Equal(4, loosest.Scenes[0].Photos.Count);

            var tightest = SceneSorter.Plan(dir, false, 100);
            Assert.Equal(4, tightest.Scenes.Count);
            Assert.All(tightest.Scenes, scene => Assert.Single(scene.Photos));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// Turning the setting up can only ever break more joins. Without that
    /// the slider is unusable: a step right gave fewer scenes than the step
    /// before it, and no amount of nudging converged on an answer.
    /// </summary>
    [Fact]
    public void More_sensitivity_never_means_fewer_scenes()
    {
        var dir = Scratch();
        try
        {
            for (var i = 0; i < 10; i++)
                WritePng(dir, $"p{i:00}.png", (byte)(20 + i * 20), corner: i % 3 != 0, far: i % 3 == 0);

            var before = 0;

            for (var setting = 0; setting <= 100; setting += 5)
            {
                var now = SceneSorter.Plan(dir, false, setting).Scenes.Count;

                Assert.True(now >= before,
                            $"{setting} gave {now} scenes after {before}");

                before = now;
            }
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

            // The setting is a position in this folder’s own joins, so with
            // two of them 60 breaks the weaker and keeps the stronger.
            var plan = SceneSorter.Plan(dir, recursive: false, 60);

            var proposed = plan.Scenes.SelectMany(s => s.Photos).Select(p => p.NewName).ToList();

            Assert.Equal(new[] { "set-01_001.png", "set-01_002.png", "set-02_001.png" },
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

            // 100 breaks every join there is, which with two pictures is
            // the only way to get two scenes out of them.
            var plan = SceneSorter.Plan(dir, recursive: false, 100);
            Assert.Equal(2, plan.Scenes.Count);

            plan.Scenes[1].IsChecked = false;

            var result = SceneSorter.Apply(plan);

            Assert.Equal(1, result.Renamed);
            Assert.Empty(result.Failures);
            Assert.True(File.Exists(Path.Combine(dir, "set-01_001.png")));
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

            var plan = SceneSorter.Plan(dir, false, 60, intoFolders: true);
            var result = SceneSorter.Apply(plan);

            Assert.Equal(3, result.Renamed);
            Assert.Empty(result.Failures);

            Assert.True(File.Exists(Path.Combine(dir, "Set 01", "set-01_001.png")));
            Assert.True(File.Exists(Path.Combine(dir, "Set 01", "set-01_002.png")));
            Assert.True(File.Exists(Path.Combine(dir, "Set 02", "set-02_001.png")));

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
            Assert.Equal("set-01_001.png", photos[0].NewName);
            Assert.Equal("aaa.png", photos[1].Name);
            Assert.Equal("set-01_002.png", photos[1].NewName);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// One picture out of step costs at most one break, not two.
    /// </summary>
    /// <remarks>
    /// Measured against its neighbour, an odd frame is unlike the picture
    /// before it and the picture after it is unlike the odd frame — two
    /// weak joins, and the run broken twice around a single blink.
    /// Measured against the average of the last several, the odd frame
    /// barely shifts the reference, so the picture after it is still with
    /// the run and only the one join is weak.
    /// </remarks>
    [Fact]
    public void A_single_odd_picture_costs_one_break_rather_than_two()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "a2.png", 44, corner: true);
            WritePng(dir, "odd.png", 200);
            WritePng(dir, "a3.png", 48, corner: true);

            // Spelled out, because the odd one has to sit in the middle for
            // this to be the case under test. Four files written this fast
            // share a timestamp, and the sort then falls back to the name,
            // which would put "odd" last.
            var at = new DateTime(2026, 4, 17, 8, 0, 0);

            foreach (var (name, minute) in new[]
                     { ("a1.png", 0), ("a2.png", 1), ("odd.png", 2), ("a3.png", 3) })
                File.SetLastWriteTime(Path.Combine(dir, name), at.AddMinutes(minute));

            // Tight enough to break on the odd frame: it costs one break,
            // leaving two scenes rather than three.
            var tight = SceneSorter.Plan(dir, false, 90);
            Assert.Equal(2, tight.Scenes.Count);

            // And loose enough not to mind it at all.
            var loose = SceneSorter.Plan(dir, false, 20);
            Assert.Single(loose.Scenes);
            Assert.Equal(4, loose.Scenes[0].Photos.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>
    /// The correction the preview offers: two scenes made one, and the
    /// names rebuilt to match.
    /// </summary>
    [Fact]
    public void Scenes_can_be_merged_by_hand_and_everything_is_renumbered()
    {
        var dir = Scratch();
        try
        {
            // Two in the middle, not one: a lone picture between two alike
            // ones is a stray and is absorbed, which is the point of the
            // rule and not what this test is about.
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "b1.png", 200);
            WritePng(dir, "b2.png", 205);
            WritePng(dir, "c1.png", 120, corner: true);

            var plan = SceneSorter.Plan(dir, false, 95);
            Assert.True(plan.Scenes.Count >= 2);

            // The second scene's pictures join the first, as a drag does.
            var first = plan.Scenes[0];
            var second = plan.Scenes[1];
            var moved = second.Photos.Count;

            foreach (var photo in second.Photos.ToList()) first.Photos.Add(photo);
            second.Photos.Clear();
            plan.Scenes.Remove(second);

            SceneSorter.Renumber(plan);

            Assert.Equal(1, plan.Scenes[0].Number);
            Assert.Equal(1 + moved, plan.Scenes[0].Photos.Count);

            // Names follow the scene they are now in, numbered in order.
            Assert.Equal("set-01_001.png", plan.Scenes[0].Photos[0].NewName);
            Assert.Equal("set-01_002.png", plan.Scenes[0].Photos[1].NewName);

            // And the ones after it close the gap.
            for (var i = 0; i < plan.Scenes.Count; i++)
                Assert.Equal(i + 1, plan.Scenes[i].Number);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_scene_emptied_by_moving_its_last_picture_away_disappears()
    {
        var dir = Scratch();
        try
        {
            WritePng(dir, "a1.png", 40, corner: true);
            WritePng(dir, "b1.png", 200);

            var plan = SceneSorter.Plan(dir, false, 100);
            Assert.Equal(2, plan.Scenes.Count);

            var lone = plan.Scenes[1].Photos[0];
            plan.Scenes[1].Photos.Remove(lone);
            plan.Scenes[0].Photos.Add(lone);

            SceneSorter.Renumber(plan);

            Assert.Single(plan.Scenes);
            Assert.Equal(2, plan.Scenes[0].Photos.Count);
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
