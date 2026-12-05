using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using MpcHcVideoEditor.Helpers;

namespace MpcHcVideoEditor.Services;

/// <summary>One picture in a scene, and what it would be renamed to.</summary>
public sealed class ScenePhoto : INotifyPropertyChanged
{
    public ScenePhoto(string path) => Path = path;

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>
    /// The icon Windows shows for the picture, for the button that opens it.
    /// </summary>
    public System.Windows.Media.ImageSource? Icon => ShellIcons.For(Path, isFolder: false);

    private string _newName = "";

    /// <summary>The name it would take, extension included.</summary>
    public string NewName
    {
        get => _newName;
        set { _newName = value; Changed(nameof(NewName)); }
    }

    private string _shown = "";

    /// <summary>
    /// Where it would end up, as the preview puts it — the name on its own,
    /// or the scene's folder and the name when the scenes are split up.
    /// </summary>
    public string Shown
    {
        get => _shown;
        set { _shown = value; Changed(nameof(Shown)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A run of pictures the sorter judged to be one scene.</summary>
public sealed class Scene : INotifyPropertyChanged
{
    public Scene(int number, IEnumerable<ScenePhoto> photos, int certainty)
    {
        _number = number;
        _certainty = certainty;
        Photos = new ObservableCollection<ScenePhoto>(photos);

        Photos.CollectionChanged += (_, _) => Changed(nameof(Heading));
    }

    private int _certainty;

    /// <summary>
    /// How likely it is that these really are one scene, as a percentage.
    /// </summary>
    /// <remarks>
    /// Read off the weakest link in the run — the least alike join in it —
    /// because a scene is only as good as the join it was least sure about.
    /// Scaled from the setting upward and capped below certainty: this is a
    /// judgement made from how a picture looks at 8 × 8, and nothing read
    /// that way is ever a fact.
    ///
    /// Zero for a scene of one picture, where there is no join to judge.
    /// </remarks>
    public int Certainty
    {
        get => _certainty;
        set { _certainty = value; Changed(nameof(Certainty)); Changed(nameof(CertaintyShown)); }
    }

    private bool _isYours;

    /// <summary>
    /// Whether the user made this scene themselves, by dragging or splitting.
    /// </summary>
    /// <remarks>
    /// A percentage is this program's guess, and once somebody has said
    /// outright what belongs together the guess is beside the point. Saying
    /// so is more honest than printing a number nobody worked out.
    /// </remarks>
    public bool IsYours
    {
        get => _isYours;
        set { _isYours = value; Changed(nameof(IsYours)); Changed(nameof(CertaintyShown)); }
    }

    private bool _isDone;

    /// <summary>
    /// Whether this scene has already been carried out on its own.
    /// </summary>
    /// <remarks>
    /// Kept in the list rather than taken out of it, so the preview still
    /// shows the whole folder and which parts of it are settled. A done
    /// scene is not run again: its pictures are on disk under their new
    /// names and the rows here name the old ones.
    /// </remarks>
    public bool IsDone
    {
        get => _isDone;
        set
        {
            _isDone = value;
            Changed(nameof(IsDone));
            Changed(nameof(CanRun));
            Changed(nameof(CertaintyShown));
        }
    }

    /// <summary>Whether the run button is there to be pressed.</summary>
    public bool CanRun => !IsDone;

    /// <summary>The figure as the preview puts it, or blank where there is none.</summary>
    public string CertaintyShown =>
        IsDone ? "done"
        : IsYours ? "set by you"
        : Certainty > 0 ? $"{Certainty}% sure"
        : "";

    private int _number;

    /// <summary>Its place in the folder, from 1.</summary>
    public int Number
    {
        get => _number;
        set { _number = value; Changed(nameof(Number)); Changed(nameof(Heading)); Changed(nameof(FolderName)); }
    }

    public ObservableCollection<ScenePhoto> Photos { get; }

    private bool _isChecked = true;

    /// <summary>Whether this scene is included in the rename.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set { _isChecked = value; Changed(nameof(IsChecked)); }
    }

    private bool _isExpanded = true;

    /// <summary>
    /// Whether the preview lists this scene's pictures or just its heading.
    /// </summary>
    /// <remarks>
    /// A scene can hold thousands, and a folder's worth of them is a long
    /// way to scroll past to reach the next heading. Folding one shut
    /// changes nothing about what will happen to it.
    /// </remarks>
    public bool IsExpanded
    {
        get => _isExpanded;
        set { _isExpanded = value; Changed(nameof(IsExpanded)); Changed(nameof(FoldGlyph)); }
    }

    /// <summary>The mark on the fold button: open downward, shut rightward.</summary>
    public string FoldGlyph => IsExpanded ? "▾" : "▸";

    /// <summary>Whether this scene's pictures are also moved into a folder.</summary>
    public bool MovesToFolder { get; init; }

    /// <summary>What running this one scene would do, as the menu says it.</summary>
    public string RunLabel =>
        MovesToFolder ? "Move this set now" : "Rename this set now";

    /// <summary>The folder it would be put in, when that was asked for.</summary>
    public string FolderName => $"Set {Number:00}";

    public string Heading => $"Set {Number:00}  ·  {Photos.Count} picture(s)";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>What sorting a folder would do, worked out before anything moves.</summary>
public sealed class ScenePlan
{
    public ScenePlan(string folder, IEnumerable<Scene> scenes, int skipped, bool intoFolders)
    {
        Folder = folder;
        Scenes = new ObservableCollection<Scene>(scenes);
        Skipped = skipped;
        IntoFolders = intoFolders;
    }

    public string Folder { get; }

    /// <summary>
    /// The scenes, which the preview can reshape: scenes dragged together,
    /// pictures dragged from one to another, boundaries split and joined.
    /// </summary>
    public ObservableCollection<Scene> Scenes { get; }

    /// <summary>Pictures that could not be read, and so were left alone.</summary>
    public int Skipped { get; }

    /// <summary>
    /// How many joins the folder has, which is how many distinct groupings
    /// the setting can produce.
    /// </summary>
    public int JoinCount { get; init; }

    /// <summary>One join's worth of the setting, as a percentage.</summary>
    public double Step => JoinCount > 0 ? 100.0 / JoinCount : 1;

    /// <summary>
    /// Whether each scene is moved into a folder of its own, inside the one
    /// that was picked.
    /// </summary>
    public bool IntoFolders { get; }

    /// <summary>
    /// Whether every picture is numbered as one run, in list order, into the
    /// folder that was picked.
    /// </summary>
    /// <remarks>
    /// The scenes still decide the order — working that out is what this
    /// window is for — but the names stop mentioning them. What comes out is
    /// a folder of 0001, 0002, 0003 in the order the preview showed, which
    /// is what anything reading a sequence of pictures wants.
    /// </remarks>
    public bool Sequential { get; init; }

    /// <summary>
    /// How sure the whole grouping is, as one figure, with the scene count
    /// leading.
    /// </summary>
    /// <remarks>
    /// Weighted by how many pictures each scene covers, so one doubtful pair
    /// does not speak for a folder of certain ones. Scenes of a single
    /// picture are left out: they carry no join to be sure or unsure about.
    /// </remarks>
    public string OverallCertainty
    {
        get
        {
            var judged = Scenes.Where(s => s.Certainty > 0).ToList();
            if (judged.Count == 0) return $"{Scenes.Count:N0} sets";

            var pictures = judged.Sum(s => s.Photos.Count);
            var weighted = judged.Sum(s => (long)s.Certainty * s.Photos.Count);

            // The count leads, because it is what somebody adjusting the
            // setting is actually watching.
            return $"{Scenes.Count:N0} sets  ·  {weighted / pictures}% sure overall";
        }
    }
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
/// 8 × 8 grid of grey levels, and two pictures are called the same scene when
/// those grids correlate closely enough — when the light and dark of one
/// tracks the light and dark of the other. That reads the broad arrangement
/// of a picture and ignores its exposure and contrast, which is why it holds
/// a run of one subject together through changing light, and also why two
/// unrelated photos of a similar shape can land in one scene. Nothing is
/// renamed without the grouping being shown first, and it can be corrected by
/// hand.
/// </para>
/// <para>
/// Pictures are put in the order they were taken first, and each one is then
/// measured against the few before it. A scene is a run in time, so the order
/// has to be the true one: read in filename order, a picture renamed or
/// re-copied at some point lands in the middle of a scene it was never part
/// of.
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
    /// <summary>
    /// Where to cut, as a position in this folder's own joins rather than an
    /// absolute likeness.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 0 keeps every join and makes one scene; 100 breaks every join and
    /// makes one scene per picture. In between it is a percentile: 30 breaks
    /// the weakest thirty percent of the joins in this folder.
    /// </para>
    /// <para>
    /// An absolute likeness was tried first and does not work. The joins in a
    /// real folder cluster tightly — most of them within a percent or two of
    /// each other — so a threshold anywhere near that cluster crossed
    /// hundreds of them at once and the grouping leapt from scenes of seventy
    /// to scenes of two hundred with nothing usable between. Read as a
    /// position in the folder's own sorted joins, every step of the setting
    /// moves the boundary by a predictable handful.
    /// </para>
    /// </remarks>
    public const double DefaultSensitivity = 35;

    /// <summary>The loosest and tightest the slider offers.</summary>
    public const double LoosestSensitivity = 0;
    public const double TightestSensitivity = 100;

    /// <summary>
    /// What would be renamed to what. Nothing is touched.
    /// </summary>
    /// <param name="sensitivity">
    /// Higher splits more readily; lower gathers more into one scene.
    /// </param>
    /// <param name="offset">
    /// How many pictures to move every boundary by. Positive hands pictures
    /// up to the scene above, negative hands them down.
    /// </param>
    /// <param name="sequential">
    /// Number every picture as one run rather than per scene.
    /// </param>
    public static ScenePlan Plan(string folder, bool recursive, double sensitivity,
                                 bool intoFolders = false, int offset = 0,
                                 bool sequential = false,
                                 IProgress<(int Done, int Total)>? progress = null,
                                 CancellationToken ct = default)
    {
        var files = Pictures(folder, recursive, ct);
        var probed = new List<(string Path, byte[] Print, DateTime When)>();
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
                            probe.Grey,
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

        if (prints.Count == 0)
            return new ScenePlan(folder, Array.Empty<Scene>(), skipped, intoFolders);

        // Measured once, and then only read. The walk used to take its own
        // measurements against a reference that restarted at every break,
        // which meant the thing being ranked and the thing being cut were not
        // the same numbers: the far left of the setting left the folder in
        // two thousand scenes rather than one, and a step to the right could
        // produce fewer breaks than the step before it. Reading one fixed
        // list makes the setting monotone — right always means more scenes,
        // never fewer — which is what makes fine tuning possible at all.
        var spread = Joins(prints);
        var cut = Cut(spread, sensitivity);

        // Where each scene begins, as a position in the ordered list. Kept as
        // numbers rather than built straight into scenes so the offset below
        // has something simple to move.
        var starts = new List<int> { 0 };

        for (var i = 1; i < prints.Count; i++)
        {
            // Every join below the cut is a break, and nothing else is.
            //
            // There used to be a look-ahead here as well: a break was passed
            // over if the join after it was above the cut. It was meant to
            // forgive one odd frame, and at any real size it forgave nearly
            // everything — a weak join in a long run almost always has a
            // strong one after it — so the scene count sat still across a
            // quarter of the slider's travel. Forgiving an odd frame is the
            // rolling reference's job, which it does by never letting one
            // picture be the thing the next is measured against.
            if (spread[i - 1] < cut) starts.Add(i);
        }

        Shift(starts, offset, prints.Count);

        var scenes = new List<Scene>();

        for (var k = 0; k < starts.Count; k++)
        {
            var from = starts[k];
            var upto = k + 1 < starts.Count ? starts[k + 1] : prints.Count;

            var paths = new List<string>();
            for (var i = from; i < upto; i++) paths.Add(prints[i].Path);

            // The joins inside this scene as it now stands, which is what its
            // certainty is read off — so a scene whose edges were moved by
            // hand reports what it actually holds.
            var joins = new List<double>();
            for (var i = from; i + 1 < upto; i++) joins.Add(spread[i]);

            scenes.Add(Build(k + 1, paths, intoFolders, joins, cut));
        }

        var plan = new ScenePlan(folder, scenes, skipped, intoFolders)
        {
            JoinCount = spread.Length,
            Sequential = sequential
        };

        // Named once the scenes are all known, because sequential numbering
        // runs across the lot and a scene cannot name itself without knowing
        // what came before it.
        Name(plan);

        return plan;
    }

    /// <summary>Carries out a plan, skipping the scenes that were unticked.</summary>
    /// <remarks>
    /// Through a temporary name each time. A rename straight to the target
    /// can collide with a file that has not been renamed yet — the second run
    /// over a folder proposes names the folder already holds — and the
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

                var target = plan.Sequential ? plan.Folder
                    : plan.IntoFolders ? Path.Combine(plan.Folder, scene.FolderName)
                    : dir;

                if (plan.IntoFolders && !plan.Sequential) Directory.CreateDirectory(target);

                // Staged beside the picture rather than in the destination: a
                // move across to another drive is a copy, and doing that twice
                // for one picture is twice the work and twice the time a
                // half-finished run can be interrupted in.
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

    /// <summary>
    /// A plan holding one scene of an existing one, for running that scene on
    /// its own.
    /// </summary>
    /// <remarks>
    /// The scene keeps its number and its pictures keep the names the preview
    /// showed. The scenes left behind keep theirs too — renumbering after a
    /// scene is done would have the next one write names the finished one
    /// already took.
    /// </remarks>
    public static ScenePlan Only(ScenePlan plan, Scene scene) =>
        new(plan.Folder, new[] { scene }, 0, plan.IntoFolders) { Sequential = plan.Sequential };

    /// <summary>The scene holding this picture, or null.</summary>
    public static Scene? Holding(ScenePlan plan, ScenePhoto photo) =>
        plan.Scenes.FirstOrDefault(s => s.Photos.Contains(photo));

    /// <summary>
    /// Puts the scenes back in order and rebuilds every proposed name.
    /// </summary>
    /// <remarks>
    /// Called after the preview is reshaped. A scene's number is its
    /// position, so merging two or moving a picture renumbers everything
    /// after it — and every name carries its scene's number, so the names
    /// have to be made again rather than patched.
    /// </remarks>
    public static void Renumber(ScenePlan plan)
    {
        foreach (var empty in plan.Scenes.Where(s => s.Photos.Count == 0).ToList())
            plan.Scenes.Remove(empty);

        for (var i = 0; i < plan.Scenes.Count; i++) plan.Scenes[i].Number = i + 1;

        Name(plan);
    }

    /// <summary>Gives every picture its proposed name, in list order.</summary>
    private static void Name(ScenePlan plan)
    {
        var total = plan.Scenes.Sum(s => s.Photos.Count);

        // Wide enough that the names sort in the order they were given.
        var width = new string('0', Math.Max(3, total.ToString().Length));
        var run = 0;

        foreach (var scene in plan.Scenes)
        {
            for (var i = 0; i < scene.Photos.Count; i++)
            {
                var photo = scene.Photos[i];
                var extension = Path.GetExtension(photo.Path);

                if (plan.Sequential)
                {
                    var straight = (++run).ToString(width) + extension;

                    photo.NewName = straight;
                    photo.Shown = straight;
                    continue;
                }

                var scened = $"set-{scene.Number:00}_{i + 1:000}{extension}";

                photo.NewName = scened;
                photo.Shown = plan.IntoFolders
                    ? Path.Combine(scene.FolderName, scened)
                    : scened;
            }
        }
    }

    private static Scene Build(int number, IReadOnlyList<string> paths, bool intoFolders,
                               IReadOnlyList<double> joins, double sensitivity) =>
        new(number, paths.Select(p => new ScenePhoto(p)), Certainty(joins, sensitivity))
        {
            MovesToFolder = intoFolders
        };

    /// <summary>
    /// A run's certainty, from its weakest join. See <see cref="Scene.Certainty"/>.
    /// </summary>
    private static int Certainty(IReadOnlyList<double> joins, double sensitivity)
    {
        if (joins.Count == 0) return 0;

        var room = Math.Max(1.0, 100 - sensitivity);
        var stretched = (joins.Min() - sensitivity) * 100.0 / room;

        return Math.Clamp(40 + (int)Math.Round(Math.Max(0, stretched) * 0.55), 1, 95);
    }

    /// <summary>
    /// Moves every boundary by <paramref name="offset"/> pictures.
    /// </summary>
    /// <remarks>
    /// The setting puts the boundaries roughly right and rarely exactly right
    /// — a scene change is a judgement about pictures, and the last few
    /// either side are always arguable. This takes the whole set of
    /// boundaries and walks them along: +23 gives each scene twenty-three
    /// more pictures from the scene below it.
    ///
    /// The first boundary never moves, because there is nothing above the
    /// first scene to give pictures to. Any boundary pushed onto another is
    /// dropped, which merges the scenes it would have separated.
    /// </remarks>
    private static void Shift(List<int> starts, int offset, int total)
    {
        if (offset == 0 || starts.Count < 2) return;

        var moved = new List<int> { 0 };

        for (var k = 1; k < starts.Count; k++)
        {
            var at = starts[k] + offset;

            // Inside the folder, and after the boundary before it.
            if (at <= moved[^1] || at >= total) continue;

            moved.Add(at);
        }

        starts.Clear();
        starts.AddRange(moved);
    }

    /// <summary>
    /// The average of the last few pictures, kept as they go by.
    /// </summary>
    private sealed class Rolling
    {
        private readonly double[] _total;
        private readonly Queue<byte[]> _window = new();
        private readonly byte[] _reference;

        public Rolling(int cells)
        {
            _total = new double[cells];
            _reference = new byte[cells];
        }

        public void Add(byte[] grid)
        {
            for (var c = 0; c < _total.Length; c++) _total[c] += grid[c];
            _window.Enqueue(grid);

            if (_window.Count <= LookBack) return;

            var dropped = _window.Dequeue();
            for (var c = 0; c < _total.Length; c++) _total[c] -= dropped[c];
        }

        /// <summary>What the run looks like, to measure the next one against.</summary>
        public byte[] Reference
        {
            get
            {
                var seen = Math.Max(1, _window.Count);

                for (var c = 0; c < _total.Length; c++)
                    _reference[c] = (byte)Math.Clamp(_total[c] / seen, 0, 255);

                return _reference;
            }
        }
    }

    /// <summary>How many pictures back the running reference looks.</summary>
    /// <remarks>
    /// A picture judged against its one neighbour is judged against an
    /// accident: a single soft frame, a blink, a shot taken into the light,
    /// and the join reads as weak even though the scene plainly carries on.
    /// Those weak joins are scattered all through a real set, which is why no
    /// threshold could put the first boundary at a chosen picture — somewhere
    /// inside the first hundred there was always a join weaker than the real
    /// scene change.
    ///
    /// Against the average of the last several, one bad frame barely moves
    /// the reference and a true change of scene still stands out.
    /// </remarks>
    private const int LookBack = 8;

    /// <summary>
    /// How alike each picture is to the few before it, one score per join.
    /// </summary>
    private static double[] Joins(IReadOnlyList<(string Path, byte[] Print)> prints)
    {
        if (prints.Count < 2) return Array.Empty<double>();

        var scores = new double[prints.Count - 1];
        var look = new Rolling(prints[0].Print.Length);

        look.Add(prints[0].Print);

        for (var i = 1; i < prints.Count; i++)
        {
            scores[i - 1] = Alike(look.Reference, prints[i].Print);
            look.Add(prints[i].Print);
        }

        return scores;
    }

    /// <summary>
    /// The likeness this folder's joins put the setting at.
    /// </summary>
    /// <remarks>
    /// Every join is sorted and the setting read off as a position along that
    /// list. A folder of near identical frames and a folder of wildly
    /// different ones therefore behave the same way under the same setting,
    /// which an absolute number could never manage.
    /// </remarks>
    private static double Cut(double[] joins, double sensitivity)
    {
        if (joins.Length == 0) return 0;

        var scores = (double[])joins.Clone();
        Array.Sort(scores);

        // Nothing broken at all.
        if (sensitivity <= 0) return scores[0];

        // Everything broken, including the strongest join there is.
        if (sensitivity >= 100) return scores[^1] + 1;

        var at = (int)Math.Floor(sensitivity / 100.0 * scores.Length);

        return scores[Math.Clamp(at, 0, scores.Length - 1)];
    }

    /// <summary>
    /// How alike two pictures are, from their grey grids, as a percentage.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The correlation between the two grids: how closely the light and dark
    /// of one tracks the light and dark of the other. 100 is the same
    /// arrangement, 50 is no relationship at all, and below that is an
    /// inverse one — a negative, which for this purpose is just as unalike.
    /// </para>
    /// <para>
    /// This replaced counting matching bits of an average hash, which was far
    /// too brittle. That hash asks only "is this cell brighter than this
    /// picture's own average", so a cell sitting near the average flips on
    /// the smallest change and two frames of one subject disagreed on half
    /// their bits. Correlation reads the whole shape at once and is unmoved
    /// by a change of exposure or contrast, which is most of what differs
    /// between two shots of the same thing.
    /// </para>
    /// <para>
    /// Left as a fraction rather than rounded to whole percent. Two
    /// boundaries a tenth apart are two different groupings, and rounding
    /// threw that away.
    /// </para>
    /// </remarks>
    internal static double Alike(byte[] a, byte[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0;

        double meanA = 0, meanB = 0;

        for (var i = 0; i < a.Length; i++) { meanA += a[i]; meanB += b[i]; }

        meanA /= a.Length;
        meanB /= b.Length;

        double together = 0, spreadA = 0, spreadB = 0;

        for (var i = 0; i < a.Length; i++)
        {
            var da = a[i] - meanA;
            var db = b[i] - meanB;

            together += da * db;
            spreadA += da * da;
            spreadB += db * db;
        }

        // A picture with no variation at all — a blank frame, a wall — has no
        // shape to correlate. Two of them are alike if they are the same
        // brightness; one of them against a picture that does vary has
        // nothing in common with it.
        const double flat = 1e-9;

        if (spreadA <= flat || spreadB <= flat)
        {
            if (spreadA > flat || spreadB > flat) return 0;

            return 100 - Math.Abs(meanA - meanB) / 255.0 * 100;
        }

        var r = together / Math.Sqrt(spreadA * spreadB);

        return Math.Clamp((r + 1) / 2 * 100, 0, 100);
    }

    /// <summary>
    /// The folder's pictures in name order, which is the order a camera wrote
    /// them in.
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
