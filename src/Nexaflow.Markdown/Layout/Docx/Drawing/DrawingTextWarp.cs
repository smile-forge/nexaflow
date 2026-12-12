using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Drawing;

/// <summary>
/// WordArt: text bent to the guides its shape's geometry draws (VML's <c>v:textpath</c>, ECMA-376 Part 4, 19.1.2.22) — set between the
/// first and the last, top and bottom, each letter's every point as far across and down between them as it was across and down its text;
/// or along the one, its top following it and its letters as tall as fitting the text's length to the guide's makes them; or, with none,
/// stretched over the shape's box.
/// </summary>
internal static class DrawingTextWarp
{
    /// <summary>How closely a curve is followed by the straight pieces a bent letter is drawn in, in device-independent pixels.</summary>
    private const double Tolerance = 0.2;

    /// <summary>
    /// The outline of <paramref name="text"/> bent to the figures of <paramref name="guides"/> in a shape <paramref name="width"/> by
    /// <paramref name="height"/> — or null where it draws nothing.
    /// </summary>
    public static LayoutShape? Warped(ILayoutMedium medium, VmlTextPath text, IReadOnlyList<LayoutShape> guides, double width, double height)
    {
        if (Outlined(medium, text) is not { } letters) return null;

        var paths = guides.SelectMany(guide => medium.Flattened(guide, Tolerance)).Where(figure => figure.Points.Length > 1).ToList();
        var (left, top, right, bottom) = letters.Bounds;
        var (across, down) = (Math.Max(right - left, 1e-6), Math.Max(bottom - top, 1e-6));

        Func<LayoutPoint, LayoutPoint> bent;
        if (paths.Count >= 2)
        {
            var (upper, lower) = (new Guide(paths[0].Points), new Guide(paths[^1].Points));
            bent = point =>
            {
                var (u, v) = ((point.X - left) / across, (point.Y - top) / down);
                var (over, under) = (upper.At(u), lower.At(u));
                return new LayoutPoint(over.X + (v * (under.X - over.X)), over.Y + (v * (under.Y - over.Y)));
            };
        }
        else if (paths.Count == 1)
        {
            var path = new Guide(paths[0].Points);
            var scale = path.Length / across;
            bent = point =>
            {
                var at = path.At((point.X - left) / across);
                var (dx, dy) = path.Direction((point.X - left) / across);

                // The top of the text runs along the guide, the letters hanging from it to the guide's right as it runs.
                var drop = (point.Y - top) * scale;
                return new LayoutPoint(at.X - (dy * drop), at.Y + (dx * drop));
            };
        }
        else
        {
            bent = point => new LayoutPoint((point.X - left) / across * width, (point.Y - top) / down * height);
        }

        var outline = medium.Outline(evenOdd: false);
        foreach (var figure in letters.Figures)
        {
            outline.Begin(bent(figure.Points[0]), true, figure.Closed, true);
            for (var at = 1; at < figure.Points.Length; at++) outline.LineTo(bent(figure.Points[at]));
        }

        return outline.Close();
    }

    /// <summary>The text's letters as flattened outlines, its lines one under another and aligned as it says, with where they span and the first line's baseline.</summary>
    private static Letters? Outlined(ILayoutMedium medium, VmlTextPath text)
    {
        const double Size = 72;
        var face = medium.Face(text.Family, text.Bold ? 700 : 400, text.Italic);
        var ink = medium.Ink(new LayoutColor(255, 0, 0, 0));

        var lines = text.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => medium.Shape(line, face, Size, ink)).ToList();
        var widest = lines.Max(line => line.Width);

        var figures = new List<LayoutFigure>();
        var y = 0.0;
        foreach (var line in lines)
        {
            var x = text.Align switch
            {
                "left" => 0,
                "right" => widest - line.Width,
                _ => (widest - line.Width) / 2,
            };

            if (line.Text.Length > 0 && medium.TextOutline(line, new LayoutPoint(x, y)) is { } shape) figures.AddRange(medium.Flattened(shape, Tolerance / 8));
            y += line.Height;
        }

        figures.RemoveAll(figure => figure.Points.Length == 0);
        if (figures.Count == 0) return null;

        // Trimmed, the text spans what its letters' ink does; else the whole height of its lines, room above and below the letters with it.
        var points = figures.SelectMany(figure => figure.Points).ToList();
        var bounds = text.Trim
            ? (points.Min(point => point.X), points.Min(point => point.Y), points.Max(point => point.X), points.Max(point => point.Y))
            : (points.Min(point => point.X), 0, points.Max(point => point.X), y);

        return new Letters(figures, bounds, lines[0].Baseline);
    }

    private sealed record Letters(List<LayoutFigure> Figures, (double Left, double Top, double Right, double Bottom) Bounds, double Baseline);

    /// <summary>A guide flattened to straight pieces, a point on it found by how far along it is as a share of its length.</summary>
    private sealed class Guide
    {
        private readonly LayoutPoint[] _points;
        private readonly double[] _along;

        public Guide(LayoutPoint[] points)
        {
            _points = points;
            _along = new double[points.Length];
            for (var at = 1; at < points.Length; at++)
                _along[at] = _along[at - 1] + Math.Sqrt(Math.Pow(points[at].X - points[at - 1].X, 2) + Math.Pow(points[at].Y - points[at - 1].Y, 2));
        }

        public double Length => _along[^1];

        public LayoutPoint At(double share)
        {
            var (from, part) = Piece(share);
            var (a, b) = (_points[from], _points[from + 1]);
            return new LayoutPoint(a.X + ((b.X - a.X) * part), a.Y + ((b.Y - a.Y) * part));
        }

        /// <summary>
        /// Which way the guide runs where it is <paramref name="share"/> along, as a unit vector — taken across a little of its length either side,
        /// so a piece too short to say a way of its own turns no letter.
        /// </summary>
        public (double X, double Y) Direction(double share)
        {
            const double Either = 0.005;
            var (a, b) = (At(Math.Max(0, share - Either)), At(Math.Min(1, share + Either)));
            var length = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
            return length < 1e-9 ? (1, 0) : ((b.X - a.X) / length, (b.Y - a.Y) / length);
        }

        /// <summary>The piece <paramref name="share"/> of the length falls on, and how far along that piece.</summary>
        private (int From, double Part) Piece(double share)
        {
            var distance = Math.Clamp(share, 0, 1) * Length;
            var index = Array.BinarySearch(_along, distance);
            var from = Math.Clamp(index >= 0 ? index : ~index - 1, 0, _points.Length - 2);
            var span = _along[from + 1] - _along[from];
            return (from, span <= 0 ? 0 : (distance - _along[from]) / span);
        }
    }
}
