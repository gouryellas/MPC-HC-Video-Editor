using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MpcHcVideoEditor.Views;

/// <summary>
/// The pointer shown while a section is held: the user's own arrow, with four
/// small arrows sliding out around it until they make a move symbol.
/// </summary>
internal static class MoveCursor
{
    /// <summary>The pointer part way through: 0 is just the arrow, 1 has all four arrows out.</summary>
    public static Cursor Frame(double t)
    {
        var picture = Picture(t, out var hotX, out var hotY);
        return ToCursor(picture, hotX, hotY);
    }

    private static BitmapSource Picture(double t, out int hotX, out int hotY)
    {
        var handle = LoadCursor(IntPtr.Zero, new IntPtr(ArrowId));
        var arrow = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var body = Body(arrow);

        if (GetIconInfo(handle, out var info))
        {
            DeleteObject(info.Mask);
            if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
        }

        // Sized from the pointer itself, so a larger one gets larger arrows.
        // A unit is one pixel of the standard 32px arrow, which stands 19 tall.
        var unit = body.Height / 19.0;
        var centre = new Point(body.X + body.Width / 2.0, body.Y + body.Height / 2.0);
        var reach = body.Height / 2.0 + 5.5 * unit;
        var half = reach + unit;

        var left = (int)Math.Floor(centre.X - half);
        var top = (int)Math.Floor(centre.Y - half);
        var size = Math.Min(255, (int)Math.Ceiling(half * 2) + 1);
        hotX = Math.Clamp(info.HotspotX - left, 0, size - 1);
        hotY = Math.Clamp(info.HotspotY - top, 0, size - 1);

        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var slid = reach - (1 - t) * 7 * unit;
            var pen = new Pen(Brushes.Black, unit) { LineJoin = PenLineJoin.Round };

            context.PushOpacity(Math.Min(1, t * 2.5));
            foreach (var way in new[] { new Vector(0, -1), new Vector(1, 0), new Vector(0, 1), new Vector(-1, 0) })
            {
                var tip = centre - new Vector(left, top) + way * slid;
                var back = tip - way * 4.5 * unit;
                var side = new Vector(-way.Y, way.X) * 3.8 * unit;

                var head = new StreamGeometry();
                using (var path = head.Open())
                {
                    path.BeginFigure(tip, isFilled: true, isClosed: true);
                    path.PolyLineTo(new[] { back + side, back - side }, isStroked: true, isSmoothJoin: false);
                }
                context.DrawGeometry(Brushes.White, pen, head);
            }
            context.Pop();

            // Drawn last, so an arrow on its way out never covers the pointer.
            context.DrawImage(arrow, new Rect(-left, -top, arrow.PixelWidth, arrow.PixelHeight));
        }

        var picture = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        return new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
    }

    /// <summary>The part of the pointer's picture that is solid: not its margins or shadow.</summary>
    private static Int32Rect Body(BitmapSource arrow)
    {
        var bgra = new FormatConvertedBitmap(arrow, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth, height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);

        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (pixels[(y * width + x) * 4 + 3] > 128)
                {
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }

        return right < 0
            ? new Int32Rect(0, 0, width, height)
            : new Int32Rect(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>Wraps the pixels up as a .cur file.</summary>
    private static Cursor ToCursor(BitmapSource picture, int hotX, int hotY)
    {
        var size = picture.PixelWidth;
        var rows = new byte[size * size * 4];
        picture.CopyPixels(rows, size * 4, 0);
        var mask = (size + 31) / 32 * 4 * size;

        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write((short)0); w.Write((short)2); w.Write((short)1);
        w.Write((byte)size); w.Write((byte)size); w.Write((byte)0); w.Write((byte)0);
        w.Write((short)hotX); w.Write((short)hotY);
        w.Write(40 + rows.Length + mask); w.Write(22);
        w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(rows.Length + mask); w.Write(0); w.Write(0); w.Write(0); w.Write(0);

        // Bitmaps in a cursor are stored bottom row first.
        for (var y = size - 1; y >= 0; y--) w.Write(rows, y * size * 4, size * 4);
        w.Write(new byte[mask]);

        w.Flush();
        stream.Position = 0;

        // Shown at its own size: stretching it to the system's would blur it.
        return new Cursor(stream, scaleWithDpi: false);
    }

    private const int ArrowId = 32512;

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public bool IsIcon;
        public int HotspotX;
        public int HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
