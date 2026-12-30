using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MpcHcVideoEditor.Views;

/// <summary>
/// The pointer shown while a section is held: the arrow turning into an open
/// hand. Windows has no such hand, so every frame is drawn here.
/// </summary>
internal static class GrabHandCursor
{
    // Drawn on a 32-unit square. The hot spot stays on this point in every
    // frame: the arrow's tip at the start, the middle of the palm at the end.
    private const int Hot = 11;
    private const int Points = 96;

    /// <summary>Clockwise from the tip.</summary>
    private static readonly Point[] Arrow =
    {
        new(0, 0), new(11.8, 12), new(6.6, 12), new(9, 17.5), new(6.3, 18.7), new(3.8, 13), new(0, 16.5)
    };

    /// <summary>Clockwise from the top of the middle finger.</summary>
    private static readonly Point[] Hand =
    {
        new(-.5, -9.5), new(1, -9), new(1.6, -7.5), new(1.8, -6.5), new(2.6, -8), new(4, -8), new(4.9, -6.6),
        new(5.1, -5), new(6, -6), new(7.4, -6), new(8.3, -4.5), new(8, 1), new(6.5, 5), new(5.5, 8.5),
        new(-2, 8.5), new(-3.5, 5.5), new(-6, 3), new(-8.5, 0), new(-9, -1.6), new(-8, -3), new(-6.5, -3),
        new(-4.8, -1), new(-5, -6.5), new(-4.1, -8), new(-2.7, -8), new(-1.8, -7), new(-1.5, -9)
    };

    /// <summary>The lines between the fingers.</summary>
    private static readonly (Point From, Point To)[] Creases =
    {
        (new(-1.8, -7), new(-1.7, -1)), (new(1.8, -6.5), new(1.7, -1)), (new(5.1, -5), new(4.9, -.5))
    };

    /// <summary>The pointer part way from arrow (0) to hand (1).</summary>
    public static Cursor Frame(double t, double scale)
    {
        var outline = t >= 1 ? Hand : Between(Around(Arrow), Around(Hand), t);
        var size = (int)Math.Round(32 * scale);

        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(size / 32.0, size / 32.0));
            context.PushTransform(new TranslateTransform(Hot, Hot));

            var shape = new StreamGeometry();
            using (var path = shape.Open())
            {
                path.BeginFigure(outline[0], isFilled: true, isClosed: true);
                path.PolyLineTo(outline.Skip(1).ToList(), isStroked: true, isSmoothJoin: true);
            }
            var pen = new Pen(Brushes.Black, 1.1) { LineJoin = PenLineJoin.Round };
            context.DrawGeometry(Brushes.White, pen, shape);

            // The fingers only part once the outline is nearly a hand.
            if (t > .6)
            {
                context.PushOpacity(Math.Min(1, (t - .6) / .4));
                foreach (var (from, to) in Creases) context.DrawLine(new Pen(Brushes.Black, 1), from, to);
            }
        }

        var picture = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        return ToCursor(new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0), size, scale);
    }

    /// <summary>Evenly spaced points round an outline, so two can be blended.</summary>
    private static Point[] Around(Point[] corners)
    {
        var lengths = corners.Select((c, i) => (corners[(i + 1) % corners.Length] - c).Length).ToArray();
        var total = lengths.Sum();
        var result = new Point[Points];
        double passed = 0;

        for (int k = 0, side = 0; k < Points; k++)
        {
            var at = total * k / Points;
            while (passed + lengths[side] < at) passed += lengths[side++];
            var next = corners[(side + 1) % corners.Length];
            result[k] = corners[side] + (next - corners[side]) * ((at - passed) / lengths[side]);
        }

        return result;
    }

    private static Point[] Between(Point[] from, Point[] to, double t) =>
        from.Select((p, i) => p + (to[i] - p) * t).ToArray();

    /// <summary>Wraps the pixels up as a .cur file.</summary>
    private static Cursor ToCursor(BitmapSource picture, int size, double scale)
    {
        var rows = new byte[size * size * 4];
        picture.CopyPixels(rows, size * 4, 0);
        var mask = (size + 31) / 32 * 4 * size;
        var hot = (short)Math.Round(Hot * scale);

        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write((short)0); w.Write((short)2); w.Write((short)1);
        w.Write((byte)size); w.Write((byte)size); w.Write((byte)0); w.Write((byte)0);
        w.Write(hot); w.Write(hot);
        w.Write(40 + rows.Length + mask); w.Write(22);
        w.Write(40); w.Write(size); w.Write(size * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(rows.Length + mask); w.Write(0); w.Write(0); w.Write(0); w.Write(0);

        // Bitmaps in a cursor are stored bottom row first.
        for (var y = size - 1; y >= 0; y--) w.Write(rows, y * size * 4, size * 4);
        w.Write(new byte[mask]);

        w.Flush();
        stream.Position = 0;
        return new Cursor(stream, scaleWithDpi: true);
    }
}
