using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Reshaping the preview by hand: scenes dragged together, pictures dragged
/// from one scene to another.
/// </summary>
/// <remarks>
/// The grouping is a guess, and a guess needs correcting. Rather than add
/// more knobs to tune it with, the answer it produced can be edited
/// directly — drop one scene on another to make them one, drop a picture on
/// a scene to move it there.
///
/// Everything happens to the plan the preview is showing, and the plan is
/// what Rename carries out. So the correction is the thing that runs; there
/// is no second grouping pass to undo it.
/// </remarks>
public partial class SortImagesDialog
{
    /// <summary>Where the pointer went down, to tell a drag from a click.</summary>
    private Point _pressedAt;

    /// <summary>What the press landed on, picked up only once it moves.</summary>
    private object? _pressedOn;

    private void Row_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(this);
        _pressedOn = (sender as FrameworkElement)?.DataContext;
    }

    /// <summary>
    /// Starts the drag once the pointer has moved far enough to mean it.
    /// </summary>
    /// <remarks>
    /// The system's own minimum drag distance, so a click that wobbles by a
    /// pixel still ticks the checkbox it landed on rather than picking the
    /// scene up.
    /// </remarks>
    private void Row_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressedOn is null) return;

        var now = e.GetPosition(this);

        if (Math.Abs(now.X - _pressedAt.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(now.Y - _pressedAt.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var dragged = _pressedOn;
        _pressedOn = null;

        DragDrop.DoDragDrop((DependencyObject)sender,
                            new DataObject(DataFormat, dragged), DragDropEffects.Move);
    }

    private void Row_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => _pressedOn = null;

    /// <summary>Our own format, so nothing dragged in from outside is taken.</summary>
    private const string DataFormat = "MpcHcVideoEditor.Scene";

    private void Scene_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = Dropped(sender, e.Data, pretend: true) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Scene_Drop(object sender, DragEventArgs e)
    {
        Dropped(sender, e.Data, pretend: false);
        e.Handled = true;
    }

    /// <summary>
    /// Works out whether the drop makes sense, and does it unless only
    /// asked whether it could.
    /// </summary>
    /// <remarks>
    /// One method for both so the pointer never promises a drop that would
    /// then do nothing.
    /// </remarks>
    private bool Dropped(object sender, IDataObject data, bool pretend)
    {
        if (Plan is not { } plan) return false;
        if (!data.GetDataPresent(DataFormat)) return false;

        // A drop on a picture means the scene that picture is in, which is
        // what somebody aiming at a list of pictures is pointing at.
        var target = (sender as FrameworkElement)?.DataContext switch
        {
            Scene scene => scene,
            ScenePhoto photo => SceneSorter.Holding(plan, photo),
            _ => null
        };

        if (target is null) return false;

        switch (data.GetData(DataFormat))
        {
            case Scene source when !ReferenceEquals(source, target):
            {
                if (pretend) return true;

                // Into the target in the order they were taken, which is the
                // order both lists are already in.
                foreach (var photo in source.Photos.ToList()) target.Photos.Add(photo);

                source.Photos.Clear();
                plan.Scenes.Remove(source);

                target.IsYours = true;
                target.IsChecked = true;
                break;
            }

            case ScenePhoto photo:
            {
                var home = plan.Scenes.FirstOrDefault(s => s.Photos.Contains(photo));

                // A picture dropped on the scene it already lives in is not
                // a move, and a scene that would be emptied by its own last
                // picture is handled by the renumber below.
                if (home is null || ReferenceEquals(home, target)) return false;
                if (pretend) return true;

                home.Photos.Remove(photo);
                target.Photos.Add(photo);

                target.IsYours = true;
                target.IsChecked = true;
                break;
            }

            default:
                return false;
        }

        SceneSorter.Renumber(plan);
        ShowRows();
        OkButton.IsEnabled = plan.Scenes.Count > 0;

        return true;
    }

    /// <summary>
    /// Breaks a scene in two at this picture, which becomes the first of the
    /// new one.
    /// </summary>
    /// <remarks>
    /// One threshold cannot put every boundary in the right place — it is
    /// one number against a whole folder — so the boundary itself is
    /// movable. With this and "Join to the scene above", a split that
    /// landed eighteen pictures out is two clicks to fix rather than
    /// eighteen drags.
    /// </remarks>
    private void SplitHere_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is not { } plan) return;
        if ((sender as FrameworkElement)?.DataContext is not ScenePhoto photo) return;

        var home = SceneSorter.Holding(plan, photo);
        if (home is null) return;

        var at = home.Photos.IndexOf(photo);

        // Already the first of its scene: there is nothing above it here to
        // break away from.
        if (at <= 0) return;

        var moving = home.Photos.Skip(at).ToList();
        foreach (var moved in moving) home.Photos.Remove(moved);

        var fresh = new Scene(home.Number + 1, moving, 0) { IsYours = true };
        plan.Scenes.Insert(plan.Scenes.IndexOf(home) + 1, fresh);

        home.IsYours = true;

        SceneSorter.Renumber(plan);
        ShowRows();
    }

    /// <summary>
    /// Carries out one scene on its own, leaving the rest of the preview
    /// standing.
    /// </summary>
    /// <remarks>
    /// A folder of scenes is rarely all right at once — the first few are
    /// usually obvious and the rest want work. Running the obvious ones as
    /// they are settled means the preview shrinks to what is still in
    /// question, rather than everything waiting on the last decision.
    ///
    /// The scenes left behind keep their numbers. Renumbering would have
    /// the next scene write names the one just finished already took.
    /// </remarks>
    private async void RunScene_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is not { } plan) return;
        if ((sender as FrameworkElement)?.DataContext is not Scene scene) return;
        if (scene.Photos.Count == 0 || scene.IsDone) return;

        var one = SceneSorter.Only(plan, scene);
        var what = scene.Heading;

        SceneResult result;

        try
        {
            result = await Task.Run(() => SceneSorter.Apply(one));
        }
        catch (Exception ex)
        {
            Helpers.Diagnostics.Swallowed("SortImages.RunScene", ex);
            Helpers.Toast.Show(this, "That set could not be done.");
            return;
        }

        if (result.Failures.Count > 0)
        {
            MessageBox.Show(this,
                "These could not be renamed:" + Environment.NewLine + Environment.NewLine
                + string.Join(Environment.NewLine, result.Failures.Take(10)),
                "Sort images", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // Marked rather than removed, so the preview still shows the whole
        // folder and which of it is settled. Unticked as well, so pressing
        // Rename afterwards does not try it a second time under names it
        // has already taken.
        scene.IsDone = true;
        scene.IsChecked = false;

        OkButton.IsEnabled = plan.Scenes.Any(s => s.IsChecked);

        Helpers.Toast.Show(this, $"{what} — {result.Renamed} picture(s) done.");
    }

    /// <summary>Folds a scene into the one before it.</summary>
    private void JoinUp_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is not { } plan) return;
        if ((sender as FrameworkElement)?.DataContext is not Scene scene) return;

        var at = plan.Scenes.IndexOf(scene);
        if (at <= 0) return;

        var above = plan.Scenes[at - 1];

        foreach (var photo in scene.Photos.ToList()) above.Photos.Add(photo);

        scene.Photos.Clear();
        plan.Scenes.Remove(scene);

        above.IsYours = true;
        above.IsChecked = true;

        SceneSorter.Renumber(plan);
        ShowRows();
    }

    /// <summary>
    /// Marks the scene the pointer is over, so a drop has somewhere visible
    /// to land.
    /// </summary>
    private void Scene_DragEnter(object sender, DragEventArgs e)
    {
        if (sender is Border border && Dropped(sender, e.Data, pretend: true))
            border.BorderBrush = (Brush?)TryFindResource("Accent") ?? Brushes.Gray;
    }

    private void Scene_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border border) border.BorderBrush = Brushes.Transparent;
    }
}
