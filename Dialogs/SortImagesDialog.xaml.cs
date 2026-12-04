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
    public int ChosenSensitivity => (int)Sensitivity.Value;

    public SortImagesDialog(int sensitivity, string? startIn = null)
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
    /// On the drag finishing rather than on every value.
    /// </summary>
    /// <remarks>
    /// Each preview decodes every picture in the folder. Running that per
    /// pixel of slider travel would lock the window up for the length of the
    /// drag.
    /// </remarks>
    private void Sensitivity_Settled(object sender, RoutedEventArgs e) => Preview();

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
        var sensitivity = (int)Sensitivity.Value;
        var intoFolders = IntoFoldersCheck.IsChecked == true;

        ScenePlan plan;

        try
        {
            // Off the UI thread: a folder of hundreds is a second or two of
            // decoding, and the window should not go white for it.
            plan = await Task.Run(() => SceneSorter.Plan(folder, recursive, sensitivity, intoFolders));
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

        SceneList.ItemsSource = plan.Scenes;
        EmptyText.Visibility = Visibility.Collapsed;

        // The button says what the press does. With the scenes split up the
        // pictures move as well as being renamed, and moving is the part
        // worth naming.
        OkButton.Content = plan.IntoFolders ? "Move" : "Rename";

        Plan = plan;
        OkButton.IsEnabled = true;
    }

    private void Show(string message)
    {
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
        SceneList.ItemsSource = null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is null) return;

        if (Plan.Scenes.All(s => !s.IsChecked))
        {
            Show("Tick at least one scene.");
            return;
        }

        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
