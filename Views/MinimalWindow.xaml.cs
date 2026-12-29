using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using MpcHcVideoEditor.Services;
using MpcHcVideoEditor.ViewModels;

namespace MpcHcVideoEditor.Views;

/// <summary>
/// Click-through overlay listing just the bookmarks, for when the video
/// covers the main window. Informational by default — it takes no input at
/// all; the X key (handled globally by the ViewModel) restores the full
/// window, and is live only while this window is actually showing, which is
/// what the "Press X" hint at the bottom of the card can therefore be trusted
/// to mean.
///
/// The card is click-through but for its timestamps, its scrollbar and the
/// buttons in its header, so the corner it sits in still works as if it were not there. See
/// the hit test. It never takes focus either way.
/// </summary>
public partial class MinimalWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;

    /// <summary>
    /// How much shorter than the monitor the card may grow, in DIPs.
    /// </summary>
    /// <remarks>
    /// The card takes as much height as the bookmark list needs until it is
    /// this far short of the screen, and only then does the list scroll. A
    /// fixed 300 px pane was the old behavior: it scrolled after nine rows and
    /// so hid the most recent bookmarks, which are the ones being worked on.
    /// </remarks>
    private const double ScreenHeightReserve = 100;

    /// <summary>Floor for the pane height on a very short screen.</summary>
    private const double MinPaneHeight = 200;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after,
                                            int x, int y, int cx, int cy, uint flags);

    /// <summary>
    /// Re-asserts top-most placement periodically.
    /// </summary>
    /// <remarks>
    /// <c>Topmost="True"</c> is not enough against a full-screened player.
    /// A player going full screen makes itself top-most too, and the most
    /// recent window to claim that band wins — so the overlay ended up
    /// underneath, even though it sat correctly above a merely maximized
    /// window. Re-claiming the band on a timer puts it back in front.
    /// </remarks>
    private readonly DispatcherTimer _topmostTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(700)
    };

    public MinimalWindow()
    {
        InitializeComponent();

        // Before the first Show, so the pane is never briefly the 300 px the
        // XAML declares. PositionInCorner re-applies it on every show, from the
        // monitor the player is actually on — which cannot be known here, since
        // there is no handle to ask about yet.
        ApplyPaneHeight(SystemParameters.WorkArea.Height);

        _topmostTimer.Tick += (_, _) => AssertTopmost();
        _autoLock.Tick += (_, _) => Latch(true);
        _scrollDrag.Tick += ScrollDrag_Tick;
        PreviewMouseLeftButtonDown += ScrollBlock_Press;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { AssertTopmost(); _topmostTimer.Start(); }
            else _topmostTimer.Stop();

            if (!IsVisible) SetHighlighting(false);

            HookWheel(IsVisible);
        };

        // The extended styles cannot be set before there is a handle to set
        // them on, and the lock can be set before the first Show.
        SourceInitialized += (_, _) =>
        {
            ApplyExtendedStyle();
            ShowLock();

            if (PresentationSource.FromVisual(this) is HwndSource source)
                source.AddHook(HitTest);
        };
    }

    private bool _locked = true;

    /// <summary>Where the user left it, or null for never dragged.</summary>
    private double? _droppedLeft;
    private double? _droppedTop;

    /// <summary>Raised after a drag, with the new position to remember.</summary>
    public event Action<double, double>? Moved;

    /// <summary>Raised when the lock is pressed, with the new state.</summary>
    public event Action<bool>? LockChanged;

    /// <summary>
    /// Raised when a remembered position has been given up as unreachable.
    /// </summary>
    public event Action? Dropped;

    /// <summary>
    /// Brings the card back onto the monitor it is on, if it is hanging off.
    /// </summary>
    /// <remarks>
    /// The card, not the window. The window is a full-height pane with the
    /// card parked at the top or bottom of it, so clamping the window would
    /// leave about a hundred pixels of vertical travel and the drag would
    /// feel broken. What has to stay on screen is the thing you can see.
    ///
    /// Called after every placement and at the end of every drag, so there
    /// is no route — a remembered position, a corner on a monitor that has
    /// gone, or a drag carried past the edge — that ends with the overlay
    /// somewhere nobody can look at it.
    /// </remarks>
    private void KeepOnScreen()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top)) return;
        if (Panel is not { ActualWidth: > 0, ActualHeight: > 0 }) return;

        var work = ScreenFit.WorkArea(this);
        if (work.Width <= 0 || work.Height <= 0) return;

        // Where the card itself sits, which is the window's corner plus
        // whatever the pane puts in front of it.
        var corner = Panel.TranslatePoint(new Point(0, 0), this);

        var left = Left + corner.X;
        var top = Top + corner.Y;

        var nudgeX = 0.0;
        var nudgeY = 0.0;

        if (left < work.Left) nudgeX = work.Left - left;
        else if (left + Panel.ActualWidth > work.Right)
            nudgeX = work.Right - (left + Panel.ActualWidth);

        if (top < work.Top) nudgeY = work.Top - top;
        else if (top + Panel.ActualHeight > work.Bottom)
            nudgeY = work.Bottom - (top + Panel.ActualHeight);

        if (nudgeX == 0 && nudgeY == 0) return;

        Left += nudgeX;
        Top += nudgeY;

        // Remembered as corrected, or the next show would put it back where
        // it could not be seen and correct it again.
        if (_droppedLeft is not null || _droppedTop is not null)
        {
            _droppedLeft = Left;
            _droppedTop = Top;
            Moved?.Invoke(Left, Top);
        }
    }

    /// <summary>
    /// Pins the card where it is, or lets it be picked up.
    /// </summary>
    /// <remarks>
    /// Unlocked it takes every click, which is what dragging needs.
    /// Locked it goes back to being click-through but for the timestamps,
    /// the scrollbar and the buttons — see the hit test below, because carving holes
    /// in a window is not something a window style can express.
    /// </remarks>
    public void SetLocked(bool locked, double? left, double? top)
    {
        _locked = locked;
        _droppedLeft = left;
        _droppedTop = top;

        ShowLock();
        IsHitTestVisible = true;
        ApplyExtendedStyle();
        Countdown();
    }

    /// <summary>How long the card sits unlocked and untouched before it locks.</summary>
    private static readonly TimeSpan AutoLock = TimeSpan.FromSeconds(5);

    private readonly DispatcherTimer _autoLock = new() { Interval = AutoLock };

    /// <summary>
    /// Starts, restarts or stops the wait before the card locks itself.
    /// </summary>
    /// <remarks>
    /// Unlocked, the card takes every click in the corner it occupies, so
    /// everything underneath it stops working — and the one thing somebody
    /// unlocks it to do, they are finished with in a second or two. Left
    /// unlocked is therefore nearly always forgotten rather than meant.
    ///
    /// Five seconds of nothing happening, counted from the unlock and again
    /// from each drop, and paused for the length of a drag: the wait is
    /// always five seconds of the card not being touched.
    /// </remarks>
    private void Countdown()
    {
        _autoLock.Stop();
        if (!_locked) _autoLock.Start();
    }

    /// <summary>The shackle shut, sitting square on the body.</summary>
    private const string Shut = "M5,7 V5.2 A3,3 0 0 1 11,5.2 V7";

    /// <summary>
    /// The shackle sprung: hinged at the right, swung up and right so it
    /// clears the body altogether.
    /// </summary>
    /// <remarks>
    /// The emoji's open padlock only leans its shackle a little off the
    /// body, which at 16 pixels is the same picture as the shut one. The
    /// gap is the whole message, so here it is a real gap.
    /// </remarks>
    private const string Open = "M10.6,7 V4 A3,3 0 0 1 16.6,4 V5.8";

    /// <summary>The padlock's own colours, which do not follow the theme.</summary>
    /// <remarks>
    /// Brass and steel, as the emoji had them. It is a picture of a padlock
    /// rather than an icon in the accent, and a padlock is those two colours
    /// wherever it is seen. Drawn rather than typed only so the open one can
    /// actually be open.
    /// </remarks>
    private static readonly Brush Brass = Frozen("#F2B848");
    private static readonly Brush Steel = Frozen("#C9CED4");

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void ShowLock()
    {
        if (LockShackle is not null && LockBody is not null)
        {
            LockShackle.Data = Geometry.Parse(_locked ? Shut : Open);
            LockShackle.Stroke = Steel;
            LockBody.Fill = Brass;
        }

        if (LockButton is not null)
        {
            LockButton.Tag = _locked ? "Unlock to move the overlay" : "Lock the overlay in place";
            LockButton.ToolTip = LockButton.Tag;
        }

        ShowDraggable();
    }

    /// <summary>How hard the card is blurred while it is being moved.</summary>
    private const double DragBlur = 9;

    /// <summary>
    /// Turns the card into a handle, or back into a card.
    /// </summary>
    /// <remarks>
    /// An unlocked card takes every click in the corner it occupies, and it
    /// stays unlocked until somebody says otherwise. A badge or a changed
    /// border is not enough for that: it has to be unmistakable at a glance
    /// and from across the room, because the cost of not noticing is a
    /// corner of the screen that silently stops working.
    ///
    /// So the card stops being a card. Its contents blur out of legibility,
    /// what is left says only "Drag to move", and the whole face becomes the
    /// handle. Nothing about that reads as a list of bookmarks somebody
    /// could be trying to use, which is the point: there is nothing to do
    /// here but move it or lock it.
    /// </remarks>
    private void ShowDraggable()
    {
        if (CardBody is not null)
            CardBody.Effect = _locked
                ? null
                : new System.Windows.Media.Effects.BlurEffect { Radius = DragBlur };

        if (DragFace is not null)
            DragFace.Visibility = _locked ? Visibility.Collapsed : Visibility.Visible;

        if (Panel is null) return;

        Panel.BorderBrush = _locked
            ? ThemeService.Brush(nameof(ThemePalette.BorderBrush))
            : ThemeService.Brush(nameof(ThemePalette.AccentBright));

        Panel.BorderThickness = new Thickness(_locked ? 1 : 2);
        Panel.Cursor = _locked ? null : Cursors.SizeAll;

        if (Panel.Effect is System.Windows.Media.Effects.DropShadowEffect shadow)
        {
            shadow.BlurRadius = _locked ? 12 : 22;
            shadow.ShadowDepth = _locked ? 0 : 4;
        }
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => Latch(!_locked);

    /// <summary>Sets the lock and tells everyone who needs to know.</summary>
    private void Latch(bool locked)
    {
        _locked = locked;
        if (!locked) SetHighlighting(false);
        ShowLock();
        ApplyExtendedStyle();
        Countdown();
        LockChanged?.Invoke(_locked);
    }

    /// <summary>
    /// How the card is moved: by telling Windows it is a title bar.
    /// </summary>
    /// <remarks>
    /// Two attempts came before this one, and both failed the same way —
    /// this window never activates, and nearly everything about dragging in
    /// Windows assumes a window that does.
    ///
    /// <c>DragMove</c> throws unless Windows agrees the button is down when
    /// it is called, which the press after an unlock often did not satisfy,
    /// so the first drag did nothing. Taking the mouse by hand fared worse:
    /// <c>SetCapture</c> is only granted to a foreground window, and this
    /// one is behind the player, so capture was refused on most presses —
    /// a drag that worked, then three that did not, then one that did.
    ///
    /// Answering the hit test with HTCAPTION asks for none of that. The card
    /// is a title bar while it is unlocked, and Windows runs its own move
    /// loop on it, exactly as it would for any window being dragged by its
    /// bar. Nothing here has to be told the button is down, and nothing has
    /// to be granted anything. The move loop announces itself at both ends
    /// (see WM_ENTERSIZEMOVE below), which is where the position is kept and
    /// where the wait before the auto-lock is paused and restarted.
    /// </remarks>
    private const int HtCaption = 2;

    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;

    /// <summary>
    /// Every way a title bar can be asked for the window menu, or for the
    /// maximize a double-click on one means.
    /// </summary>
    /// <remarks>
    /// All swallowed, because the card is only pretending to be a title
    /// bar. Move, Size and Minimize over a bookmark list do not apply, and
    /// Close takes the overlay away with no way back from where the
    /// pointer is — the menu opens under the cursor with Close a few
    /// pixels from it, so a second right-click lands on it and the card is
    /// simply gone.
    ///
    /// The single-click message alone was not enough: one right-click did
    /// nothing, as intended, and two in quick succession arrive as the
    /// double-click message instead, which went to DefWindowProc and
    /// opened the menu after all.
    /// </remarks>
    private static readonly int[] CaptionClicks =
    {
        0x00A4,   // WM_NCRBUTTONDOWN
        0x00A5,   // WM_NCRBUTTONUP
        0x00A6,   // WM_NCRBUTTONDBLCLK
        0x00A3,   // WM_NCLBUTTONDBLCLK — maximize, on a window that cannot
        0x007B,   // WM_CONTEXTMENU — whatever still asks after all that
    };

    private const int WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const int HtClient = 1;

    /// <summary>
    /// Answers the mouse per point rather than per window.
    /// </summary>
    /// <remarks>
    /// The card is click-through, always, with holes in it: the timestamps,
    /// which seek the player, the list's scrollbar and the buttons. Everything else
    /// goes to the video underneath, so the corner of the screen the card
    /// sits in still pauses and still seeks as if it were not there.
    ///
    /// Unlocked, the whole card takes the mouse instead — it has to, or
    /// there would be nothing to take hold of to drag it.
    ///
    /// HTTRANSPARENT is the per-point form of WS_EX_TRANSPARENT: Windows
    /// carries on looking for a window underneath, including one belonging
    /// to the player.
    /// </remarks>
    private IntPtr HitTest(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Windows is about to move the card, and will say so again when it
        // has finished. Held is not idle, so the wait stops for the length
        // of it.
        if (msg == WmEnterSizeMove)
        {
            _autoLock.Stop();
            return IntPtr.Zero;
        }

        if (msg == WmExitSizeMove)
        {
            _droppedLeft = Left;
            _droppedTop = Top;

            // Windows lets a window be dragged off the edge; the card is
            // pulled back before the position is kept, so what is saved is
            // somewhere it can be seen.
            KeepOnScreen();

            Moved?.Invoke(Left, Top);

            // Let go of, not finished with: the five seconds start again.
            Countdown();
            return IntPtr.Zero;
        }

        if (!_locked && Array.IndexOf(CaptionClicks, msg) >= 0)
        {
            handled = true;
            return IntPtr.Zero;
        }

        if (msg != WmNcHitTest) return IntPtr.Zero;

        if (!_locked)
        {
            // The buttons stay buttons, or there is no way to put the card
            // down again. Everything else is the handle.
            handled = true;
            return new IntPtr(OverButtons(lParam) ? HtClient : HtCaption);
        }

        // Highlighting, the whole card takes the mouse: for its rows, and for
        // the bullseye to show.
        if (OverButtons(lParam) || (_highlighting ? OverCard(lParam) : OverControl(lParam)))
        {
            handled = true;
            return new IntPtr(HtClient);
        }

        handled = true;
        return new IntPtr(HtTransparent);
    }

    /// <summary>
    /// Whether this element, or one it sits in, is a timestamp.
    /// </summary>
    /// <remarks>
    /// A Tag holding a time is what <see cref="Timestamp_Click"/> acts on,
    /// so it is what this asks about too.
    /// </remarks>
    private static bool Seekable(DependencyObject? from)
    {
        for (var at = from; at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is FrameworkElement { Tag: double }) return true;

        return false;
    }

    /// <summary>Whether this element is part of a scrollbar.</summary>
    private static bool Scrolls(DependencyObject? from)
    {
        for (var at = from; at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is ScrollBar) return true;

        return false;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    /// <summary>Follows the pointer while the scroll block is held.</summary>
    private readonly DispatcherTimer _scrollDrag = new(DispatcherPriority.Input)
    {
        Interval = TimeSpan.FromMilliseconds(15)
    };

    private Track? _dragTrack;
    private double _dragFromY;
    private double _dragFromOffset;

    /// <summary>
    /// Drags the list by its scroll block without capturing the mouse.
    /// </summary>
    /// <remarks>
    /// The block's own drag needs capture, which a window that never
    /// activates cannot count on (see the note on dragging the card above).
    /// So the press is taken here, and the pointer and button are read
    /// directly until the button comes up.
    /// </remarks>
    private void ScrollBlock_Press(object sender, MouseButtonEventArgs e)
    {
        var at = e.OriginalSource as DependencyObject;
        while (at is not null and not Thumb) at = VisualTreeHelper.GetParent(at);

        if (at is not Thumb thumb || VisualTreeHelper.GetParent(thumb) is not Track track)
            return;

        if (!GetCursorPos(out var cursor)) return;

        _dragTrack = track;
        _dragFromY = PointFromScreen(new Point(cursor.X, cursor.Y)).Y;
        _dragFromOffset = ListScroll.VerticalOffset;
        _scrollDrag.Start();
        e.Handled = true;
    }

    private void ScrollDrag_Tick(object? sender, EventArgs e)
    {
        // The physical button, so a left-handed mouse is the other one.
        var button = SystemParameters.SwapButtons ? 0x02 : 0x01;

        if (_dragTrack is null || (GetAsyncKeyState(button) & 0x8000) == 0
            || !IsVisible || !GetCursorPos(out var cursor))
        {
            _scrollDrag.Stop();
            _dragTrack = null;
            return;
        }

        var moved = PointFromScreen(new Point(cursor.X, cursor.Y)).Y - _dragFromY;

        ListScroll.ScrollToVerticalOffset(
            _dragFromOffset + _dragTrack.ValueFromDistance(0, moved));
    }

    private const int WhMouseLl = 14;
    private const int WmMouseWheel = 0x020A;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    /// <summary>Held in a field so it outlives the hook that calls it.</summary>
    private HookProc? _wheelProc;
    private IntPtr _wheelHook;

    /// <summary>
    /// Watches the wheel while the card is showing.
    /// </summary>
    /// <remarks>
    /// The hit test cannot do this. It passes a point through for the wheel
    /// and the click alike, and the card has to scroll under the pointer
    /// while its clicks still reach the video.
    /// </remarks>
    private void HookWheel(bool on)
    {
        if (on && _wheelHook == IntPtr.Zero)
        {
            _wheelProc ??= WheelHook;
            _wheelHook = SetWindowsHookEx(WhMouseLl, _wheelProc, GetModuleHandle(null), 0);
        }
        else if (!on && _wheelHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_wheelHook);
            _wheelHook = IntPtr.Zero;
        }
    }

    private IntPtr WheelHook(int code, IntPtr wParam, IntPtr lParam)
    {
        // Every mouse move on the machine comes through here, so anything
        // that is not wanted leaves at once.
        if (code >= 0 && TakeRightClick((int)wParam)) return 1;

        if (code >= 0 && (int)wParam == WmMouseWheel && ScrollByWheel(lParam))
            return 1;

        return CallNextHookEx(_wheelHook, code, wParam, lParam);
    }

    /// <summary>
    /// Scrolls the list if the wheel turned over the card. False leaves the
    /// wheel to whatever is underneath.
    /// </summary>
    private bool ScrollByWheel(IntPtr data)
    {
        if (ListScroll.ScrollableHeight <= 0) return false;

        // MSLLHOOKSTRUCT: the point, then the turn in the high word of the
        // next field.
        var screen = new Point(Marshal.ReadInt32(data, 0), Marshal.ReadInt32(data, 4));
        var turn = (short)(Marshal.ReadInt32(data, 8) >> 16);

        var at = Panel.PointFromScreen(screen);
        if (at.X < 0 || at.Y < 0 || at.X > Panel.ActualWidth || at.Y > Panel.ActualHeight)
            return false;

        // 48 a notch, what a ScrollViewer moves by itself.
        ListScroll.ScrollToVerticalOffset(ListScroll.VerticalOffset - turn * 48.0 / 120);
        return true;
    }

    /// <summary>The screen point packed into lParam.</summary>
    /// <remarks>
    /// Low and high words, read signed: a point on a monitor left of the
    /// primary one is negative, and read unsigned it lands nowhere.
    /// </remarks>
    private static Point ScreenPoint(IntPtr lParam)
    {
        var packed = lParam.ToInt32();
        return new Point((short)(packed & 0xFFFF), (short)(packed >> 16));
    }

    /// <summary>Whether a screen point lands on the lock.</summary>
    /// <summary>Whether a screen point lands on either of the card's buttons.</summary>
    private bool OverButtons(IntPtr lParam) =>
        Over(LockButton, lParam) || Over(UndoButton, lParam) || Over(RestoreButton, lParam)
        || Over(CancelInsertButton, lParam) || Over(HighlightButton, lParam)
        || Over(ClearHighlightsButton, lParam) || Over(SelectHighlightsButton, lParam);

    /// <summary>Whether a screen point lands on any of the card's buttons.</summary>
    /// <remarks>
    /// Asked of each in turn rather than of the header as a whole: between
    /// and around them the card is click-through like the rest of it, and
    /// a band across the top that swallowed clicks would be a strip of the
    /// video that stopped working.
    /// </remarks>
    private static bool Over(FrameworkElement? button, IntPtr lParam)
    {
        if (button is null || !button.IsVisible) return false;

        try
        {
            var at = button.PointFromScreen(ScreenPoint(lParam));

            // A little larger than the glyph: it is a dozen pixels across
            // and the thing somebody is aiming at on a card that otherwise
            // is not there as far as the mouse is concerned.
            const double reach = 6;

            return at.X >= -reach && at.Y >= -reach
                && at.X <= button.ActualWidth + reach
                && at.Y <= button.ActualHeight + reach;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Whether a screen point lands on a timestamp or the scrollbar.</summary>
    /// <remarks>
    /// Asked of the visual tree rather than of a list kept alongside it:
    /// the rows come and go with the bookmarks, and a list would be a
    /// second thing to keep in step with them.
    /// </remarks>
    private bool OverControl(IntPtr lParam)
    {
        try
        {
            var at = PointFromScreen(ScreenPoint(lParam));
            var hit = VisualTreeHelper.HitTest(this, at);

            return hit is not null
                && (Seekable(hit.VisualHit) || Scrolls(hit.VisualHit));
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes the window's extended styles for the
    /// card. A no-op until there is a handle; SourceInitialized calls it
    /// again once there is.
    /// </summary>
    /// <remarks>
    /// WS_EX_NOACTIVATE keeps the window from taking focus; WS_EX_TOOLWINDOW
    /// keeps it out of Alt+Tab. Both hold whether or not the card is
    /// clickable. Only WS_EX_TRANSPARENT — pass clicks through to whatever is
    /// underneath — moves.
    /// </remarks>
    private void ApplyExtendedStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // WS_EX_TRANSPARENT is all or nothing, and the lock has to stay
        // reachable on a card that is otherwise passing clicks through. So
        // the window is never transparent as a style, and the hit test
        // answers per point instead — see the hook below.
        var style = (GetWindowLong(hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow)
                    & ~WsExTransparent;

        SetWindowLong(hwnd, GwlExStyle, style);
    }

    /// <summary>
    /// Seeks the player to a clicked timestamp. Only ever reached while the
    /// overlay is clickable, since nothing is hit-tested otherwise.
    /// </summary>
    /// <remarks>
    /// The time is carried on Tag, bound per-instance to StartSeconds or
    /// EndSeconds in the row template — the same arrangement the main window's
    /// timestamp hyperlinks use. Handled on button-up rather than button-down
    /// so that a press which drifts off the text before release does not seek.
    ///
    /// A plain TextBlock, not a Hyperlink as in the main window: a Hyperlink
    /// takes focus when clicked, and focus is the one thing this window must
    /// not take.
    /// </remarks>
    private void Timestamp_Click(object sender, MouseButtonEventArgs e)
    {
        // Highlighting, a click on a time is a click on its row.
        if (_highlighting) return;

        if (sender is FrameworkElement { Tag: double seconds }
            && DataContext is MainViewModel vm)
        {
            vm.SeekToTimeCommand.Execute(seconds);
            e.Handled = true;
        }
    }

    /// <summary>Re-claims the top-most band without taking focus.</summary>
    private void AssertTopmost()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        // Toggling the WPF property alone does not re-order against another
        // process that has since claimed top-most; SetWindowPos does.
        Topmost = true;
        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>
    /// Parks the overlay in the top-right corner.
    /// </summary>
    /// <remarks>
    /// Retained for callers that do not care which corner. Prefer
    /// <see cref="PositionInCorner"/>.
    /// </remarks>
    public void PositionTopRight() => PositionInCorner(OverlayCorner.TopRight);

    /// <summary>
    /// Parks the overlay in the requested corner of the primary screen and
    /// sizes its pane to that screen.
    /// </summary>
    /// <remarks>
    /// Uses the full screen bounds, not the work area: over a full-screened
    /// player there is no taskbar to avoid, and the work area would leave the
    /// overlay floating oddly inset.
    ///
    /// The pane is the same near-screen height whichever corner is asked for;
    /// what changes is the edge the card is aligned to inside it. That is also
    /// why the bottom corners can work from the height just applied instead of
    /// forcing a layout pass to read <see cref="FrameworkElement.ActualHeight"/>
    /// — the pane's height no longer depends on its content.
    /// </remarks>
    public void PositionInCorner(OverlayCorner corner)
    {
        const double margin = 16;

        // Dragged, and so no longer a corner's business. Re-parking it on
        // every show would make the setting look broken: the card would
        // jump back the moment the player was focused again.
        //
        // Unless where it was dropped is nowhere any more. A second monitor
        // unplugged, a screen that changed resolution, or a drag that ended
        // past the edge all leave a remembered position that is off every
        // screen there is — and the card then shows up perfectly, out of
        // sight, which reads as the overlay having stopped working.
        if (_droppedLeft is { } x && _droppedTop is { } y
            && ScreenFit.IsOnScreen(x, y, Width, Height))
        {
            ApplyPaneHeight(ScreenFit.WorkAreaBeside(
                AnchorWindowProvider?.Invoke() ?? IntPtr.Zero, this).Height);

            Left = x;
            Top = y;

            // Measured against the card rather than the saved figures: a
            // position that is mostly on screen still has to end with all
            // of the card on it.
            KeepOnScreen();
            return;
        }

        // Somewhere unreachable is the same as never having been dragged:
        // forgotten, so the corner has it again and it comes back on screen
        // by itself rather than needing the settings file edited.
        if (_droppedLeft is not null || _droppedTop is not null)
        {
            _droppedLeft = null;
            _droppedTop = null;
            Dropped?.Invoke();
        }

        // The monitor the player is on, not the primary one. The overlay exists
        // to sit in the corner of the video, and on a second screen it was
        // appearing in the corner of a different display entirely.
        //
        // The work area rather than the whole monitor, so a bottom corner is
        // above the taskbar instead of behind it. During fullscreen playback
        // that costs the overlay the taskbar's height of travel towards the
        // edge, which is a corner either way.
        var anchor = IntPtr.Zero;
        try { anchor = AnchorWindowProvider?.Invoke() ?? IntPtr.Zero; }
        catch { /* provider failure just means "use the primary monitor" */ }

        var screen = ScreenFit.WorkAreaBeside(anchor, this);

        // Re-applied on every show rather than only at construction, so moving
        // the player to a differently-sized monitor is picked up.
        var paneHeight = ApplyPaneHeight(screen.Height);

        var left = corner is OverlayCorner.TopLeft or OverlayCorner.BottomLeft;
        Left = left ? screen.Left + margin : screen.Right - Width - margin;

        var top = corner is OverlayCorner.TopLeft or OverlayCorner.TopRight;

        // Anchoring the card to the same edge the pane is parked against is
        // what makes it read as sitting in the corner; left to stretch, it
        // would fill the whole pane instead of hugging the list.
        Panel.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;

        Top = top ? screen.Top + margin : screen.Bottom - paneHeight - margin;

        // The corner is worked out from the monitor the player is on, which
        // is right until the player is on a monitor that has just gone. The
        // last word either way.
        KeepOnScreen();
    }

    /// <summary>
    /// The window to follow — the player's, so the overlay appears on the same
    /// monitor as the video. Null, or a provider that cannot answer, puts it on
    /// the primary monitor as before.
    /// </summary>
    public Func<IntPtr>? AnchorWindowProvider { get; set; }

    /// <summary>
    /// Sizes the pane so the card inside it can reach the screen height less
    /// <see cref="ScreenHeightReserve"/>. Returns the height applied.
    /// </summary>
    /// <remarks>
    /// The card is inset by its own margin — room for the drop shadow, which
    /// would otherwise be clipped at the pane edge — so the pane has to be that
    /// much taller than the card is allowed to grow.
    ///
    /// Only ever grows the layer in practice: the value comes from the monitor,
    /// so a repeat show sets the same number and WPF makes it a no-op.
    /// </remarks>
    private double ApplyPaneHeight(double screenHeight)
    {
        var shadowInset = Panel.Margin.Top + Panel.Margin.Bottom;
        var height = Math.Max(MinPaneHeight,
                              screenHeight - ScreenHeightReserve + shadowInset);
        Height = height;
        return height;
    }

    /// <summary>
    /// Sets the panel's background opacity, 0.3–1.0. Fully opaque by default.
    /// </summary>
    /// <remarks>
    /// Applied to the inner <see cref="Border"/>, not to the window: the
    /// window itself is transparent by design, and lowering
    /// <see cref="UIElement.Opacity"/> on it would fade the text along with
    /// the backing, making a dim overlay unreadable rather than merely
    /// unobtrusive.
    ///
    /// The color matches the Background in XAML, so the default value here
    /// repaints the panel exactly as designed rather than subtly shifting it.
    /// </remarks>
    public void SetBackgroundOpacity(double opacity)
    {
        if (Content is not Border border) return;

        border.Background = new SolidColorBrush(
            Color.FromArgb((byte)(Math.Clamp(opacity, 0.3, 1.0) * 255), 0x14, 0x14, 0x14));
    }
}
