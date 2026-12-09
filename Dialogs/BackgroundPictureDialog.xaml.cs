using System.Windows;
using Microsoft.Win32;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// Chooses the picture shown behind the bookmark list, and how it is shown.
/// </summary>
/// <remarks>
/// <para>
/// Its own window rather than a card in Settings, for the same reason the
/// seekbar's colours and the toolbar's layout have one: it is a thing you sit
/// and fiddle with until it looks right, which is a different kind of visit
/// from ticking a box and leaving.
/// </para>
/// <para>
/// The panel behind this window is the preview. Every change paints it at
/// once; OK saves what is on screen, and Cancel has the caller put back what
/// was there before. The same arrangement the colour dialogs use, and for
/// the same reason — a miniature is a worse view of the thing itself.
/// </para>
/// </remarks>
public partial class BackgroundPictureDialog : Window
{
    /// <summary>The chosen picture, or empty for none.</summary>
    public string Picture { get; private set; } = "";

    /// <summary>A folder to draw a random picture from, or empty.</summary>
    public string Folder { get; private set; } = "";

    /// <summary>Which of the two is in use: "image" or "folder".</summary>
    public string Source { get; private set; } = "image";

    /// <summary>How much of the picture shows, 0 to 100.</summary>
    public double Strength { get; private set; }

    /// <summary>How hard it is blurred, 0 to 40.</summary>
    public double Blur { get; private set; }

    /// <summary>How far it is pushed towards the theme's colour, 0 to 100.</summary>
    public double Tint { get; private set; }

    /// <summary>"theme", "black" or "white" for the text over the list.</summary>
    public string TextColor { get; private set; } = "theme";

    public BackgroundPictureDialog(AppSettings current)
    {
        InitializeComponent();

        Picture = current.BackgroundImage ?? "";
        Folder = current.BackgroundImageFolder ?? "";

        if (string.Equals(current.BackgroundImageSource, "folder",
                          StringComparison.OrdinalIgnoreCase))
            UseFolder.IsChecked = true;
        else
            UseImage.IsChecked = true;
        StrengthSlider.Value = current.BackgroundImageStrength;
        BlurSlider.Value = current.BackgroundImageBlur;
        TintSlider.Value = current.BackgroundImageTint;

        switch ((current.BookmarkTextColor ?? "theme").Trim().ToLowerInvariant())
        {
            case "black": TextBlack.IsChecked = true; break;
            case "white": TextWhite.IsChecked = true; break;
            default: TextTheme.IsChecked = true; break;
        }

        StrengthSlider.ValueChanged += (_, _) => Push();
        BlurSlider.ValueChanged += (_, _) => Push();
        TintSlider.ValueChanged += (_, _) => Push();

        foreach (var radio in new[] { TextTheme, TextBlack, TextWhite })
            radio.Checked += (_, _) => Push();

        foreach (var radio in new[] { UseImage, UseFolder })
            radio.Checked += (_, _) => { BackgroundPicture.Reshuffle(); Push(); };

        ShowPaths();

        // Nothing pushed yet: the panel already shows the saved settings,
        // which is what this window opened holding.
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Strength = Math.Round(StrengthSlider.Value);
        Blur = Math.Round(BlurSlider.Value);
        Tint = Math.Round(TintSlider.Value);

        TextColor = Chosen();
        Source = Using();

        DialogResult = true;
    }

    /// <summary>Which row the radio buttons say is in use.</summary>
    private string Using() => UseFolder.IsChecked == true ? "folder" : "image";

    /// <summary>Shows both paths, whichever is in use.</summary>
    /// <remarks>
    /// Both are kept and both are shown. The radio button above each says
    /// which one the editor obeys, and greys out the other row. Choosing a
    /// picture used to wipe the folder, because with two paths filled in and
    /// no way to say which, something had to break the tie — which meant
    /// coming back to the folder meant going and finding it again.
    /// </remarks>
    private void ShowPaths()
    {
        PicturePathText.Text = string.IsNullOrWhiteSpace(Picture)
                             ? "No picture chosen" : Picture;

        FolderPathText.Text = string.IsNullOrWhiteSpace(Folder)
                            ? "No folder chosen" : Folder;
    }

    private void ChoosePicture_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "Choose a background picture",
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif;*.tif;*.tiff|All Files|*.*"
        };

        if (picker.ShowDialog(this) != true) return;

        Picture = picker.FileName;
        UseImage.IsChecked = true;

        // A picture nobody can see is a setting that looks broken, so
        // choosing one off the bottom of the slider brings it up to where it
        // shows. Only from nothing: a deliberate low setting is left alone.
        if (StrengthSlider.Value < 5) StrengthSlider.Value = 35;

        ShowPaths();
        Push();
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Choose a folder of pictures" };

        if (picker.ShowDialog(this) != true) return;

        Folder = picker.FolderName;
        UseFolder.IsChecked = true;
        BackgroundPicture.Reshuffle();

        if (StrengthSlider.Value < 5) StrengthSlider.Value = 35;

        ShowPaths();
        Push();
    }

    private void ClearPicture_Click(object sender, RoutedEventArgs e)
    {
        Picture = "";
        ShowPaths();
        Push();
    }

    private void ClearFolder_Click(object sender, RoutedEventArgs e)
    {
        Folder = "";
        BackgroundPicture.Reshuffle();
        ShowPaths();
        Push();
    }

    /// <summary>The picture to show: whichever row is in use.</summary>
    private string Showing() => BackgroundPicture.For(new AppSettings
    {
        BackgroundImage = Picture,
        BackgroundImageFolder = Folder,
        BackgroundImageSource = Using()
    });

    /// <summary>
    /// Shows the settings as they stand on the window behind this one.
    /// </summary>
    /// <remarks>
    /// There is no sample panel here. The thing being set up is a hundred
    /// pixels away behind this window at full size, and a miniature of it
    /// was a worse view of the same thing — and one more place for the
    /// arithmetic to drift out of step.
    ///
    /// Nothing is saved by this. The caller puts the settings back if the
    /// window is cancelled, the way the colour dialogs do.
    /// </remarks>
    private void Push() => Preview?.Invoke(Showing(),
                                           Math.Round(StrengthSlider.Value),
                                           Math.Round(BlurSlider.Value),
                                           Math.Round(TintSlider.Value),
                                           Chosen());

    /// <summary>Set by the caller, to paint the real panel as this changes.</summary>
    public Action<string, double, double, double, string>? Preview { get; init; }

    private string Chosen() => TextBlack.IsChecked == true ? "black"
                             : TextWhite.IsChecked == true ? "white"
                             : "theme";
}
