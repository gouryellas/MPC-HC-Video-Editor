using System.IO;
using System.Windows;
using Microsoft.Win32;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Asked before a folder is organized: which folder, how deep, and what that
/// would do.
/// </summary>
/// <remarks>
/// The plan is shown rather than described. Moving files is awkward to take
/// back, and a count per destination is the whole of what there is to check
/// before agreeing to it.
/// </remarks>
public partial class OrganizeFilesDialog : Window
{
    /// <summary>The plan the user agreed to, read by the caller on OK.</summary>
    public OrganizePlan? Plan { get; private set; }

    public OrganizeFilesDialog(string? startIn = null)
    {
        InitializeComponent();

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
        var dlg = new OpenFolderDialog { Title = "Folder to organize" };
        if (!string.IsNullOrWhiteSpace(_folder)) dlg.InitialDirectory = _folder;
        if (dlg.ShowDialog(this) != true) return;

        SetFolder(dlg.FolderName);
    }

    private void Options_Changed(object sender, RoutedEventArgs e) => Preview();

    /// <summary>One line of the summary: a destination and how many land in it.</summary>
    private sealed record Total(string Folder, string Count);

    private void Preview()
    {
        Plan = null;
        OkButton.IsEnabled = false;

        if (string.IsNullOrWhiteSpace(_folder) || !Directory.Exists(_folder))
        {
            Show("Choose a folder.");
            return;
        }

        var plan = FileOrganizer.Plan(_folder!, RecurseCheck.IsChecked == true);

        if (plan.Moves.Count == 0)
        {
            Show("Nothing to move — every file is already in place.");
            return;
        }

        TotalsList.ItemsSource = plan.Totals
            .Select(t => new Total(FileCategories.FolderName(t.Category), $"{t.Count:N0} file(s)"))
            .ToList();

        EmptyText.Visibility = Visibility.Collapsed;
        Summary.Visibility = Visibility.Visible;

        Plan = plan;
        OkButton.IsEnabled = true;
    }

    private void Show(string message)
    {
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
        Summary.Visibility = Visibility.Collapsed;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (Plan is null) return;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
