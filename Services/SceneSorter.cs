using System.IO;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

/// <summary>One picture in a scene, and what it would be renamed to.</summary>
public sealed class ScenePhoto
{
    public ScenePhoto(string path, string newName, string shown)
    {
        Path = path;
        NewName = newName;
        Shown = shown;
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>The name it would take, extension included.</summary>
    public string NewName { get; set; }

    /// <summary>
    /// Where it would end up, as the preview puts it — the name on its own,
    /// or the scene's folder and the name when the scenes are being split up.
    /// </summary>
    public string Shown { get; }
}

/// <summary>A run of pictures the sorter judged to be one scene.</summary>
public sealed class Scene
{
    public Scene(int number, IReadOnlyList<ScenePhoto> photos)
    {
        Number = number;
        Photos = photos;
    }

    /// <summary>Its place in the folder, from 1.</summary>
    public int Number { get; }

    public IReadOnlyList<ScenePhoto> Photos { get; }

    /// <summary>Whether this scene is included in the rename.</summary>
    public bool IsChecked { get; set; } = true;

    /// <summary>The folder it would be put in, when that was asked for.</summary>
    public string FolderName => $"Scene {Number:00}";

    public string Heading => $"Scene {Number:00}  ·  {Photos.Count} picture(s)";
}

/// <summary>What sorting a folder would do, worked out before anything moves.</summary>
public sealed class ScenePlan
{
    public ScenePlan(string folder, IReadOnlyList<Scene> scenes, int skipped, bool intoFolders)
    {
        Folder = folder;
        Scenes = scenes;
        Skipped = skipped;
        IntoFolders = intoFolders;
    }

    public string Folder { get; }
    public IReadOnlyList<Scene> Scenes { get; }

    /// <summary>Pictures that could not be read, and so were left alone.</summary>
    public int Skipped { get; }

    /// <summary>
    /// Whether each scene is moved into a folder of its own, inside the one
    /// that was picked.
    /// </summary>
    public bool IntoFolders { get; }
}

/// <summary>What the rename actually did.</summary>
public sealed record SceneResult(int Renamed, IReadOnlyList<string> Failures);

/// <summary>
/// Gathers a folder's pictures into scenes and renames them so that sorting
/// by name puts each scene together, in order.
/// </summary>
/// <remarks>
/// <para>
/// A scene here is a judgement, not a fact. Each picture is reduced to an
/// 8 × 8 grid of grey levels and turned into a 64-bit fingerprint, and two
/// pictures are called the same scene when enough of those bits agree. That
/// keys on the broad arrangement of light and dark — which is why it holds a
/// burst of one subject together, and also why two unrelated photos that are
/// both dark with a bright middle can land in one scene. Nothing is renamed
/// without the grouping being shown first.
/// </para>
/// <para>
/// Pictures are put in the order they were taken first, and each one is then
/// measured against the one before it rather than against every other
/// picture. A scene is a run in time, so the order has to be the true one:
/// read in filename order, a picture renamed or re-copied at some point
/// lands in the middle of a scene it was never part of.
/// </para>
/// <para>
/// The order comes from the picture's own EXIF capture time, falling back to
/// the file's time on disk and then to its name. That is also what makes the
/// numbering worth doing — <c>scene-01_003</c> means the third shot of that
/// scene, not the third filename that happened to sort there.
/// </para>
/// </remarks>
public static class SceneSorter
{
    /// <summary>How alike two pictures must be, as a percentage of matching bits.</summary>
    public const int DefaultSensitivity = 82;

    /// <summary>
    /// What would be renamed to what. Nothing is touched.
    /// </summary>
    /// <param name="sensitivity">
    /// Higher splits more readily; lower gathers more into one scene.
    /// </param>
    public static ScenePlan Plan(string folder, bool recursive, int sensitivity,
                                 bool intoFolders = false,
                                 IProgress<(int Done, int Total)>? progress = null,
                                 CancellationToken ct = default)
    {
        var files = Pictures(folder, recursive, ct);
        var probed = new List<(string Path, ulong Print, DateTime When)>();
        var skipped = 0;

        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var probe = ImageConversionService.Probe(files[i]);

                // The shutter time when the picture carries one, the file's
                // own stamp when it does not. A screenshot or an export has
                // no EXIF, and its time on disk is the best there is.
                probed.Add((files[i],
                            DuplicateScanner.AverageHash(probe.Grey),
                            probe.TakenAt ?? File.GetLastWriteTime(files[i])));
            }
            catch (Exception ex)
            {
                // One unreadable picture is left where it is rather than
                // ending the run: a folder of photos often holds a stray.
                Diagnostics.Swallowed("SceneSort.Read", ex);
                skipped++;
            }

            progress?.Report((i + 1, files.Count));
        }

        // In the order they were taken. The name breaks a tie, which is the
        // ordinary case for a burst: several shots inside one second.
        var prints = probed
            .OrderBy(p => p.When)
            .ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase)
            .Select(p => (p.Path, p.Print))
            .ToList();

        var scenes = new List<Scene>();
        var current = new List<string>();
        ulong previous = 0;

        foreach (var (path, print) in prints)
        {
            // Against the one before it, which is what makes a scene a run:
            // light drifts through a sequence, and comparing every shot with
            // the first would break a scene in the middle of a slow pan.
            if (current.Count > 0 && Alike(previous, print) < sensitivity)
            {
                scenes.Add(Build(scenes.Count + 1, current, intoFolders));
                current = new List<string>();
            }

            current.Add(path);
            previous = print;
        }

        if (current.Count > 0) scenes.Add(Build(scenes.Count + 1, current, intoFolders));

        return new ScenePlan(folder, scenes, skipped, intoFolders);
    }

    /// <summary>Carries out a plan, skipping the scenes that were unticked.</summary>
    /// <remarks>
    /// Through a temporary name each time. A rename straight to the target
    /// can collide with a file that has not been renamed yet — the second
    /// run over a folder proposes names the folder already holds — and the
    /// collision would be a lost picture.
    /// </remarks>
    public static SceneResult Apply(ScenePlan plan,
                                    IProgress<(int Done, string Name)>? progress = null,
                                    CancellationToken ct = default)
    {
        var wanted = plan.Scenes
                         .Where(s => s.IsChecked)
                         .SelectMany(s => s.Photos.Select(p => (Scene: s, Photo: p)))
                         .ToList();

        var staged = new List<(string Temporary, string Target)>();
        var failures = new List<string>();
        var done = 0;

        foreach (var (scene, photo) in wanted)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var dir = Path.GetDirectoryName(photo.Path) ?? plan.Folder;

                var target = plan.IntoFolders
                    ? Path.Combine(plan.Folder, scene.FolderName)
                    : dir;

                if (plan.IntoFolders) Directory.CreateDirectory(target);

                // Staged beside the picture rather than in the destination:
                // a move across to another drive is a copy, and doing that
                // twice for one picture is twice the work and twice the time
                // a half-finished run can be interrupted in.
                var temporary = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".sorting");

                File.Move(photo.Path, temporary);
                staged.Add((temporary, Path.Combine(target, photo.NewName)));
            }
            catch (Exception ex)
            {
                failures.Add($"{photo.Name} — {ex.Message}");
            }

            progress?.Report((++done, photo.Name));
        }

        var renamed = 0;

        foreach (var (temporary, target) in staged)
        {
            try
            {
                File.Move(temporary, Free(target));
                renamed++;
            }
            catch (Exception ex)
            {
                failures.Add($"{Path.GetFileName(target)} — {ex.Message}");
            }
        }

        return new SceneResult(renamed, failures);
    }

    private static Scene Build(int number, IReadOnlyList<string> paths, bool intoFolders)
    {
        var photos = new List<ScenePhoto>();

        for (var i = 0; i < paths.Count; i++)
        {
            var name = $"scene-{number:00}_{i + 1:000}{Path.GetExtension(paths[i])}";

            photos.Add(new ScenePhoto(
                paths[i],
                name,
                intoFolders ? Path.Combine($"Scene {number:00}", name) : name));
        }

        return new Scene(number, photos);
    }

    /// <summary>How alike two fingerprints are, as a percentage of matching bits.</summary>
    private static int Alike(ulong a, ulong b) =>
        (int)Math.Round((64 - System.Numerics.BitOperations.PopCount(a ^ b)) * 100.0 / 64);

    /// <summary>
    /// The folder's pictures in name order, which is the order a camera
    /// wrote them in.
    /// </summary>
    private static IReadOnlyList<string> Pictures(string folder, bool recursive, CancellationToken ct)
    {
        var found = new List<string>();
        if (!Directory.Exists(folder)) return found;

        var pending = new Stack<string>();
        pending.Push(folder);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                    if (FileCategories.Of(file) == FileCategory.Images) found.Add(file);

                if (recursive)
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                        pending.Push(sub);
            }
            catch (Exception ex)
            {
                Diagnostics.Swallowed("SceneSort.Walk", ex);
            }
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    /// <summary><paramref name="path"/>, or the next numbered name that is free.</summary>
    private static string Free(string path)
    {
        if (!File.Exists(path)) return path;

        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        for (var i = 2; i < 100000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){extension}");
            if (!File.Exists(candidate)) return candidate;
        }

        return path;
    }
}
