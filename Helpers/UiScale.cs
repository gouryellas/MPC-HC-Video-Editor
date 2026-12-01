using System.Windows;
using System.Windows.Media;

namespace MpcHcVideoEditor.Helpers;

/// <summary>
/// Draws the whole interface larger or smaller, by the percentage set under
/// Settings › General.
/// </summary>
/// <remarks>
/// <para>
/// One <see cref="ScaleTransform"/>, shared, set as the LayoutTransform of
/// the root of every window. Shared so a change reaches every
/// open window at once — dragging the slider resizes everything live — and a
/// LayoutTransform rather than a RenderTransform so the layout itself is done
/// at the new size: text wraps, the toolbar re-flows, and nothing is drawn
/// over its neighbour.
/// </para>
/// <para>
/// Windows only — never popups. A popup is a window of its own, but WPF
/// already gives its content the transform of whatever opened it, so menus,
/// drop-down lists, right-click menus and tooltips come out scaled without
/// being asked. Setting it on them as well multiplied the two: a window at
/// 150% opened its menus at 225%, and the items ran off the screen. The
/// larger the scale the worse it got, which is why it showed from about 105%
/// up.
/// </para>
/// <para>
/// Found through SizeChanged on any element whose parent is a window, rather
/// than by each window opting in. Every root gets one on its
/// first layout, so windows built anywhere — dialogs, toasts, the overlay —
/// are covered without anybody remembering to. (Loaded would not do: WPF only
/// raises it on elements with a Loaded handler of their own.)
/// </para>
/// </remarks>
public static class UiScale
{
    public const double Minimum = 0.75;
    public const double Maximum = 2.0;

    private static readonly ScaleTransform Transform = new(1, 1);

    /// <summary>The scale in force, 1 being 100%.</summary>
    public static double Current { get; private set; } = 1.0;

    /// <summary>Raised after the scale changes, for anything that sizes itself by it.</summary>
    public static event Action? Changed;

    /// <summary>The scale a fixed-size window's Width and Height were last set for; 0 until first seen.</summary>
    private static readonly DependencyProperty SizedForProperty =
        DependencyProperty.RegisterAttached("SizedFor", typeof(double), typeof(UiScale), new PropertyMetadata(0.0));

    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent,
                                          new SizeChangedEventHandler(OnSizeChanged), true);

    /// <summary>Sets the scale, everywhere, at once.</summary>
    public static void Set(double scale)
    {
        if (!double.IsFinite(scale)) scale = 1.0;
        scale = Math.Clamp(Math.Round(scale, 2), Minimum, Maximum);
        if (Math.Abs(scale - Current) < 0.001) return;

        Current = scale;
        Transform.ScaleX = scale;
        Transform.ScaleY = scale;

        if (Application.Current is { } app)
        {
            foreach (Window window in app.Windows)
                if ((double)window.GetValue(SizedForProperty) > 0) Resize(window);
        }

        Changed?.Invoke();
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        switch (sender)
        {
            case Window window:
                if ((double)window.GetValue(SizedForProperty) == 0)
                {
                    window.SetValue(SizedForProperty, 1.0);
                    if (Current != 1.0) Resize(window);
                }
                break;

            case FrameworkElement root when root.Parent is Window:
                if (!ReferenceEquals(root.LayoutTransform, Transform) &&
                    (root.LayoutTransform is null || root.LayoutTransform == System.Windows.Media.Transform.Identity))
                {
                    root.LayoutTransform = Transform;
                }
                break;
        }
    }

    /// <summary>
    /// Grows or shrinks a dialog drawn at a fixed size, so its content still
    /// fits. Kept centred on where it was.
    /// </summary>
    /// <remarks>
    /// The main window is left as the user sized it: its content re-flows to
    /// fit, and its minimum size follows the scale by itself. A window that
    /// sizes to its content needs nothing here either.
    /// </remarks>
    private static void Resize(Window window)
    {
        var from = (double)window.GetValue(SizedForProperty);
        window.SetValue(SizedForProperty, Current);

        if (ReferenceEquals(window, Application.Current?.MainWindow)) return;
        if (window.WindowState != WindowState.Normal || from <= 0) return;

        var ratio = Current / from;
        var work = SystemParameters.WorkArea;
        var sizing = window.SizeToContent;

        if (sizing is not SizeToContent.Width and not SizeToContent.WidthAndHeight && !double.IsNaN(window.Width))
        {
            var old = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
            if (window.MinWidth > 0) window.MinWidth = Math.Min(window.MinWidth * ratio, work.Width);
            var size = Math.Min(old * ratio, work.Width);
            window.Width = size;
            window.Left = Math.Max(work.Left, Math.Min(window.Left - (size - old) / 2, work.Right - size));
        }

        if (sizing is not SizeToContent.Height and not SizeToContent.WidthAndHeight && !double.IsNaN(window.Height))
        {
            var old = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
            if (window.MinHeight > 0) window.MinHeight = Math.Min(window.MinHeight * ratio, work.Height);
            var size = Math.Min(old * ratio, work.Height);
            window.Height = size;
            window.Top = Math.Max(work.Top, Math.Min(window.Top - (size - old) / 2, work.Bottom - size));
        }
    }
}
