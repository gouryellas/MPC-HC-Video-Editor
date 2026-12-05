using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Asked before a folder of pictures is renamed into scenes: which folder,
/// how alike counts as one scene, and what that would do.
/// </summary>
/// <remarks>
/// The grouping is shown rather than described, and each scene can be
/// unticked. A scene is a judgement made from how a picture looks at 8 × 8,
/// so it is right often and not always — which makes agreeing to it, scene by
/// scene, the point of this window.
/// </remarks>
public partial class SortImagesDialog : Window
{
    /// <summary>The plan the user agreed to, read by the caller on OK.</summary>
    public ScenePlan? Plan { get; private set; }

    /// <summary>The sensitivity used, so the next run opens on it.</summary>
    public double ChosenSensitivity => Sensitivity.Value;

    public SortImagesDialog(double sensitivity, string? startIn = null)
    {
        InitializeComponent();

        Sensitivity.Value = sensitivity;

        if (!string.IsNullOrWhiteSpace(startIn) && Directory.Exists(startIn))
            SetFolder(startIn!);
    }

    private string? _folder;

    private void SetFolder(string folder)
    {
        _folder = folder;
        FolderText.Text = folder;
        Preview();
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Folder of pictures" };
        if (!string.IsNullOrWhiteSpace(_folder)) dlg.InitialDirectory = _folder;
        if (dlg.ShowDialog(this) != true) return;

        SetFolder(dlg.FolderName);
    }

    private void Options_Changed(object sender, RoutedEventArgs e) => Preview();

    /// <summary>
    /// Folders and one straight sequence are two different answers to the
    /// same question, so each turns the other off.
    /// </summary>
    private void Folders_Changed(object sender, RoutedEventArgs e)
    {
        if (IntoFoldersCheck.IsChecked == true) SequentialCheck.IsChecked = false;
        Preview();
    }

    /// <inheritdoc cref="Folders_Changed"/>
    private void Sequential_Changed(object sender, RoutedEventArgs e)
    {
        if (SequentialCheck.IsChecked == true) IntoFoldersCheck.IsChecked = false;
        Preview();
    }

    /// <summary>Whether the thumb is being dragged right now.</summary>
    private bool _draggingSlider;

    private void Sensitivity_DragStarted(object sender, RoutedEventArgs e)
        => _draggingSlider = true;

    /// <summary>
    /// How many pictures every boundary is moved by.
    /// </summary>
    /// <remarks>
    /// The setting decides where the scene changes roughly are; this says
    /// how far out they all were. +23 gives each scene twenty-three more
    /// pictures from the scene below it.
    /// </remarks>
    private int _offset;

    private void OffsetDown_Click(object sender, RoutedEventArgs e) => SetOffset(_offset - 1);

    private void OffsetUp_Click(object sender, RoutedEventArgs e) => SetOffset(_offset + 1);

    /// <summary>Takes a typed offset on Enter, so a big one is one keystroke.</summary>
    private void Offset_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;

        Offset_Settled(sender, e);
        e.Handled = true;
    }

    private void Offset_Settled(object sender, RoutedEventArgs e)
    {
        SetOffset(int.TryParse(OffsetBox.Text, out var typed) ? typed : _offset);
    }

    private void SetOffset(int to)
    {
        if (to == _offset)
        {
            // Still put the box back to the number in force, in case what
            // was typed into it was not one.
            OffsetBox.Text = _offset.ToString();
            return;
        }

        _offset = to;
        OffsetBox.Text = _offset.ToString();

        Preview();
    }

    /// <summary>
    /// On the drag finishing rather than on every value.
    /// </summary>
    /// <remarks>
    /// Each preview decodes every picture in the folder. Running that per
    /// pixel of slider travel would lock the window up for the length of the
    /// drag.
    /// </remarks>
    private void Sensitivity_Settled(object sender, RoutedEventArgs e)
    {
        _draggingSlider = false;
        Preview();
    }

    /// <summary>
    /// Every other way the slider moves: a click on the track, the arrow
    /// keys, the wheel.
    /// </summary>
    /// <remarks>
    /// None of those are a drag, so none of them raise DragCompleted — and
    /// a slider that only reacted to being dragged looked broken to anyone
    /// who clicked it. A drag is skipped here and handled on finishing.
    /// </remarks>
    private void Sensitivity_Changed(object sender,
                                     RoutedPropertyChangedEventArgs<double> e)
    {
        if (_draggingSlider || !IsLoaded) return;

        Preview();
    }

    private async void Preview()
    {
        Plan = null;
        OkButton.IsEnabled = false;

        if (string.IsNullOrWhiteSpace(_folder) || !Directory.Exists(_folder))
        {
            Show("Choose a folder of pictures.");
            return;
        }

        Show("Looking at the pictures…");

        var folder = _folder!;
        var recursive = RecurseCheck.IsChecked == true;
        var sensitivity = Sensitivity.Value;
        var intoFolders = IntoFoldersCheck.IsChecked == true;
        var sequential = SequentialCheck.IsChecked == true;
        var offset = _offset;

        ScenePlan plan;

        try
        {
            // Off the UI thread: a folder of hundreds is a second or two of
            // decoding, and the window should not go white for it.
            plan = await Task.Run(
                () => SceneSorter.Plan(folder, recursive, sensitivity,
                                       intoFolders, offset, sequential));
        }
        catch (Exception ex)
        {
            Show($"Could not read that folder — {ex.Message}");
            return;
        }

        // The folder may have been changed again while that ran.
        if (!string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase)) return;

        if (plan.Scenes.Count == 0)
        {
            Show("No pictures in that folder.");
            return;
        }

        Plan = plan;
        ShowRows();
        EmptyText.Visibility = Visibility.Collapsed;

        // The button says what the press does. With the scenes split up the
        // pictures move as well as being renamed, and moving is the part
        // worth naming.
        OkButton.Content = plan.IntoFolders || plan.Sequential ? "Move" : "Rename";

        OkButton.IsEnabled = true;
    }

    /// <summary>Every row the list shows, headings and pictures together.</summary>
    private readonly ObservableCollection<object> _rows = new();

    /// <summary>
    /// Lays the plan out as one flat list.
    /// </summary>
    /// <remarks>
    /// Flat so the panel can virtualise it. Scenes holding their own lists
    /// of pictures could not: the inner list sits in an unbounded height
    /// and builds every row it is given, which with a set of thousands was
    /// a layout pass long enough for the window to be hidden as hung.
    /// </remarks>
    private void ShowRows()
    {
        _rows.Clear();

        if (Plan is { } plan)
            foreach (var scene in plan.Scenes)
            {
                _rows.Add(scene);

                // A folded scene contributes its heading and nothing else.
                if (!scene.IsExpanded) continue;

                foreach (var photo in scene.Photos) _rows.Add(photo);
            }

        SceneList.ItemsSource = _rows;
        OverallText.Text = Plan?.OverallCertainty ?? "";
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => TickAll(true);

    private void SelectNone_Click(object sender, RoutedEventArgs e) => TickAll(false);

    private void TickAll(bool ticked)
    {
        if (Plan is not { } plan) return;

        foreach (var scene in plan.Scenes) scene.IsChecked = ticked;

        // Nothing ticked is nothing to do, and the button says as much.
        OkButton.IsEnabled = ticked && plan.Scenes.Count > 0;
    }

    private void CollapseAll_Click(object sender, RoutedEventArgs e) => FoldAll(false);

    private void ExpandAll_Click(object sender, RoutedEventArgs e) => FoldAll(true);

    private void FoldAll(bool open)
    {
        if (Plan is not { } plan) return;

        foreach (var scene in plan.Scenes) scene.IsExpanded = open;

        ShowRows();
    }

    /// <summary>Folds one scene shut, or opens it again.</summary>
    private void Fold_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Scene scene) return;

        scene.IsExpanded = !scene.IsExpanded;
        ShowRows();
    }

    private void Show(string message)
    {
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
        _rows.Clear();
        SceneList.ItemsSource = null;
        OverallText.Text = "";
    }

    /// <summary>
    /// Opens the picture with whatever views pictures on this machine.
    /// </summary>
    /// <remarks>
    /// The grouping is a judgement, and the only way to check it is to look
    /// — so the preview has to open the thing it is talking about.
    /// </remarks>
    private void OpenPhoto_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as System.Windows.Controls.Button)?.DataContext is not ScenePhoto photo) return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = photo.Path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Helpers.Diagnostics.Swallowed("SortImages.Open", ex);
            Helpers.Toast.Show(this, "That picture could not be opened.");
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is null) return;

        if (Plan.Scenes.All(s => !s.IsChecked))
        {
            // Said over the preview rather than in place of it: clearing
            // the list to complain about it threw away the work.
            Helpers.Toast.Show(this, "Tick at least one set.");
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
