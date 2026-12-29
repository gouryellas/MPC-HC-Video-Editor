using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.ViewModels;

namespace MpcHcVideoEditor.Views;

/// <summary>
/// Highlight mode: the pointer is a bullseye over the card, and a click on a
/// pair's row puts a yellow box round it or takes it off. The bullseye button,
/// a right click or Esc ends it.
/// </summary>
/// <remarks>
/// While it is on the whole card takes the mouse, timestamps included, which
/// highlight instead of seeking. The video beside the card works as usual,
/// except for the right click, which is this mode's way out.
/// </remarks>
public partial class MinimalWindow
{
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int VkEscape = 0x1B;

    private bool _highlighting;

    /// <summary>The right button's release still has to be swallowed.</summary>
    private bool _swallowRightUp;
    private bool _swallowEscapeUp;

    private HookProc? _keyProc;
    private IntPtr _keyHook;

    private static Cursor? _bullseye;

    private void Highlight_Click(object sender, RoutedEventArgs e) => SetHighlighting(!_highlighting);

    private void SetHighlighting(bool on)
    {
        if (on == _highlighting) return;

        // An unlocked card is a drag handle, with no rows to click.
        if (on && !_locked) Latch(true);

        _highlighting = on;
        HighlightButton.Tag = on ? "on" : null;

        if (on)
        {
            Cursor = _bullseye ??= Bullseye();
            ForceCursor = true;

            _keyProc ??= KeyHook;
            if (_keyHook == IntPtr.Zero)
                _keyHook = SetWindowsHookEx(WhKeyboardLl, _keyProc, GetModuleHandle(null), 0);
        }
        else
        {
            ForceCursor = false;
            ClearValue(CursorProperty);

            // Kept until the release has been seen, so the player never gets
            // half of an Esc.
            if (!_swallowEscapeUp) UnhookKeys();
        }

        Mouse.UpdateCursor();
    }

    private void UnhookKeys()
    {
        _swallowEscapeUp = false;
        if (_keyHook == IntPtr.Zero) return;

        UnhookWindowsHookEx(_keyHook);
        _keyHook = IntPtr.Zero;
    }

    /// <summary>
    /// Esc, caught before the player sees it: the player has the focus, and
    /// its own Esc would leave fullscreen. Only hooked while the mode is on.
    /// </summary>
    private IntPtr KeyHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && Marshal.ReadInt32(lParam) == VkEscape)
        {
            if ((int)wParam == WmKeyDown && (_highlighting || _swallowEscapeUp))
            {
                _swallowEscapeUp = true;
                Dispatcher.BeginInvoke(() => SetHighlighting(false));
                return 1;
            }

            if ((int)wParam == WmKeyUp && _swallowEscapeUp)
            {
                Dispatcher.BeginInvoke(UnhookKeys);
                return 1;
            }
        }

        return CallNextHookEx(_keyHook, code, wParam, lParam);
    }

    /// <summary>
    /// The right click that ends the mode, wherever it lands, kept from the
    /// player so it does not open its menu. True if this press was that.
    /// </summary>
    private bool TakeRightClick(int message)
    {
        if (message == WmRButtonDown && _highlighting)
        {
            _swallowRightUp = true;
            Dispatcher.BeginInvoke(() => SetHighlighting(false));
            return true;
        }

        if (message == WmRButtonUp && _swallowRightUp)
        {
            _swallowRightUp = false;
            return true;
        }

        return false;
    }

    private void Row_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_highlighting) return;

        if (sender is FrameworkElement { DataContext: Bookmark bookmark }
            && DataContext is MainViewModel vm)
            vm.ToggleHighlight(bookmark);

        e.Handled = true;
    }

    /// <summary>Whether a screen point lands on the card.</summary>
    private bool OverCard(IntPtr lParam) => Over(Panel, lParam);

    /// <summary>
    /// A red and white target with its hot spot in the middle, built as the
    /// bytes of a .cur file.
    /// </summary>
    private static Cursor Bullseye()
    {
        const int size = 32;
        var centre = new Point(size / 2.0, size / 2.0);

        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1), centre, 13, 13);
            dc.DrawEllipse(Brushes.Red, null, centre, 10.5, 10.5);
            dc.DrawEllipse(Brushes.White, null, centre, 7, 7);
            dc.DrawEllipse(Brushes.Red, null, centre, 3.5, 3.5);
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);

        const int stride = size * 4;
        var pixels = new byte[stride * size];
        new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, stride, 0);

        // The transparency mask the format still requires, unused with alpha.
        var mask = new byte[size * 4];

        var file = new MemoryStream();
        var w = new BinaryWriter(file);

        // Directory: a cursor, one image.
        w.Write((short)0); w.Write((short)2); w.Write((short)1);
        w.Write((byte)size); w.Write((byte)size); w.Write((byte)0); w.Write((byte)0);
        w.Write((short)(size / 2)); w.Write((short)(size / 2));
        w.Write(40 + pixels.Length + mask.Length);
        w.Write(22);

        // Bitmap header; the height counts the pixels and the mask.
        w.Write(40); w.Write(size); w.Write(size * 2);
        w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(pixels.Length + mask.Length);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0);

        // Bottom row first.
        for (var y = size - 1; y >= 0; y--) w.Write(pixels, y * stride, stride);
        w.Write(mask);

        file.Position = 0;
        return new Cursor(file);
    }
}
