using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.IO;
using System.Globalization;

namespace Nexaflow.Tests.Visuals;

/// <summary>
/// Avalonia's own brushes and outlines as the medium's handles, and back — what a test building a layout by hand, or asking what one
/// drew, says them as. The medium hands out one ink for one brush, so an ink a test makes from a brush is the same ink a builder
/// made from it, and comparing the two compares the brushes.
/// </summary>
internal static class AvaloniaHandles
{
    /// <summary>The medium everything a test lays here is laid in.</summary>
    public static AvaloniaMedium Medium => AvaloniaMedium.OnThisThread;

    /// <summary>A brush as the medium's ink.</summary>
    public static LayoutInk Ink(this IBrush brush) => Medium.Ink(brush);

    /// <summary>An outline as the medium's shape.</summary>
    public static LayoutShape Shape(this SKPath path) => AvaloniaShape.Of(path);

    /// <summary>A shape the medium made, as the geometry Avalonia draws.</summary>
    public static Geometry Geometry(this LayoutShape shape) => ((AvaloniaShape)shape).Geometry;

    /// <summary>
    /// A picture's pixels, blue, green, red and alpha a byte each, row by row: alpha multiplied into the colours as Avalonia draws them, or,
    /// where <paramref name="premultiplied"/> is false, taken back out — each colour as it stands on its own.
    /// </summary>
    public static byte[] Bgra(this Bitmap picture, bool premultiplied = true)
    {
        // A picture drawn here is read back as the PNG it saves as: a rendered target hands out no pixels of its own.
        if (picture is RenderTargetBitmap)
        {
            using var saved = new Bitmap(new MemoryStream(picture.Png()));
            return saved.Bgra(premultiplied);
        }

        var size = picture.PixelSize;
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            picture.CopyPixels(new PixelRect(size), pinned.AddrOfPinnedObject(), pixels.Length, stride);
        }
        finally
        {
            pinned.Free();
        }

        if (picture.Format == PixelFormats.Rgba8888)
            for (var at = 0; at < pixels.Length; at += 4) (pixels[at], pixels[at + 2]) = (pixels[at + 2], pixels[at]);

        if (!premultiplied && picture.AlphaFormat != AlphaFormat.Unpremul)
            for (var at = 0; at < pixels.Length; at += 4)
            {
                var alpha = pixels[at + 3];
                if (alpha is 0 or 255) continue;
                for (var colour = 0; colour < 3; colour++) pixels[at + colour] = (byte)Math.Min(255, (pixels[at + colour] * 255 + (alpha / 2)) / alpha);
            }

        return pixels;
    }

    /// <summary>What <paramref name="draw"/> draws, as a picture <paramref name="width"/> by <paramref name="height"/> pixels, at <paramref name="dpi"/>.</summary>
    public static RenderTargetBitmap Drawn(int width, int height, Action<DrawingContext> draw, double dpi = 96)
    {
        var picture = new RenderTargetBitmap(new PixelSize(width, height), new Vector(dpi, dpi));
        using (var dc = picture.CreateDrawingContext()) draw(dc);
        return picture;
    }

    /// <summary>The outline a shape draws, written as SVG path data — what two outlines are compared by.</summary>
    public static string Outline(this LayoutShape shape) => ((AvaloniaShape)shape).Path.ToSvgPathData();

    /// <summary>Whether a shape's outline bends anywhere: a curve among its segments.</summary>
    public static bool Curves(this LayoutShape shape)
    {
        using var segments = ((AvaloniaShape)shape).Path.CreateRawIterator();
        var points = new SKPoint[4];
        for (var verb = segments.Next(points); verb != SKPathVerb.Done; verb = segments.Next(points))
            if (verb is SKPathVerb.Quad or SKPathVerb.Conic or SKPathVerb.Cubic) return true;

        return false;
    }

    /// <summary>Points along a shape's outline, each of its runs walked a unit at a time to its end — its curves flattened into straight steps.</summary>
    public static Point[] Points(this LayoutShape shape)
    {
        var points = new List<Point>();
        using var measure = new SKPathMeasure(((AvaloniaShape)shape).Path, forceClosed: false);
        do
        {
            var length = measure.Length;
            for (var at = 0f; at < length; at += 1)
                if (measure.GetPosition(at, out var point)) points.Add(new Point(point.X, point.Y));
            if (measure.GetPosition(length, out var end)) points.Add(new Point(end.X, end.Y));
        }
        while (measure.NextContour());

        return [.. points];
    }

    /// <summary>A picture as the PNG it is saved as.</summary>
    public static byte[] Png(this Bitmap picture)
    {
        using var written = new MemoryStream();
        picture.Save(written);
        return written.ToArray();
    }

    /// <summary>
    /// The picture at <paramref name="path"/> in shades of grey, a byte to a pixel row by row, laid over white as it is printed and each colour
    /// weighted as the eye weighs it — what a test reading a reference rendering back reads.
    /// </summary>
    public static (byte[] Grey, int Width, int Height) Grey(string path)
    {
        using var picture = new Bitmap(path);
        var (width, height) = (picture.PixelSize.Width, picture.PixelSize.Height);
        var colour = picture.Bgra(premultiplied: false);
        var grey = new byte[width * height];
        for (var at = 0; at < grey.Length; at++)
        {
            var (b, g, r, a) = (colour[at * 4], colour[(at * 4) + 1], colour[(at * 4) + 2], colour[(at * 4) + 3] / 255.0);
            grey[at] = (byte)Math.Round((((0.114 * b) + (0.587 * g) + (0.299 * r)) * a) + (255 * (1 - a)));
        }

        return (grey, width, height);
    }

    /// <summary>What <paramref name="visual"/> draws of its own — not its children's — recorded, in its own frame, as the renderer asks it.</summary>
    public static DrawingGroup OwnDrawing(this Visual visual)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open()) visual.Render(dc);
        return drawing;
    }

    /// <summary>
    /// What each of <paramref name="visuals"/> paints of itself — not its children — every one in its own frame, over one another on a clear
    /// picture <paramref name="size"/>: four bytes a pixel, premultiplied, a pixel nothing painted clear. What a test asks of a visual that paints
    /// with Skia, whose painting a recorded drawing cannot hold. <paramref name="around"/> pixels more stand on every side, the frame moved in by
    /// as many, so what is painted past the visual's own edge shows too.
    /// </summary>
    public static (byte[] Bgra, int Width, int Height) OwnPixels(Size size, IEnumerable<Visual> visuals, int around = 0)
    {
        var (wide, tall) = (Math.Max(1, (int)Math.Ceiling(size.Width)) + 2 * around, Math.Max(1, (int)Math.Ceiling(size.Height)) + 2 * around);
        using var picture = Drawn(wide, tall, dc =>
        {
            using (dc.PushTransform(Matrix.CreateTranslation(around, around)))
                foreach (var visual in visuals) visual.Render(dc);
        });

        return (picture.Bgra(), wide, tall);
    }

    /// <summary>The box round every pixel that differs between two pictures <paramref name="width"/> wide — null where none does.</summary>
    public static PixelRect? Changed(byte[] before, byte[] after, int width)
    {
        var (left, top, right, bottom) = (int.MaxValue, int.MaxValue, -1, -1);
        for (var at = 0; at + 3 < Math.Min(before.Length, after.Length); at += 4)
        {
            if (before.AsSpan(at, 4).SequenceEqual(after.AsSpan(at, 4))) continue;

            var (x, y) = (at / 4 % width, at / 4 / width);
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }

        return right < 0 ? null : new PixelRect(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>The box round every pixel painted at all on a clear picture <paramref name="width"/> wide — null where nothing is.</summary>
    public static PixelRect? Inked(byte[] bgra, int width) => Changed(new byte[bgra.Length], bgra, width);

    /// <summary>
    /// How much a shape covers: each of its outlines walked a unit at a time and the polygon that makes measured, the areas of
    /// outlines that do not overlap — modules, bars, letters' strokes — added together.
    /// </summary>
    public static double Area(this LayoutShape shape) => ((AvaloniaShape)shape).Path.Area();

    /// <summary>How much an outline covers, as <see cref="Area(LayoutShape)"/> measures it.</summary>
    public static double Area(this SKPath path)
    {
        var area = 0.0;
        using var measure = new SKPathMeasure(path, forceClosed: true);
        do
        {
            var length = measure.Length;
            if (length <= 0) continue;

            var outline = new List<SKPoint>();
            for (var at = 0f; at < length; at += 0.25f)
                if (measure.GetPosition(at, out var point)) outline.Add(point);

            var twice = 0.0;
            for (var at = 0; at < outline.Count; at++)
            {
                var (from, to) = (outline[at], outline[(at + 1) % outline.Count]);
                twice += ((double)from.X * to.Y) - ((double)to.X * from.Y);
            }

            area += Math.Abs(twice) / 2;
        }
        while (measure.NextContour());

        return area;
    }

    /// <summary>A matrix written as its six numbers, the culture's own way of writing a number set aside.</summary>
    public static string Said(this Matrix matrix) =>
        string.Join(",", new[] { matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32 }.Select(value => value.ToString(CultureInfo.InvariantCulture)));

    /// <summary>A colour written as its hex, alpha first.</summary>
    public static string Said(this Color colour) => $"#{colour.A:X2}{colour.R:X2}{colour.G:X2}{colour.B:X2}";

    /// <summary>Every run of glyphs <paramref name="drawing"/> holds, each with the box it stands in within the drawing, the groups' own transforms applied.</summary>
    public static IEnumerable<(GlyphRunDrawing Run, Rect Box)> GlyphRuns(this Drawing drawing) => GlyphRuns(drawing, Matrix.Identity);

    private static IEnumerable<(GlyphRunDrawing Run, Rect Box)> GlyphRuns(Drawing drawing, Matrix outer) => drawing switch
    {
        GlyphRunDrawing run => [(run, run.GetBounds().TransformToAABB(outer))],
        DrawingGroup group => group.Children.SelectMany(child => GlyphRuns(child, (group.Transform?.Value ?? Matrix.Identity) * outer)),
        _ => [],
    };

    /// <summary>
    /// Points along the curved runs of a shape's outline, each curve walked a unit at a time — its straight runs left out, as a path flattened
    /// into lines keeps those as they were.
    /// </summary>
    public static Point[] CurvePoints(this LayoutShape shape)
    {
        var points = new List<Point>();
        using var segments = ((AvaloniaShape)shape).Path.CreateRawIterator();
        var at = new SKPoint[4];
        for (var verb = segments.Next(at); verb != SKPathVerb.Done; verb = segments.Next(at))
        {
            if (verb is not (SKPathVerb.Quad or SKPathVerb.Conic or SKPathVerb.Cubic)) continue;

            using var curve = new SKPath();
            curve.MoveTo(at[0]);
            switch (verb)
            {
                case SKPathVerb.Quad: curve.QuadTo(at[1], at[2]); break;
                case SKPathVerb.Conic: curve.ConicTo(at[1], at[2], segments.ConicWeight()); break;
                default: curve.CubicTo(at[1], at[2], at[3]); break;
            }

            using var measure = new SKPathMeasure(curve);
            for (var along = 1f; along <= measure.Length; along += 1)
                if (measure.GetPosition(along, out var point)) points.Add(new Point(point.X, point.Y));
        }

        return [.. points];
    }
}
