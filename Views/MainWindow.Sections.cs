using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using MpcHcVideoEditor.ViewModels;

namespace MpcHcVideoEditor.Views;

/// <summary>
/// Moving the window's sections: hold the left button on one for two seconds,
/// then carry it onto another. The five full-width rows trade places with each
/// other, and the two panels with each other.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan SectionHold = TimeSpan.FromSeconds(2);

    /// <summary>How far a press may wander and still count as held still.</summary>
    private const double HoldSlack = 8;

    private DispatcherTimer? _sectionTimer;
    private FrameworkElement? _heldSection;
    private Point _heldAt;
    private bool _sectionArmed;
    private Border? _ghost;
    private Rectangle? _landing;
    private Point _grip;
    private FrameworkElement? _dropOn;
    private List<(FrameworkElement Section, Rect Area)> _places = new();
    private Cursor? _cursorBefore;
    private Cursor? _grabCursor;

    private FrameworkElement[] RowSections =>
        new FrameworkElement[] { ActionToolbar, SeekbarSection, TaskListSection, StatusStrip, ConsolePanel };

    private static readonly string[] RowNames = SectionLayout.Default.Split(", ");

    private bool IsPanel(FrameworkElement section) => section == CutsPanel || section == SidePanel;

    // ------------------------------------------------------------------
    // Laying out
    // ------------------------------------------------------------------

    private void WatchSectionLayout(MainViewModel vm)
    {
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.SectionOrder) or nameof(MainViewModel.SidePanelOnLeft))
                ApplySectionLayout(vm.SectionOrder, vm.SidePanelOnLeft);
        };
        ApplySectionLayout(vm.SectionOrder, vm.SidePanelOnLeft);
    }

    private void ApplySectionLayout(string order, bool sideOnLeft)
    {
        var names = SectionLayout.Parse(order);
        var sections = RowSections;

        for (var slot = 0; slot < names.Length; slot++)
        {
            var section = sections[Array.IndexOf(RowNames, names[slot])];

            // Row 2 is the panels, with two rows above them.
            var above = slot < 2;
            Grid.SetRow(section, above ? slot : slot + 1);

            // The status bar and console run edge to edge wherever they are.
            if (section != StatusStrip && section != ConsolePanel)
                section.Margin = above ? new Thickness(10, 10, 10, 0) : new Thickness(10, 0, 10, 10);
        }

        PanelsRow.ColumnDefinitions[0].Width = sideOnLeft ? new GridLength(300) : new GridLength(1, GridUnitType.Star);
        PanelsRow.ColumnDefinitions[1].Width = sideOnLeft ? new GridLength(1, GridUnitType.Star) : new GridLength(300);
        Grid.SetColumn(CutsPanel, sideOnLeft ? 1 : 0);
        Grid.SetColumn(SidePanel, sideOnLeft ? 0 : 1);
        CutsPanel.Margin = sideOnLeft ? new Thickness(10, 0, 0, 0) : new Thickness(0, 0, 10, 0);
    }

    /// <summary>The order and side that dropping one section on another would give.</summary>
    private (string Order, bool SideOnLeft) Traded(FrameworkElement carried, FrameworkElement onto)
    {
        var names = SectionLayout.Parse(_vm!.SectionOrder);
        if (IsPanel(carried)) return (_vm.SectionOrder, !_vm.SidePanelOnLeft);

        var sections = RowSections;
        var a = Array.IndexOf(names, RowNames[Array.IndexOf(sections, carried)]);
        var b = Array.IndexOf(names, RowNames[Array.IndexOf(sections, onto)]);
        (names[a], names[b]) = (names[b], names[a]);
        return (string.Join(", ", names), _vm.SidePanelOnLeft);
    }

    private Rect AreaOf(FrameworkElement section) =>
        section.TransformToAncestor(WindowRoot)
               .TransformBounds(new Rect(0, 0, section.ActualWidth, section.ActualHeight));

    // ------------------------------------------------------------------
    // Holding
    // ------------------------------------------------------------------

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        EndSectionDrag();

        // Holding a scroll arrow or a resize grip already means something.
        for (var at = e.OriginalSource as DependencyObject; at is not null; at = ParentOf(at))
        {
            if (at is RepeatButton or Thumb) return;
            if (at is FrameworkElement element &&
                (IsPanel(element) || Array.IndexOf(RowSections, element) >= 0))
            {
                _heldSection = element;
                break;
            }
        }
        if (_heldSection is null || _vm is null) return;

        _heldAt = e.GetPosition(WindowRoot);
        _sectionTimer ??= NewSectionTimer();
        _sectionTimer.Start();
    }

    private static DependencyObject? ParentOf(DependencyObject at) =>
        at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);

    private DispatcherTimer NewSectionTimer()
    {
        var timer = new DispatcherTimer { Interval = SectionHold };
        timer.Tick += (_, _) => ArmSectionDrag();
        return timer;
    }

    private void ArmSectionDrag()
    {
        _sectionTimer?.Stop();

        // A toolbar button already being dragged along its row keeps the press.
        if (_heldSection is null || _toolbarDragging is not null ||
            Mouse.LeftButton != MouseButtonState.Pressed)
        {
            _heldSection = null;
            return;
        }

        // Taken from whatever was pressed, so letting go does not click it.
        _toolbarPressed = null;
        if (!Mouse.Capture(WindowRoot))
        {
            _heldSection = null;
            return;
        }

        _sectionArmed = true;
        WindowRoot.LostMouseCapture += SectionCaptureLost;
        _cursorBefore = Mouse.OverrideCursor;
        Mouse.OverrideCursor = _grabCursor ??= GrabHand();
    }

    private void SectionCaptureLost(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == WindowRoot) EndSectionDrag();
    }

    // ------------------------------------------------------------------
    // Carrying
    // ------------------------------------------------------------------

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_heldSection is null) return;

        var at = e.GetPosition(WindowRoot);
        var moved = at - _heldAt;

        if (!_sectionArmed)
        {
            if (e.LeftButton != MouseButtonState.Pressed || moved.Length > HoldSlack) EndSectionDrag();
            return;
        }

        if (_ghost is null)
        {
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            PickUpSection();
        }

        Canvas.SetLeft(_ghost!, at.X - _grip.X);
        Canvas.SetTop(_ghost!, at.Y - _grip.Y);

        var over = _places.FirstOrDefault(p => p.Area.Contains(at)).Section;
        if (over == _heldSection) over = null;
        if (over != _dropOn) ShowLanding(over);
    }

    /// <summary>
    /// Lifts a picture of the section, drawn as the unlocked overlay is:
    /// blurred, outlined and labelled.
    /// </summary>
    private void PickUpSection()
    {
        var section = _heldSection!;
        var group = IsPanel(section) ? new FrameworkElement[] { CutsPanel, SidePanel } : RowSections;
        _places = group.Where(s => s.IsVisible && s.ActualHeight > 0).Select(s => (s, AreaOf(s))).ToList();

        var area = AreaOf(section);
        _grip = (Point)(_heldAt - area.TopLeft);

        var size = new Size(section.ActualWidth, section.ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(section);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
            context.DrawRectangle(new VisualBrush(section), null, new Rect(size));
        var picture = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY)),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        picture.Render(drawing);

        var face = new Grid { ClipToBounds = true };
        face.Children.Add(new Image
        {
            Source = picture,
            Stretch = Stretch.Fill,
            Effect = new BlurEffect { Radius = 9 }
        });
        var label = new TextBlock
        {
            Text = "Drag to move",
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        face.Children.Add(label);

        _ghost = new Border
        {
            Width = area.Width,
            Height = area.Height,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            Child = face,
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 4, Opacity = 0.8 }
        };
        _ghost.SetResourceReference(Border.BackgroundProperty, "ToastBackground");
        _ghost.SetResourceReference(Border.BorderBrushProperty, "AccentBright");
        DragLayer.Children.Add(_ghost);

        // Lifted out of its place while it is carried.
        section.Opacity = 0;
    }

    /// <summary>Draws the box where the section would end up, or takes it away.</summary>
    private void ShowLanding(FrameworkElement? onto)
    {
        _dropOn = onto;
        if (_landing is not null) DragLayer.Children.Remove(_landing);
        _landing = null;
        if (onto is null) return;

        // Laid out as it would be, measured, and put back before anything is drawn.
        var (order, side) = Traded(_heldSection!, onto);
        ApplySectionLayout(order, side);
        SectionHost.UpdateLayout();
        var area = AreaOf(_heldSection!);
        ApplySectionLayout(_vm!.SectionOrder, _vm.SidePanelOnLeft);
        SectionHost.UpdateLayout();

        _landing = new Rectangle
        {
            Width = area.Width,
            Height = area.Height,
            StrokeThickness = 2
        };
        _landing.SetResourceReference(Shape.StrokeProperty, "AccentBright");
        var fill = TryFindResource("AccentBright") is SolidColorBrush accent ? accent.Color : Colors.DodgerBlue;
        _landing.Fill = new SolidColorBrush(fill) { Opacity = 0.18 };
        Canvas.SetLeft(_landing, area.X);
        Canvas.SetTop(_landing, area.Y);
        DragLayer.Children.Add(_landing);
    }

    // ------------------------------------------------------------------
    // Letting go
    // ------------------------------------------------------------------

    /// <summary>Drops a carried section. True when the release was part of a drag.</summary>
    private bool DropSection()
    {
        var was = _sectionArmed;
        var carried = _heldSection;
        var onto = _dropOn;
        EndSectionDrag();

        if (was && carried is not null && onto is not null && _vm is not null)
        {
            var (order, side) = Traded(carried, onto);
            _vm.SectionOrder = order;
            _vm.SidePanelOnLeft = side;
        }

        return was;
    }

    private void EndSectionDrag()
    {
        _sectionTimer?.Stop();
        var section = _heldSection;
        _heldSection = null;
        _dropOn = null;
        if (!_sectionArmed) return;

        _sectionArmed = false;
        if (section is not null) section.Opacity = 1;
        DragLayer.Children.Clear();
        _ghost = null;
        _landing = null;
        Mouse.OverrideCursor = _cursorBefore;
        WindowRoot.LostMouseCapture -= SectionCaptureLost;
        WindowRoot.ReleaseMouseCapture();
    }

    // ------------------------------------------------------------------
    // The grab hand
    // ------------------------------------------------------------------

    /// <summary>An open hand. Windows has none of its own, so one is drawn.</summary>
    private static Cursor GrabHand()
    {
        string[] art =
        {
            ".........##.............",
            "......##.#o###..........",
            ".....#oo##oo#oo#........",
            ".....#oo##oo#oo#.#......",
            "......#oo#oo#oo##o#.....",
            "......#oo#oo#oo#oo#.....",
            "..##...#ooooooo#oo#.....",
            ".#ooo#.#oooooooooo#.....",
            ".#oooo##ooooooooo#......",
            "..#ooooooooooooooo#.....",
            "...#oooooooooooooo#.....",
            "...#ooooooooooooo#......",
            "....#oooooooooooo#......",
            ".....#oooooooooo#.......",
            "......#ooooooooo#.......",
            "......#ooooooooo#.......",
        };
        const int size = 32, left = 4, top = 7, hotX = 15, hotY = 15;

        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        const int pixels = size * size * 4, mask = size * 4;
        w.Write((short)0); w.Write((short)2); w.Write((short)1);
        w.Write((byte)size); w.Write((byte)size); w.Write((byte)0); w.Write((byte)0);
        w.Write((short)hotX); w.Write((short)hotY);
        w.Write(40 + pixels + mask); w.Write(22);
        w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(pixels + mask); w.Write(0); w.Write(0); w.Write(0); w.Write(0);

        // Bitmaps in a cursor are stored bottom row first.
        for (var y = size - 1; y >= 0; y--)
            for (var x = 0; x < size; x++)
            {
                var row = y - top;
                var column = x - left;
                var dot = row >= 0 && row < art.Length && column >= 0 && column < art[row].Length
                    ? art[row][column]
                    : '.';
                w.Write(dot switch { '#' => 0xFF000000u, 'o' => 0xFFFFFFFFu, _ => 0u });
            }
        w.Write(new byte[mask]);

        w.Flush();
        stream.Position = 0;
        return new Cursor(stream);
    }
}
