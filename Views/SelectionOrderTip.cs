using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using MpcHcVideoEditor.Services;

namespace MpcHcVideoEditor.Views;

/// <summary>
/// A tip beside the file dialog, numbering the files as they are clicked.
/// </summary>
/// <remarks>
/// <para>
/// Merging puts the files together in the order they are given, and the
/// dialog's own list cannot show that — it is sorted by name, or date, or
/// whatever the folder is set to, and the selection is just a highlight.
/// This says what the merge will actually do: first clicked is first in
/// the output.
/// </para>
/// <para>
/// Its own window rather than a real tooltip. A tooltip belongs to a
/// control and dies with the mouse leaving it; this has to live alongside
/// a modal dialog belonging to the shell, which this program has no
/// control over at all.
/// </para>
/// <para>
/// Never activated, so the dialog keeps the keyboard throughout: a tip
/// that steals focus from the thing it is helping with would be worse than
/// no tip.
/// </para>
/// </remarks>
internal sealed class SelectionOrderTip : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTransparent = 0x20;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point32 point);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    /// <summary>How many names are listed before it stops naming them.</summary>
    /// <remarks>
    /// A merge of forty files would otherwise be a column of text taller
    /// than the dialog. The count on the end keeps the number honest.
    /// </remarks>
    private const int MostListed = 12;

    private readonly StackPanel _lines = new();

    /// <summary>
    /// Keeps the tip under the pointer while the dialog is up.
    /// </summary>
    /// <remarks>
    /// It used to move only when the selection changed, which is the one
    /// moment it is least in the way — and then sat there over the next
    /// few filenames while they were being read. The shell's dialog sends
    /// this program nothing about the mouse, so the pointer is asked for
    /// directly, often enough to read as attached to it.
    /// </remarks>
    private readonly System.Windows.Threading.DispatcherTimer _follow = new()
    {
        Interval = TimeSpan.FromMilliseconds(30)
    };

    private SelectionOrderTip()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;

        Content = new Border
        {
            Background = ThemeService.Brush(nameof(ThemePalette.ToastBackground)),
            BorderBrush = ThemeService.Brush(nameof(ThemePalette.AccentBright)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 9, 14, 10),
            Child = _lines
        };

        _follow.Tick += (_, _) => Follow();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            // Takes no clicks and no focus: the dialog behind it is modal
            // and this is a label, not a control.
            SetWindowLong(hwnd, GwlExStyle,
                          GetWindowLong(hwnd, GwlExStyle)
                          | WsExNoActivate | WsExToolWindow | WsExTransparent);
        };
    }

    /// <summary>Puts one up, ready to be told what is selected.</summary>
    public static SelectionOrderTip Open()
    {
        var tip = new SelectionOrderTip();
        tip.Show(ThemeService.Brush(nameof(ThemePalette.TextSecondary)), Array.Empty<string>());
        tip._follow.Start();
        return tip;
    }

    protected override void OnClosed(EventArgs e)
    {
        _follow.Stop();
        base.OnClosed(e);
    }

    /// <summary>Redraws the list, and moves the tip to the pointer.</summary>
    public void Show(IReadOnlyList<string> ordered) =>
        Show(ThemeService.Brush(nameof(ThemePalette.TextSecondary)), ordered);

    private void Show(Brush muted, IReadOnlyList<string> ordered)
    {
        _lines.Children.Clear();

        _lines.Children.Add(new TextBlock
        {
            Text = ordered.Count == 0 ? "Merge order" : $"Merge order  ({ordered.Count})",
            Foreground = ThemeService.Brush(nameof(ThemePalette.AccentBright)),
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 6)
        });

        if (ordered.Count == 0)
        {
            _lines.Children.Add(new TextBlock
            {
                Text = "Hold Ctrl and click the files in the order you want them joined.",
                Foreground = muted,
                FontSize = 12
            });
        }

        for (int i = 0; i < ordered.Count && i < MostListed; i++)
        {
            _lines.Children.Add(new TextBlock
            {
                Text = $"{i + 1}.  {Path.GetFileName(ordered[i])}",
                Foreground = ThemeService.Brush(nameof(ThemePalette.TextBody)),
                FontSize = 12,
                Margin = new Thickness(0, 1, 0, 1)
            });
        }

        // Said under the list as well as above an empty one: the first
        // plain click clears the rest, which is the mistake this is here
        // to stop, and by then the hint above has been replaced by names.
        if (ordered.Count > 0)
        {
            _lines.Children.Add(new TextBlock
            {
                Text = "Ctrl+click to add one \u2014 Shift+click to add a run",
                Foreground = muted,
                FontSize = 11,
                Margin = new Thickness(0, 6, 0, 0)
            });
        }

        if (ordered.Count > MostListed)
        {
            _lines.Children.Add(new TextBlock
            {
                Text = $"and {ordered.Count - MostListed} more",
                Foreground = muted,
                FontSize = 12,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        if (!IsVisible) Show();

        Follow();
    }

    /// <summary>
    /// Sits below and right of the pointer, and inside the screen.
    /// </summary>
    /// <remarks>
    /// The pointer rather than the dialog, because the dialog is the
    /// shell's and can be anywhere, any size, on any monitor — while the
    /// pointer is provably where the user is looking, since they are
    /// clicking files with it.
    /// </remarks>
    private void Follow()
    {
        if (!GetCursorPos(out var at)) return;

        var scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice;
        var x = at.X / (scale?.M11 ?? 1);
        var y = at.Y / (scale?.M22 ?? 1);

        var screen = ScreenFit.WorkAreaAt(at.X, at.Y, this);

        // Below and right, which is where a pointer is least likely to be
        // heading. Flipped to the other side of it rather than clamped when
        // there is no room: pinned against an edge, it stops following and
        // goes back to sitting on top of the list.
        const double gap = 22;

        var left = x + gap;
        if (left + ActualWidth > screen.Right - 8) left = x - gap - ActualWidth;

        var top = y + gap;
        if (top + ActualHeight > screen.Bottom - 8) top = y - gap - ActualHeight;

        Left = Math.Max(screen.Left + 8, left);
        Top = Math.Max(screen.Top + 8, top);
    }
}
