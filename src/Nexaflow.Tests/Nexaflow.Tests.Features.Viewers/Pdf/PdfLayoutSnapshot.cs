using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// A laid page written down as text, exactly enough that two layouts that would paint differently read differently:
/// every piece with its place, the part of the page's text it stands for and how it is painted (clip, fade, mask,
/// turn), and every mark with what it draws — its kind, where, in what paint, with what pen — and a hash of its shape or
/// pixels. Outlines and pictures are hashed rather than written out, so a page of text is a few hundred bytes a run, not
/// every glyph's curves.
/// <para>
/// This is what a page's drawing is kept as once it has been held against a reference and accepted: a later layout that
/// writes the same text paints the same pixels, and one that writes different text says which piece moved.
/// </para>
/// </summary>
internal static class PdfLayoutSnapshot
{
    /// <summary>Lengths are written to a hundredth of a device-independent pixel: finer than any change a reader sees.</summary>
    private const string Length = "0.##";

    public static string Of(LayoutTree tree) => Of(tree.Root);

    /// <summary>Every piece from <paramref name="root"/> down, and every mark each draws, one to a line.</summary>
    public static string Of(LayoutPiece root)
    {
        var text = new StringBuilder();
        foreach (var piece in root.SelfAndDescendants())
        {
            text.Append(' ', piece.Depth).Append(piece.Kind).Append(' ').Append(Box(piece.Bounds));
            if (piece.Part is { } part) text.Append(" part ").Append(part.Start).Append('+').Append(part.Length);
            if (piece.Painting is { } paint) Painting(paint, text);
            text.Append('\n');

            foreach (var mark in piece.Marks)
            {
                text.Append(' ', piece.Depth + 1);
                Mark(mark, text);
                text.Append('\n');
            }
        }

        return text.ToString();
    }

    private static void Painting(LayoutPaint paint, StringBuilder text)
    {
        if (paint.Clip is { } clip) text.Append(" clip ").Append(Hash(clip));
        if (paint.Opacity < 1) text.Append(" opacity ").Append(Number(paint.Opacity));
        if (paint.Mask is { } mask) text.Append(" mask ").Append(Brush(mask.Brush()));
        if (paint.Turn is { Count: > 0 } turns)
            foreach (var turn in turns) text.Append(" turn ").Append(MatrixText(turn.Matrix.ToAvalonia()));
    }

    private static void Mark(LayoutMark mark, StringBuilder text)
    {
        switch (mark)
        {
            case GeometryMark geometry:
                var stroke = geometry.Stroke as AvaloniaStroke;
                text.Append("geometry ").Append(Box(geometry.Covers))
                    .Append(" fill ").Append(Brush(geometry.Fill?.Brush()))
                    .Append(" stroke ").Append(Brush(stroke?.Ink?.Brush()))
                    .Append(" thickness ").Append(Number(stroke?.Thickness ?? 0));
                if (stroke?.Dashes is { Length: > 0 } dashes)
                    text.Append(" dashes ").Append(string.Join(',', System.Linq.Enumerable.Select(dashes, Number)));
                if (stroke?.Ends is { } pen)
                    text.Append(" pen ").Append(pen.StartCap).Append('/').Append(pen.EndCap).Append('/').Append(pen.DashCap)
                        .Append('/').Append(pen.Join).Append('/').Append(Number(pen.MiterLimit)).Append('/').Append(Number(pen.DashOffset));
                text.Append(" shape ").Append(Hash(geometry.Shape));
                break;
            case PictureMark picture:
                text.Append("picture ").Append(Box(picture.Bounds)).Append(' ').Append(Image(((AvaloniaPicture)picture.Picture).Source));
                break;
            case WashMark wash:
                text.Append("wash ").Append(Box(wash.Bounds)).Append(' ').Append(Brush(wash.Fill.Brush()));
                break;
            default:
                text.Append(mark.GetType().Name).Append(' ').Append(Box(mark.Covers));
                break;
        }
    }

    private static string Brush(IBrush? brush) => brush switch
    {
        null                        => "none",
        ISolidColorBrush solid      => $"{solid.Color}@{Number(solid.Opacity)}",
        ILinearGradientBrush linear => $"linear {Point(linear.StartPoint)}-{Point(linear.EndPoint)} {Stops(linear.GradientStops)} {Transform(linear)}",
        IRadialGradientBrush radial => $"radial {Point(radial.Center)} r{Scalar(radial.RadiusX)},{Scalar(radial.RadiusY)} o{Point(radial.GradientOrigin)} {Stops(radial.GradientStops)} {Transform(radial)}",
        IImageBrush image           => $"image {Image(image.Source as IImage)} {Box(image.DestinationRect)} {Transform(image)}",
        DrawingBrush drawing        => $"drawing {Box(drawing.SourceRect)} {drawing.TileMode} {Transform(drawing)} {Hash(drawing.Drawing)}",
        _                           => brush.GetType().Name,
    };

    private static string Stops(IReadOnlyList<IGradientStop> stops)
    {
        var text = new StringBuilder("[");
        foreach (var stop in stops) text.Append(stop.Color).Append('@').Append(Number(stop.Offset)).Append(' ');
        return text.Append(']').ToString();
    }

    private static string Transform(IBrush brush) => brush.Transform is { Value: var turned } && !turned.IsIdentity ? MatrixText(turned) : "-";

    /// <summary>A picture by its size and a hash of its pixels.</summary>
    private static string Image(IImage? source)
    {
        if (source is not Bitmap bitmap) return source?.GetType().Name ?? "none";

        using var pixels = SkiaPictures.Of(bitmap);
        return $"{pixels.Width}x{pixels.Height} {Convert.ToHexString(SHA256.HashData(SkiaPictures.Bgra(pixels, pixels.Width, pixels.Height)))[..16]}";
    }

    /// <summary>An outline by its path, written at <see cref="Length"/> and hashed.</summary>
    private static string Hash(SKPath path)
    {
        var text = new StringBuilder(path.FillType.ToString());
        using var walk = path.CreateRawIterator();
        var at = new SKPoint[4];
        for (var verb = walk.Next(at); verb != SKPathVerb.Done; verb = walk.Next(at))
        {
            switch (verb)
            {
                case SKPathVerb.Move: text.Append('M').Append(Point(at[0])); break;
                case SKPathVerb.Line: text.Append('L').Append(Point(at[1])); break;
                case SKPathVerb.Quad: text.Append('Q').Append(Point(at[1])).Append(Point(at[2])); break;
                case SKPathVerb.Conic: text.Append('K').Append(Point(at[1])).Append(Point(at[2])).Append(Number(walk.ConicWeight())); break;
                case SKPathVerb.Cubic: text.Append('C').Append(Point(at[1])).Append(Point(at[2])).Append(Point(at[3])); break;
                case SKPathVerb.Close: text.Append('Z'); break;
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }

    /// <summary>An outline the medium made, by the path Skia holds it as.</summary>
    private static string Hash(LayoutShape shape) => Hash(((AvaloniaShape)shape).Path);

    private static string Hash(Drawing drawing) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Box(drawing.GetBounds()))))[..16];

    private static string Box(LayoutRect box) =>
        box.IsEmpty ? "empty" : $"{Number(box.X)},{Number(box.Y)} {Number(box.Width)}x{Number(box.Height)}";

    private static string Box(Rect box) => $"{Number(box.X)},{Number(box.Y)} {Number(box.Width)}x{Number(box.Height)}";

    private static string Box(RelativeRect box) => $"{Box(box.Rect)}{Relative(box.Unit)}";

    private static string Point(SKPoint point) => $"{Number(point.X)},{Number(point.Y)} ";

    private static string Point(RelativePoint point) => $"{Number(point.Point.X)},{Number(point.Point.Y)}{Relative(point.Unit)} ";

    private static string Scalar(RelativeScalar scalar) => $"{Number(scalar.Scalar)}{Relative(scalar.Unit)}";

    /// <summary>A length said as a share of what it is drawn over is marked so: the same numbers in pixels draw something else.</summary>
    private static string Relative(RelativeUnit unit) => unit == RelativeUnit.Relative ? "%" : "";

    private static string MatrixText(Matrix m) =>
        $"[{Number(m.M11)} {Number(m.M12)} {Number(m.M21)} {Number(m.M22)} {Number(m.M31)} {Number(m.M32)}]";

    private static string Number(double value) =>
        double.IsFinite(value) ? Math.Round(value, 2).ToString(Length, CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture);
}
