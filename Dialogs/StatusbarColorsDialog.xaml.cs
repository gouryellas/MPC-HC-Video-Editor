using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>
/// What the status bar and the console log are painted.
/// </summary>
/// <remarks>
/// Two subjects where the seekbar has six, and otherwise the same dialog:
/// the same answers per subject — follow the theme, or a swatch — read
/// through the same <see cref="SeekbarAppearance"/> helpers, so a colour
/// picked here behaves exactly like one picked there.
///
/// The bar only. The console log is its own thing with its own section in
/// the menu, and burying its colours inside the bar's dialog would be the
/// one place in the program where the two were treated as one.
/// </remarks>
public partial class StatusbarColorsDialog : Window
{
    /// <summary>The spread the other colour dialogs offer, so the three agree.</summary>
    private static readonly string[] Presets =
    {
        "#E0A253", "#D98A94", "#CC6FBF", "#9A7AD1", "#6C9CF0", "#5AC8E0",
        "#4FB3A0", "#8FC97E", "#C7C8B8", "#E8845F", "#C0203A", "#F2B848",
        "#4F4B46", "#2A2724", "#141414", "#F2F0EC",
    };

    private string _fill;
    private string _text;
    private string _logFill;
    private string _logText;

    private Action? _repaint;

    /// <summary>What the status bar is filled with: "theme" or a hex.</summary>
    public string StatusbarColor { get; private set; }

    /// <summary>What its text is painted: "theme" or a hex.</summary>
    public string StatusbarTextColor { get; private set; }

    /// <summary>
    /// The console log's colours, carried through unchanged.
    /// </summary>
    /// <remarks>
    /// Not editable here — see the class note — but the caller writes back
    /// whatever this returns, so they have to survive the round trip.
    /// </remarks>
    public string ConsoleLogColor { get; private set; }

    /// <inheritdoc cref="ConsoleLogColor"/>
    public string ConsoleLogTextColor { get; private set; }

    public StatusbarColorsDialog(AppSettings current)
    {
        InitializeComponent();

        StatusbarColor = _fill = current.StatusbarColor;
        StatusbarTextColor = _text = current.StatusbarTextColor;
        ConsoleLogColor = _logFill = current.ConsoleLogColor;
        ConsoleLogTextColor = _logText = current.ConsoleLogTextColor;

        Build();
    }

    private void Build()
    {
        Body.Children.Add(Samples());
        Body.Children.Add(Picker("STATUS BAR", () => _fill, v => { _fill = v; Repaint(); }));
        Body.Children.Add(Picker("STATUS BAR TEXT", () => _text, v => { _text = v; Repaint(); }));

        Repaint();
    }

    // The bar, drawn as it will look.
    private Border _stripSample = null!;
    private TextBlock _stripText = null!;

    private UIElement Samples()
    {
        _stripText = new TextBlock
        {
            Text = "Created  holiday[done].mp4",
            Margin = new Thickness(10, 6, 10, 6),
            FontSize = 12
        };

        _stripSample = new Border { Child = _stripText };

        // Labelled, because an unlabelled strip at the top of a window full
        // of colour pickers reads as part of the window's own chrome rather
        // than as the thing being painted.
        return new StackPanel
        {
            Margin = new Thickness(0, 0, 0, 16),
            Children =
            {
                new TextBlock { Text = "PREVIEW", Style = (Style)FindResource("Heading") },
                _stripSample
            }
        };
    }

    private void Repaint()
    {
        _stripSample.Background = Paint(_fill, nameof(ThemePalette.PrimaryButton));
        _stripText.Foreground = Paint(_text, nameof(ThemePalette.OnPrimaryButton));

        _repaint?.Invoke();

        // And the real bar behind this window, which is the better preview
        // of the two. Nothing is written until Save.
        Preview?.Invoke(_fill, _text);
    }

    /// <summary>Set by the caller, to repaint the real bar as this changes.</summary>
    public Action<string, string>? Preview { get; init; }

    /// <summary>A setting as a brush: the theme's own where it says "theme".</summary>
    private static Brush Paint(string setting, string role)
    {
        if (string.IsNullOrWhiteSpace(setting)
            || string.Equals(setting, SeekbarAppearance.FollowTheme, StringComparison.OrdinalIgnoreCase)
            || !ButtonColors.IsColour(setting))
            return ThemeService.Brush(role);

        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(setting));
            brush.Freeze();
            return brush;
        }
        catch
        {
            return ThemeService.Brush(role);
        }
    }

    /// <summary>
    /// One colour choice: follow the theme, or pick a swatch.
    /// </summary>
    /// <remarks>
    /// No "no colour" here, unlike the seekbar's parts. An unpainted bracket
    /// is a bracket that is not drawn; an unpainted strip is a hole in the
    /// window, and unpainted text is text nobody can read.
    /// </remarks>
    private UIElement Picker(string heading, Func<string> get, Action<string> set)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        panel.Children.Add(new TextBlock { Text = heading, Style = (Style)FindResource("Heading") });

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };

        var theme = new RadioButton { Content = "Follow the theme", GroupName = heading };
        var pick = new RadioButton { Content = "Pick one:", GroupName = heading };

        theme.Checked += (_, _) => set(SeekbarAppearance.FollowTheme);
        pick.Checked += (_, _) => set(ButtonColors.IsColour(get()) ? get() : Presets[0]);

        row.Children.Add(theme);
        row.Children.Add(pick);
        panel.Children.Add(row);

        var swatches = new WrapPanel { Margin = new Thickness(22, 0, 0, 0) };
        var marks = new Dictionary<string, Border>();

        foreach (var hex in Presets)
        {
            var mark = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(4),
                Background = Paint(hex, nameof(ThemePalette.TextBody)),
                BorderThickness = new Thickness(2),
                Margin = new Thickness(0, 0, 5, 5),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = hex
            };

            mark.MouseLeftButtonUp += (_, _) => set(hex);
            marks[hex] = mark;
            swatches.Children.Add(mark);
        }

        panel.Children.Add(swatches);

        // Every picker refreshes its own radio and ring whenever anything
        // changes, so the dialog never shows two of them disagreeing.
        _repaint += () =>
        {
            var chosen = get();
            var picked = ButtonColors.IsColour(chosen);

            theme.IsChecked = !picked;
            pick.IsChecked = picked;

            foreach (var (hex, mark) in marks)
                mark.BorderBrush = picked && string.Equals(hex, chosen, StringComparison.OrdinalIgnoreCase)
                    ? ThemeService.Brush(nameof(ThemePalette.TextPrimary))
                    : Brushes.Transparent;
        };

        return panel;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        StatusbarColor = _fill;
        StatusbarTextColor = _text;
        ConsoleLogColor = _logFill;
        ConsoleLogTextColor = _logText;

        DialogResult = true;
    }
}
