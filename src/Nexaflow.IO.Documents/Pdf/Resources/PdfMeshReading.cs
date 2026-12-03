using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// Mesh shadings (ISO 32000-1, 8.7.4.5.5–8) read into the triangles the engine draws (<see cref="PdfTriangles"/>), each corner its
/// own colour: free-form and lattice-form triangle meshes (types 4 and 5) as they are given, Coons and tensor-product patch meshes
/// (types 6 and 7) evaluated over a grid of each patch fine enough that its curved edges and its colours across it read smoothly.
/// Each vertex and each patch starts on a byte boundary, as PDFium reads them.
/// <para>
/// A mesh whose colour comes from a function gives each vertex the function's parameter rather than a colour, and the parameter,
/// not the colour, is what varies evenly across a triangle. A triangle the parameter runs far across is cut smaller until each
/// spans little enough of the function that a colour blended between its corners stays close to the function's own.
/// </para>
/// </summary>
internal static class PdfMeshReading
{
    /// <summary>How many steps a patch spanning the whole mesh is evaluated in, each way; smaller patches take fewer.</summary>
    private const int MostSteps = 24;

    /// <summary>The fewest steps a patch is evaluated in, each way, however small: enough for its curves to bend.</summary>
    private const int FewestSteps = 3;

    /// <summary>How many colours a function's parameter is looked up among.</summary>
    private const int LookupSize = 256;

    /// <summary>How much of a function's parameter one triangle may span before it is cut in four.</summary>
    private const double ParameterSpan = 1.0 / 32;

    /// <summary>How many times a triangle is cut at most: into 256.</summary>
    private const int MostCuts = 4;

    /// <summary>A mesh shading's triangles, or null where <paramref name="shading"/> is no mesh. Its colours are converted under <paramref name="intent"/>.</summary>
    public static PdfTriangles? Read(Shading shading, RenderingIntent intent) => shading switch
    {
        FreeFormGouraudShading s => Read(new Format(s, s.BitsPerCoordinate, s.BitsPerComponent, s.BitsPerFlag, s.Decode, intent), s.Data.Span, FreeForm),
        LatticeFormGouraudShading s => Read(new Format(s, s.BitsPerCoordinate, s.BitsPerComponent, 0, s.Decode, intent), s.Data.Span,
            (ref Bits bits, Format format, Triangles into) => Lattice(ref bits, format, s.VerticesPerRow, into)),
        CoonsPatchMeshesShading s => Read(new Format(s, s.BitsPerCoordinate, s.BitsPerComponent, s.BitsPerFlag, s.Decode, intent), s.Data.Span,
            (ref Bits bits, Format format, Triangles into) => Patches(ref bits, format, tensor: false, into)),
        TensorProductPatchMeshesShading s => Read(new Format(s, s.BitsPerCoordinate, s.BitsPerComponent, s.BitsPerFlag, s.Decode, intent), s.Data.Span,
            (ref Bits bits, Format format, Triangles into) => Patches(ref bits, format, tensor: true, into)),
        _ => null,
    };

    private delegate void Reader(ref Bits bits, Format format, Triangles into);

    private static PdfTriangles Read(Format format, ReadOnlySpan<byte> data, Reader read)
    {
        var bits = new Bits(data);
        var triangles = new Triangles(format);
        read(ref bits, format, triangles);
        return triangles.Made();
    }

    /// <summary>Type 4: each vertex flagged as the start of a triangle or as one more on the triangle before.</summary>
    private static void FreeForm(ref Bits bits, Format format, Triangles into)
    {
        Vertex a = default, b = default, c = default;
        var gathered = 0;     // vertices of a triangle begun afresh, gathered so far
        var any = false;      // whether a triangle stands for the next to go on from
        while (bits.Has(format.FlagBits + format.VertexBits))
        {
            var flag = (int)bits.Read(format.FlagBits) & 3;
            var vertex = format.ReadVertex(ref bits);
            bits.Align();

            if (gathered is 1 or 2)
            {
                if (gathered == 1) b = vertex;
                else c = vertex;
                if (++gathered < 3) continue;
                gathered = 0;
                into.Add(a, b, c);
                any = true;
                continue;
            }

            switch (flag)
            {
                case 0:
                    a = vertex;
                    gathered = 1;
                    break;
                case 1 when any:
                    (a, b, c) = (b, c, vertex);
                    into.Add(a, b, c);
                    break;
                case 2 when any:
                    (b, c) = (c, vertex);
                    into.Add(a, b, c);
                    break;
            }
        }
    }

    /// <summary>Type 5: rows of vertices, each pair of rows a strip of quadrilaterals cut into two triangles each.</summary>
    private static void Lattice(ref Bits bits, Format format, int perRow, Triangles into)
    {
        if (perRow < 2) return;
        var above = new Vertex[perRow];
        var row = new Vertex[perRow];
        for (var rows = 0; ; rows++)
        {
            for (var i = 0; i < perRow; i++)
            {
                if (!bits.Has(format.VertexBits)) return;
                row[i] = format.ReadVertex(ref bits);
                bits.Align();
            }

            if (rows > 0)
            {
                for (var i = 0; i + 1 < perRow; i++)
                {
                    into.Add(above[i], above[i + 1], row[i]);
                    into.Add(above[i + 1], row[i + 1], row[i]);
                }
            }

            (above, row) = (row, above);
        }
    }

    /// <summary>
    /// Types 6 and 7: patches bounded by four cubic Bézier curves, colours at their corners, each patch after the first sharing an
    /// edge — and its two corner colours — with the one before it, as its flag says. A Coons patch's inner control points are those
    /// of the tensor-product patch it equals.
    /// </summary>
    private static void Patches(ref Bits bits, Format format, bool tensor, Triangles into)
    {
        var patches = new List<(Xy[] Points, float[][] Colours)>();
        Xy[]? before = null;
        float[][]? coloursBefore = null;
        while (bits.Has(format.FlagBits))
        {
            var flag = (int)bits.Read(format.FlagBits) & 3;
            if (flag != 0 && before is null) break;

            var points = new Xy[16];
            var colours = new float[4][];
            int firstPoint = 0, firstColour = 0;
            if (flag != 0)
            {
                // The shared edge, in the order this patch runs it: the one before's right, top or left edge (12 points round the
                // boundary from its first corner), and the two colours at its ends.
                int[] edge = flag switch { 1 => [3, 4, 5, 6], 2 => [6, 7, 8, 9], _ => [9, 10, 11, 0] };
                for (var i = 0; i < 4; i++) points[i] = before![edge[i]];
                colours[0] = coloursBefore![flag];
                colours[1] = coloursBefore[(flag + 1) % 4];
                firstPoint = 4;
                firstColour = 2;
            }

            var count = tensor ? 16 : 12;
            if (!bits.Has((count - firstPoint) * 2 * format.CoordinateBits + (4 - firstColour) * format.ColourBits)) break;
            for (var i = firstPoint; i < count; i++) points[i] = format.ReadPoint(ref bits);
            for (var i = firstColour; i < 4; i++) colours[i] = format.ReadColour(ref bits);
            bits.Align();

            if (!tensor) Inside(points);
            patches.Add((points, colours));
            before = points;
            coloursBefore = colours;
        }

        // How finely a patch is evaluated goes by how much of the whole mesh it spans.
        var all = Reach(patches.SelectMany(static patch => patch.Points));
        foreach (var (points, colours) in patches)
            Evaluate(points, colours, Steps(points, all), into);
    }

    /// <summary>Stream order — the boundary from the first corner, then for type 7 the four inside — to rows and columns of the
    /// patch's 4 × 4 control points (row the first parameter, column the second).</summary>
    private static readonly (int Row, int Column)[] Grid =
    [
        (0, 0), (0, 1), (0, 2), (0, 3), (1, 3), (2, 3), (3, 3), (3, 2), (3, 1), (3, 0), (2, 0), (1, 0),
        (1, 1), (1, 2), (2, 2), (2, 1),
    ];

    /// <summary>A Coons patch's inner control points from its boundary (8.7.4.5.8), so it is evaluated as the tensor-product patch it is.</summary>
    private static void Inside(Xy[] points)
    {
        Xy P(int row, int column) => points[Array.IndexOf(Grid, (row, column))];

        points[12] = (-4 * P(0, 0) + 6 * (P(0, 1) + P(1, 0)) - 2 * (P(0, 3) + P(3, 0)) + 3 * (P(3, 1) + P(1, 3)) - P(3, 3)) / 9;
        points[13] = (-4 * P(0, 3) + 6 * (P(0, 2) + P(1, 3)) - 2 * (P(0, 0) + P(3, 3)) + 3 * (P(3, 2) + P(1, 0)) - P(3, 0)) / 9;
        points[14] = (-4 * P(3, 3) + 6 * (P(3, 2) + P(2, 3)) - 2 * (P(3, 0) + P(0, 3)) + 3 * (P(0, 2) + P(2, 0)) - P(0, 0)) / 9;
        points[15] = (-4 * P(3, 0) + 6 * (P(3, 1) + P(2, 0)) - 2 * (P(3, 3) + P(0, 0)) + 3 * (P(0, 1) + P(2, 3)) - P(0, 3)) / 9;
    }

    private static int Steps(Xy[] points, (Xy Low, Xy High) all)
    {
        var reach = Reach(points);
        var (width, height) = (all.High.X - all.Low.X, all.High.Y - all.Low.Y);
        var share = Math.Max(width > 0 ? (reach.High.X - reach.Low.X) / width : 0, height > 0 ? (reach.High.Y - reach.Low.Y) / height : 0);
        return Math.Clamp((int)Math.Ceiling(share * MostSteps), FewestSteps, MostSteps);
    }

    /// <summary>The corners of the box <paramref name="points"/> reach over.</summary>
    private static (Xy Low, Xy High) Reach(IEnumerable<Xy> points)
    {
        var (low, high) = (new Xy(double.MaxValue, double.MaxValue), new Xy(double.MinValue, double.MinValue));
        foreach (var point in points)
        {
            low = new Xy(Math.Min(low.X, point.X), Math.Min(low.Y, point.Y));
            high = new Xy(Math.Max(high.X, point.X), Math.Max(high.Y, point.Y));
        }

        return (low, high);
    }

    /// <summary>
    /// The patch evaluated on a grid of <paramref name="steps"/> × <paramref name="steps"/> cells, two triangles each: its surface the
    /// tensor product of cubic Bernstein polynomials over its control points, its colour bilinear between its corners — the first
    /// corner at (0, 0), then (0, 1), (1, 1) and (1, 0).
    /// </summary>
    private static void Evaluate(Xy[] points, float[][] colours, int steps, Triangles into)
    {
        var control = new Xy[4, 4];
        for (var i = 0; i < 16; i++) control[Grid[i].Row, Grid[i].Column] = points[i];

        var grid = new Vertex[steps + 1, steps + 1];
        Span<double> bu = stackalloc double[4];
        Span<double> bv = stackalloc double[4];
        for (var a = 0; a <= steps; a++)
        {
            var u = (double)a / steps;
            Bernstein(u, bu);
            for (var b = 0; b <= steps; b++)
            {
                var v = (double)b / steps;
                Bernstein(v, bv);
                double x = 0, y = 0;
                for (var i = 0; i < 4; i++)
                {
                    for (var j = 0; j < 4; j++)
                    {
                        var weight = bu[i] * bv[j];
                        x += control[i, j].X * weight;
                        y += control[i, j].Y * weight;
                    }
                }

                var colour = new float[colours[0].Length];
                for (var k = 0; k < colour.Length; k++)
                    colour[k] = (float)((1 - u) * (1 - v) * colours[0][k] + (1 - u) * v * colours[1][k]
                                        + u * v * colours[2][k] + u * (1 - v) * colours[3][k]);
                grid[a, b] = new Vertex(x, y, colour);
            }
        }

        for (var a = 0; a < steps; a++)
        {
            for (var b = 0; b < steps; b++)
            {
                into.Add(grid[a, b], grid[a + 1, b], grid[a, b + 1]);
                into.Add(grid[a + 1, b], grid[a + 1, b + 1], grid[a, b + 1]);
            }
        }
    }

    private static void Bernstein(double t, Span<double> into)
    {
        var s = 1 - t;
        into[0] = s * s * s;
        into[1] = 3 * t * s * s;
        into[2] = 3 * t * t * s;
        into[3] = t * t * t;
    }

    /// <summary>A point of a patch, in the shading's space.</summary>
    private readonly record struct Xy(double X, double Y)
    {
        public static Xy operator +(Xy a, Xy b) => new(a.X + b.X, a.Y + b.Y);

        public static Xy operator -(Xy a, Xy b) => new(a.X - b.X, a.Y - b.Y);

        public static Xy operator *(double by, Xy a) => new(by * a.X, by * a.Y);

        public static Xy operator /(Xy a, double by) => new(a.X / by, a.Y / by);
    }

    /// <summary>One vertex: where it is, in the shading's space, and its colour's values — red, green and blue in 0..1, or a function's parameter.</summary>
    private readonly record struct Vertex(double X, double Y, float[] Values)
    {
        public static Vertex Between(Vertex a, Vertex b)
        {
            var values = new float[a.Values.Length];
            for (var k = 0; k < values.Length; k++) values[k] = (a.Values[k] + b.Values[k]) / 2;
            return new Vertex((a.X + b.X) / 2, (a.Y + b.Y) / 2, values);
        }
    }

    /// <summary>The triangles gathered so far, each corner given its colour.</summary>
    private sealed class Triangles(Format format)
    {
        private readonly List<(LayoutPoint At, LayoutColor Colour)> _corners = [];
        private readonly List<int> _indices = [];

        public void Add(Vertex a, Vertex b, Vertex c) => Add(a, b, c, 0);

        public PdfTriangles Made() => new(_corners, _indices);

        private void Add(Vertex a, Vertex b, Vertex c, int cuts)
        {
            if (format.Lookup is not null && cuts < MostCuts && Spread(a, b, c) > ParameterSpan)
            {
                var (ab, bc, ca) = (Vertex.Between(a, b), Vertex.Between(b, c), Vertex.Between(c, a));
                Add(a, ab, ca, cuts + 1);
                Add(ab, b, bc, cuts + 1);
                Add(ca, bc, c, cuts + 1);
                Add(ab, bc, ca, cuts + 1);
                return;
            }

            foreach (var corner in (ReadOnlySpan<Vertex>)[a, b, c])
            {
                _indices.Add(_corners.Count);
                _corners.Add((new LayoutPoint(corner.X, corner.Y), format.ColourOf(corner.Values)));
            }
        }

        private static double Spread(Vertex a, Vertex b, Vertex c) =>
            Math.Max(a.Values[0], Math.Max(b.Values[0], c.Values[0])) - Math.Min(a.Values[0], Math.Min(b.Values[0], c.Values[0]));
    }

    /// <summary>
    /// How a mesh's data is written — its bits per coordinate, colour component and flag, and the ranges they decode to — and its
    /// colours: a vertex's components converted out of the shading's colour space as they are read, or, where the shading has a
    /// function, its parameter kept to be looked up in <see cref="Lookup"/>.
    /// </summary>
    private sealed class Format
    {
        private readonly Shading _shading;
        private readonly int _coordinateBits;
        private readonly int _componentBits;
        private readonly double[] _decode;
        private readonly int _components;
        private readonly RenderingIntent _intent;

        public Format(Shading shading, int coordinateBits, int componentBits, int flagBits, double[] decode, RenderingIntent intent)
        {
            _shading = shading;
            _coordinateBits = coordinateBits;
            _componentBits = componentBits;
            _decode = decode;
            _intent = intent;
            FlagBits = flagBits;
            _components = shading.Functions is { Length: > 0 } ? 1 : shading.ColorSpace.NumberOfColorComponents;
            Lookup = shading.Functions is { Length: > 0 } ? LookupOf() : null;
        }

        public int FlagBits { get; }

        public int CoordinateBits => _coordinateBits;

        public int ColourBits => _components * _componentBits;

        public int VertexBits => 2 * _coordinateBits + ColourBits;

        /// <summary>The function's colours from one end of its parameter's range to the other; null where vertices carry colours.</summary>
        public LayoutColor[]? Lookup { get; }

        public Vertex ReadVertex(ref Bits bits)
        {
            var point = ReadPoint(ref bits);
            return new Vertex(point.X, point.Y, ReadColour(ref bits));
        }

        public Xy ReadPoint(ref Bits bits) =>
            new(Decoded(bits.Read(_coordinateBits), _coordinateBits, 0), Decoded(bits.Read(_coordinateBits), _coordinateBits, 1));

        /// <summary>A vertex's colour: red, green and blue in 0..1, or its function's parameter brought to 0..1.</summary>
        public float[] ReadColour(ref Bits bits)
        {
            Span<double> components = stackalloc double[_components];
            for (var i = 0; i < _components; i++) components[i] = Decoded(bits.Read(_componentBits), _componentBits, 2 + i);

            if (Lookup is not null)
            {
                var (low, high) = Range(2);
                return [(float)(high > low ? Math.Clamp((components[0] - low) / (high - low), 0, 1) : 0)];
            }

            var colour = PdfScreenColours.Of(_shading.ColorSpace, components, _intent);
            return [colour.R / 255f, colour.G / 255f, colour.B / 255f];
        }

        /// <summary>The colour a vertex's values make.</summary>
        public LayoutColor ColourOf(float[] values) => Lookup is { } lookup
            ? lookup[(int)Math.Round(Math.Clamp(values[0], 0, 1) * (lookup.Length - 1))]
            : LayoutColor.Of(PdfScreenColours.ToByte(values[0]), PdfScreenColours.ToByte(values[1]), PdfScreenColours.ToByte(values[2]));

        private LayoutColor[] LookupOf()
        {
            var (low, high) = Range(2);
            var lookup = new LayoutColor[LookupSize];
            for (var i = 0; i < lookup.Length; i++)
            {
                var t = low + (high - low) * i / (lookup.Length - 1);
                lookup[i] = PdfScreenColours.Of(_shading.ColorSpace, _shading.Eval(t), _intent);
            }

            return lookup;
        }

        /// <summary>The raw value read in <paramref name="width"/> bits mapped onto the <paramref name="pair"/>-th range of <c>/Decode</c>.</summary>
        private double Decoded(ulong raw, int width, int pair)
        {
            var (low, high) = Range(pair);
            var most = width >= 64 ? ulong.MaxValue : (1UL << width) - 1;
            return low + raw * (high - low) / most;
        }

        private (double Low, double High) Range(int pair) =>
            _decode.Length >= 2 * pair + 2 ? (_decode[2 * pair], _decode[2 * pair + 1]) : (0, 1);
    }

    /// <summary>A mesh's data read high bit first, any number of bits at a time.</summary>
    private ref struct Bits(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private long _at;

        public readonly bool Has(int count) => _at + count <= (long)_data.Length * 8;

        public ulong Read(int count)
        {
            ulong value = 0;
            while (count > 0)
            {
                var offset = (int)(_at & 7);
                var take = Math.Min(count, 8 - offset);
                var part = (_data[(int)(_at >> 3)] >> (8 - offset - take)) & ((1 << take) - 1);
                value = (value << take) | (uint)part;
                _at += take;
                count -= take;
            }

            return value;
        }

        public void Align() => _at = (_at + 7) & ~7L;
    }
}
