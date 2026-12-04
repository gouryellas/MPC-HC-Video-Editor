using System.Windows;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Asked once, before a rotate run, for the whole batch.
/// </summary>
/// <remarks>
/// Three turns and a destination, which is the whole of the decision: unlike
/// a resize, a turn needs no rule for pictures that are the wrong shape —
/// every picture turns.
/// </remarks>
public partial class RotateImagesDialog : Window
{
    public ImageConversionService.RotateBy By { get; private set; }

    /// <summary>
    /// Where to write, or an empty string for "beside each picture".
    /// </summary>
    public string OutputDirectory { get; private set; } = string.Empty;

    /// <param name="by">The turn to preselect — the last one used this
    /// session, so a second run is one click.</param>
    /// <param name="saveToFolder">The program's current Save to folder.</param>
    /// <param name="initialDirectory">The destination last used.</param>
    public RotateImagesDialog(ImageConversionService.RotateBy by,
                              string saveToFolder, string? initialDirectory)
    {
        InitializeComponent();

        SourceInitialized += (_, _) => ScreenFit.Cap(this);

        Where.SaveTo = saveToFolder;
        Where.Preselect(initialDirectory);
        Where.ChoiceChanged += RefreshOk;

        switch (by)
        {
            case ImageConversionService.RotateBy.Left: TurnLeft.IsChecked = true; break;
            case ImageConversionService.RotateBy.Half: TurnHalf.IsChecked = true; break;
            default: TurnRight.IsChecked = true; break;
        }
    }

    /// <summary>Continue stays out of reach until the destination is settled.</summary>
    private void RefreshOk()
    {
        if (OkButton is null) return;
        OkButton.IsEnabled = Where.IsReady;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!Where.IsReady) return;

        By = TurnLeft.IsChecked == true ? ImageConversionService.RotateBy.Left
           : TurnHalf.IsChecked == true ? ImageConversionService.RotateBy.Half
           : ImageConversionService.RotateBy.Right;

        OutputDirectory = Where.Directory;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
