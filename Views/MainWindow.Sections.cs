using System.ComponentModel;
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
/// then carry it onto another. A full-width row moves to that place and the
/// sections between shift over; the two panels trade places with each other.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan SectionHold = TimeSpan.FromSeconds(2);

    /// <summary>How long a press is held before the move arrows start sliding out.</summary>
    private static readonly TimeSpan ArrowsStart = TimeSpan.FromMilliseconds(200);

    private const int ArrowFrames = 30;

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
    private bool _cursorTaken;
    private readonly System.Diagnostics.Stopwatch _holdClock = new();
    private readonly Cursor?[] _arrowFrames = new Cursor?[ArrowFrames + 1];

    private FrameworkElement[] RowSections =>
        new FrameworkElement[] { ActionToolbar, SeekbarSection, PanelsRow, TaskListSection, StatusStrip, ConsolePanel };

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
        var panels = Array.IndexOf(names, "Panels");

        for (var row = 0; row < names.Length; row++)
        {
            var section = sections[Array.IndexOf(RowNames, names[row])];
            Grid.SetRow(section, row);

            // The panels take whatever height the others leave.
            SectionHost.RowDefinitions[row].Height =
                section == PanelsRow ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;

            // The rest run edge to edge wherever they are.
            if (section == ActionToolbar || section == SeekbarSection)
                section.Margin = row < panels ? new Thickness(10, 10, 10, 0) : new Thickness(10, 0, 10, 10);
        }

        PanelsRow.ColumnDefinitions[0].Width = sideOnLeft ? new GridLength(300) : new GridLength(1, GridUnitType.Star);
        PanelsRow.ColumnDefinitions[1].Width = sideOnLeft ? new GridLength(1, GridUnitType.Star) : new GridLength(300);
        Grid.SetColumn(CutsPanel, sideOnLeft ? 1 : 0);
        Grid.SetColumn(SidePanel, sideOnLeft ? 0 : 1);
        CutsPanel.Margin = sideOnLeft ? new Thickness(10, 0, 0, 0) : new Thickness(0, 0, 10, 0);
    }

    /// <summary>The order and side that dropping one section on another would give.</summary>
    /// <remarks>
    /// A row takes the other's place: it lands after a section it came from
    /// above, and before one it came from below.
    /// </remarks>
    private (string Order, bool SideOnLeft) Traded(FrameworkElement carried, FrameworkElement onto)
    {
        var names = SectionLayout.Parse(_vm!.SectionOrder);
        if (IsPanel(carried)) return (_vm.SectionOrder, !_vm.SidePanelOnLeft);

        var sections = RowSections;
        var from = RowNames[Array.IndexOf(sections, carried)];
        var to = Array.IndexOf(names, RowNames[Array.IndexOf(sections, onto)]);
        var moved = names.Where(n => n != from).ToList();
        moved.Insert(to, from);
        return (string.Join(", ", moved), _vm.SidePanelOnLeft);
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

        // Only a bare part of a section moves it. Holding a button, a row or
        // anything else with its own pointer already means something. The
        // timeline is the exception: the press still seeks, and holding still
        // afterwards moves the seekbar.
        for (var at = e.OriginalSource as DependencyObject; at is not null; at = ParentOf(at))
        {
            if (at is ButtonBase or Thumb or Slider or ScrollBar or TextBoxBase or ListBoxItem or ComboBox ||
                at is FrameworkElement { Cursor: not null } && at != TimelineTrack) return;

            // A press on a bracket is the start of resizing that cut.
            if (at == TimelineTrack && _vm is not null &&
                _vm.Session.VideoDurationSeconds > 0 && TimelineArea.ActualWidth > 0 &&
                FindBracketNear(e.GetPosition(TimelineArea).X, TimelineArea.ActualWidth,
                                _vm.Session.VideoDurationSeconds) is not null) return;
            if (at is FrameworkElement element &&
                (IsPanel(element) || element != PanelsRow && Array.IndexOf(RowSections, element) >= 0))
            {
                _heldSection = element;
                break;
            }
        }
        if (_heldSection is null || _vm is null) return;

        _heldAt = e.GetPosition(WindowRoot);
        _sectionTimer ??= NewSectionTimer();
        _holdClock.Restart();
        _sectionTimer.Start();
    }

    private static DependencyObject? ParentOf(DependencyObject at) =>
        at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);

    private DispatcherTimer NewSectionTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => KeepHolding();
        return timer;
    }

    private void KeepHolding()
    {
        // A toolbar button already being dragged along its row keeps the press.
        if (_heldSection is null || _toolbarDragging is not null ||
            Mouse.LeftButton != MouseButtonState.Pressed)
        {
            EndSectionDrag();
            return;
        }

        var held = _holdClock.Elapsed;
        if (held >= SectionHold) ArmSectionDrag();
        else if (held >= ArrowsStart) ShowArrows((held - ArrowsStart) / (SectionHold - ArrowsStart));
    }

    /// <summary>Slides the four arrows part (0) or all (1) of the way out.</summary>
    private void ShowArrows(double t)
    {
        if (!_cursorTaken)
        {
            _cursorTaken = true;
            _cursorBefore = Mouse.OverrideCursor;

            // Drawn again each hold, in case the Windows pointer has changed.
            Array.Clear(_arrowFrames);
        }

        var frame = (int)Math.Round(t * ArrowFrames);
        Mouse.OverrideCursor = _arrowFrames[frame] ??= MoveCursor.Frame((double)frame / ArrowFrames);
    }

    private void ArmSectionDrag()
    {
        _sectionTimer?.Stop();

        // Taken from whatever was pressed, so letting go does not click it.
        _toolbarPressed = null;
        if (!Mouse.Capture(WindowRoot))
        {
            EndSectionDrag();
            return;
        }

        _sectionArmed = true;

        // The frame preview is a window of its own and would sit over the lift.
        HoverPreviewPopup.IsOpen = false;
        WindowRoot.LostMouseCapture += SectionCaptureLost;
        ShowArrows(1);

        // Lifted where it lies, before it has been moved anywhere.
        PickUpSection();
        var at = Mouse.GetPosition(WindowRoot);
        Canvas.SetLeft(_ghost!, at.X - _grip.X);
        Canvas.SetTop(_ghost!, at.Y - _grip.Y);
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

    /// <summary>
    /// Moves the other sections out of the way and draws the box where the
    /// carried one would end up, or puts everything back.
    /// </summary>
    /// <remarks>
    /// What is under the pointer is still read from where the sections were when
    /// it was lifted, so their moving cannot change the answer and flicker.
    /// </remarks>
    private void ShowLanding(FrameworkElement? onto)
    {
        _dropOn = onto;
        if (_landing is not null) DragLayer.Children.Remove(_landing);
        _landing = null;

        var (order, side) = onto is null
            ? (_vm!.SectionOrder, _vm.SidePanelOnLeft)
            : Traded(_heldSection!, onto);
        ApplySectionLayout(order, side);
        SectionHost.UpdateLayout();
        if (onto is null) return;

        var area = AreaOf(_heldSection!);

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
        if (_cursorTaken)
        {
            _cursorTaken = false;
            Mouse.OverrideCursor = _cursorBefore;
        }
        if (!_sectionArmed) return;

        _sectionArmed = false;
        if (section is not null) section.Opacity = 1;
        if (_vm is not null) ApplySectionLayout(_vm.SectionOrder, _vm.SidePanelOnLeft);
        DragLayer.Children.Clear();
        _ghost = null;
        _landing = null;
        WindowRoot.LostMouseCapture -= SectionCaptureLost;
        WindowRoot.ReleaseMouseCapture();
    }
}
