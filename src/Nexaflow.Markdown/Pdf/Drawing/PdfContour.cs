using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Drawing;

/// <summary>
/// An outline as a PDF draws it — moves, lines, curves and closes — held as two flat arrays.
/// <para>
/// A page holds thousands of these (every glyph outline, every rule, every clip), and most are drawn through a transform the
/// contour does not know: a glyph's outline is shared by every place the glyph is set, and the builder decides where a page is
/// drawn. Flat arrays are a fraction of a medium's shape in size, immutable, and written into one through any matrix in one pass
/// (<see cref="Shaped"/>).
/// </para>
/// </summary>
public sealed class PdfContour
{
    /// <summary>What one step of an outline does, and so how many coordinates it takes.</summary>
    public enum Step : byte
    {
        /// <summary>Starts a new figure at one point.</summary>
        Move,

        /// <summary>A straight line to one point.</summary>
        Line,

        /// <summary>A cubic Bézier through two control points to a third.</summary>
        Cubic,

        /// <summary>A quadratic Bézier through one control point to a second.</summary>
        Quadratic,

        /// <summary>Closes the figure back to where it started.</summary>
        Close,
    }

    /// <summary>The outline with nothing in it.</summary>
    public static PdfContour Empty { get; } = new([], []);

    private readonly Step[] _steps;
    private readonly double[] _coordinates;

    /// <summary>The smallest rectangle holding every point of the outline as it is written — measured once, however often it is drawn.</summary>
    private readonly LayoutRect _extent;

    private PdfContour(Step[] steps, double[] coordinates)
    {
        _steps = steps;
        _coordinates = coordinates;
        _extent = Reach(coordinates, LayoutMatrix.Identity);
    }

    /// <summary>An outline of <paramref name="steps"/>, consuming <paramref name="coordinates"/> as each step takes them.</summary>
    public static PdfContour Of(Step[] steps, double[] coordinates) => steps.Length == 0 ? Empty : new(steps, coordinates);

    /// <summary>The steps, in order.</summary>
    public ReadOnlySpan<Step> Steps => _steps;

    /// <summary>The coordinates every step consumes, x then y, in step order.</summary>
    public ReadOnlySpan<double> Coordinates => _coordinates;

    /// <summary>Whether there is nothing to draw.</summary>
    public bool IsEmpty => _steps.Length == 0;

    /// <summary>
    /// Whether one step meets another anywhere along it — two steps in one figure, or a figure closed — where a line drawn along it
    /// shows its join; a single line or curve has only its ends.
    /// </summary>
    public bool Joins
    {
        get
        {
            var drawn = 0;
            foreach (var step in _steps)
            {
                switch (step)
                {
                    case Step.Move: drawn = 0; break;
                    case Step.Close: if (drawn > 0) return true; break;
                    default: if (++drawn > 1) return true; break;
                }
            }

            return false;
        }
    }

    /// <summary>How many coordinates (not points) a step consumes.</summary>
    public static int Arity(Step step) => step switch
    {
        Step.Move or Step.Line => 2,
        Step.Cubic => 6,
        Step.Quadratic => 4,
        _ => 0,
    };

    /// <summary>
    /// The smallest rectangle holding every point of the outline once <paramref name="through"/> is applied — control points
    /// included, so it can be larger than the drawn ink but never smaller.
    /// </summary>
    /// <remarks>
    /// A glyph's outline is drawn wherever the glyph is set, so its extent is measured once: through a matrix that only scales and
    /// moves, the extent's corners are the corners of the extent there. Through one that turns or slants they are not, and every
    /// point is taken through it.
    /// </remarks>
    public LayoutRect Bounds(LayoutMatrix through)
    {
        if (_coordinates.Length == 0) return LayoutRect.Empty;
        if (through.M12 != 0 || through.M21 != 0) return Reach(_coordinates, through);

        return new LayoutRect(through.Transform(new LayoutPoint(_extent.X, _extent.Y)), through.Transform(new LayoutPoint(_extent.Right, _extent.Bottom)));
    }

    /// <summary>The smallest rectangle holding every point of <paramref name="coordinates"/> once <paramref name="through"/> is applied.</summary>
    private static LayoutRect Reach(double[] coordinates, LayoutMatrix through)
    {
        if (coordinates.Length == 0) return LayoutRect.Empty;

        double left = double.PositiveInfinity, top = double.PositiveInfinity;
        double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        for (var i = 0; i < coordinates.Length; i += 2)
        {
            var p = through.Transform(new LayoutPoint(coordinates[i], coordinates[i + 1]));
            if (p.X < left) left = p.X;
            if (p.X > right) right = p.X;
            if (p.Y < top) top = p.Y;
            if (p.Y > bottom) bottom = p.Y;
        }

        return new LayoutRect(new LayoutPoint(left, top), new LayoutPoint(right, bottom));
    }

    /// <summary>
    /// The outline as <paramref name="medium"/>'s shape, drawn through <paramref name="through"/>. Each figure is filled, and
    /// closed when it ends on <see cref="Step.Close"/> — what PDF filling and stroking both mean.
    /// </summary>
    public LayoutShape Shaped(ILayoutMedium medium, LayoutMatrix through, bool evenOdd)
    {
        var into = medium.Outline(evenOdd);
        Into(into, through);

        return into.Close();
    }

    /// <summary>Every figure of the contour, through <paramref name="through"/>, added to an outline being made — so many contours are one outline.</summary>
    public void Into(ShapeBuilder into, LayoutMatrix through)
    {
        var at = 0;
        var open = false;
        LayoutPoint start = default;

        for (var i = 0; i < _steps.Length; i++)
        {
            var step = _steps[i];
            switch (step)
            {
                case Step.Move:
                    start = Point(at, through);
                    into.Begin(start, closed: ClosesFigure(i));
                    open = true;
                    break;

                case Step.Line:
                    Opened(i);
                    into.LineTo(Point(at, through));
                    break;

                case Step.Cubic:
                    Opened(i);
                    into.BezierTo(Point(at, through), Point(at + 2, through), Point(at + 4, through));
                    break;

                case Step.Quadratic:
                    Opened(i);
                    into.QuadraticTo(Point(at, through), Point(at + 2, through));
                    break;

                case Step.Close:
                    // A figure that goes on after its close starts again from where it began, as in PostScript.
                    open = false;
                    break;
            }

            at += Arity(step);
        }

        void Opened(int index)
        {
            if (open) return;

            into.Begin(start, closed: ClosesFigure(index));
            open = true;
        }
    }

    /// <summary>Whether the figure the step at <paramref name="index"/> belongs to ends by closing.</summary>
    private bool ClosesFigure(int index)
    {
        for (var i = index + 1; i < _steps.Length; i++)
        {
            if (_steps[i] == Step.Close) return true;
            if (_steps[i] == Step.Move) return false;
        }

        return false;
    }

    private LayoutPoint Point(int at, LayoutMatrix through) => through.Transform(new LayoutPoint(_coordinates[at], _coordinates[at + 1]));

    /// <summary>Gathers an outline step by step. One writer is reused for every path on a page, so the arrays it grows are paid for once.</summary>
    public sealed class Writer
    {
        private readonly List<Step> _steps = [];
        private readonly List<double> _coordinates = [];
        private LayoutPoint _figureStart;

        /// <summary>Whether nothing has been written since the last <see cref="Take"/> or <see cref="Clear"/>.</summary>
        public bool IsEmpty => _steps.Count == 0;

        /// <summary>Where the pen is: the end of the last step.</summary>
        public LayoutPoint Current { get; private set; }

        public void MoveTo(double x, double y)
        {
            _steps.Add(Step.Move);
            _coordinates.Add(x);
            _coordinates.Add(y);
            _figureStart = Current = new LayoutPoint(x, y);
        }

        public void LineTo(double x, double y)
        {
            _steps.Add(Step.Line);
            _coordinates.Add(x);
            _coordinates.Add(y);
            Current = new LayoutPoint(x, y);
        }

        public void CubicTo(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            _steps.Add(Step.Cubic);
            _coordinates.Add(x1);
            _coordinates.Add(y1);
            _coordinates.Add(x2);
            _coordinates.Add(y2);
            _coordinates.Add(x3);
            _coordinates.Add(y3);
            Current = new LayoutPoint(x3, y3);
        }

        public void QuadraticTo(double x1, double y1, double x2, double y2)
        {
            _steps.Add(Step.Quadratic);
            _coordinates.Add(x1);
            _coordinates.Add(y1);
            _coordinates.Add(x2);
            _coordinates.Add(y2);
            Current = new LayoutPoint(x2, y2);
        }

        public void Close()
        {
            if (_steps.Count == 0 || _steps[^1] == Step.Close) return;

            _steps.Add(Step.Close);
            Current = _figureStart;
        }

        /// <summary>A rectangle as its own closed figure, the way <c>re</c> draws one.</summary>
        public void Rectangle(double x, double y, double width, double height)
        {
            MoveTo(x, y);
            LineTo(x + width, y);
            LineTo(x + width, y + height);
            LineTo(x, y + height);
            Close();
        }

        /// <summary>Appends <paramref name="contour"/> drawn through <paramref name="through"/>.</summary>
        public void Append(PdfContour contour, LayoutMatrix through)
        {
            var coordinates = contour.Coordinates;
            var at = 0;

            foreach (var step in contour.Steps)
            {
                switch (step)
                {
                    case Step.Move:
                        var m = through.Transform(new LayoutPoint(coordinates[at], coordinates[at + 1]));
                        MoveTo(m.X, m.Y);
                        break;

                    case Step.Line:
                        var l = through.Transform(new LayoutPoint(coordinates[at], coordinates[at + 1]));
                        LineTo(l.X, l.Y);
                        break;

                    case Step.Cubic:
                        var c1 = through.Transform(new LayoutPoint(coordinates[at], coordinates[at + 1]));
                        var c2 = through.Transform(new LayoutPoint(coordinates[at + 2], coordinates[at + 3]));
                        var c3 = through.Transform(new LayoutPoint(coordinates[at + 4], coordinates[at + 5]));
                        CubicTo(c1.X, c1.Y, c2.X, c2.Y, c3.X, c3.Y);
                        break;

                    case Step.Quadratic:
                        var q1 = through.Transform(new LayoutPoint(coordinates[at], coordinates[at + 1]));
                        var q2 = through.Transform(new LayoutPoint(coordinates[at + 2], coordinates[at + 3]));
                        QuadraticTo(q1.X, q1.Y, q2.X, q2.Y);
                        break;

                    case Step.Close:
                        Close();
                        break;
                }

                at += Arity(step);
            }
        }

        /// <summary>The outline written so far, leaving the writer empty for the next.</summary>
        public PdfContour Take()
        {
            if (_steps.Count == 0) return Empty;

            var contour = new PdfContour([.. _steps], [.. _coordinates]);
            Clear();

            return contour;
        }

        /// <summary>Drops what was written — a path ended with <c>n</c>, or one that was only ever a clip.</summary>
        public void Clear()
        {
            _steps.Clear();
            _coordinates.Clear();
            _figureStart = Current = default;
        }
    }
}
