using System.IO;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

/// <summary>One file and the folder it would be moved into.</summary>
public sealed record OrganizeMove(string Path, FileCategory Category)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>What organizing a folder would do, worked out before anything moves.</summary>
public sealed class OrganizePlan
{
    public OrganizePlan(string folder, IReadOnlyList<OrganizeMove> moves)
    {
        Folder = folder;
        Moves = moves;
    }

    public string Folder { get; }
    public IReadOnlyList<OrganizeMove> Moves { get; }

    /// <summary>How many files land in each folder, in the usual order.</summary>
    /// <remarks>
    /// Counted per destination folder rather than per category, because two
    /// categories share the Applications folder and the preview promises one
    /// row per folder that will be made.
    /// </remarks>
    public IReadOnlyList<(string Folder, int Count)> Totals =>
        FileCategories.All
                      .Select(FileCategories.FolderName)
                      .Distinct(StringComparer.OrdinalIgnoreCase)
                      .Select(name => (name,
                                       Moves.Count(m => string.Equals(
                                           FileCategories.FolderName(m.Category), name,
                                           StringComparison.OrdinalIgnoreCase))))
                      .Where(pair => pair.Item2 > 0)
                      .ToList();
}

/// <summary>What organizing a folder actually did.</summary>
public sealed record OrganizeResult(int Moved, IReadOnlyList<string> Failures);

/// <summary>
/// Sorts a folder's files into one folder per kind: Images, Videos, Audio,
/// Documents, Applications, Archives, Other.
/// </summary>
/// <remarks>
/// <para>
/// Planned first and applied second, always. Moving files is the kind of
/// thing somebody wants to see before it happens, and a count per
/// destination is the whole of what there is to check.
/// </para>
/// <para>
/// Files are moved, not copied, and nothing is ever overwritten — a name
/// already taken in the destination gets a number, the way every other
/// output in this program does.
/// </para>
/// </remarks>
public static class FileOrganizer
{
    /// <summary>
    /// What would move where. Nothing is touched.
    /// </summary>
    /// <param name="recursive">
    /// Whether files in subfolders are gathered up too. The category folders
    /// themselves are always skipped, so organizing twice is not a game of
    /// moving Images into Images.
    /// </param>
    public static OrganizePlan Plan(string folder, bool recursive,
                                    CancellationToken ct = default)
    {
        var moves = new List<OrganizeMove>();

        if (!Directory.Exists(folder)) return new OrganizePlan(folder, moves);

        var destinations = FileCategories.All
                                         .Select(c => Path.Combine(folder, FileCategories.FolderName(c)))
                                         .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var pending = new Stack<string>();
        pending.Push(folder);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                    moves.Add(new OrganizeMove(file, FileCategories.Of(file)));

                if (!recursive && !PathsEqual(dir, folder)) continue;

                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    // A category folder is where this writes, so walking into
                    // it would propose moving a file onto itself.
                    if (destinations.Contains(sub.TrimEnd(Path.DirectorySeparatorChar))) continue;
                    if (recursive) pending.Push(sub);
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Swallowed("Organize.Walk", ex);
            }
        }

        // Already in the right place: a file directly inside its own category
        // folder has nowhere to go.
        moves.RemoveAll(m => PathsEqual(Path.GetDirectoryName(m.Path) ?? "",
                                        Path.Combine(folder, FileCategories.FolderName(m.Category))));

        moves.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        return new OrganizePlan(folder, moves);
    }

    /// <summary>Carries out a plan, reporting progress per file.</summary>
    public static OrganizeResult Apply(OrganizePlan plan,
                                       IProgress<(int Done, string Name)>? progress = null,
                                       CancellationToken ct = default)
    {
        var moved = 0;
        var failures = new List<string>();

        foreach (var move in plan.Moves)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var target = Path.Combine(plan.Folder, FileCategories.FolderName(move.Category));
                Directory.CreateDirectory(target);

                File.Move(move.Path, Free(Path.Combine(target, move.Name)));
                moved++;
            }
            catch (Exception ex)
            {
                failures.Add($"{move.Name} — {ex.Message}");
            }

            progress?.Report((moved + failures.Count, move.Name));
        }

        return new OrganizeResult(moved, failures);
    }

    /// <summary>
    /// <paramref name="path"/>, or the next numbered name that is free.
    /// </summary>
    /// <remarks>
    /// Two files of the same name from different subfolders are the ordinary
    /// case here, not the exception — a folder of camera output has several
    /// IMG_0001.jpg. Overwriting would silently lose one of them.
    /// </remarks>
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

    private static bool PathsEqual(string a, string b) =>
        string.Equals(a.TrimEnd(Path.DirectorySeparatorChar),
                      b.TrimEnd(Path.DirectorySeparatorChar),
                      StringComparison.OrdinalIgnoreCase);
}
