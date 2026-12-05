using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Layout.Pdf;

/// <summary>
/// One page's drawing laid onto the layout tree — or a soft mask's or a pattern cell's, laid on their own for the ink they make.
///
/// <para>
/// What a page draws is said as it is: a path or a glyph as an outline filled or stroked, a picture as a picture, a shading as the
/// gradient it is or, a mesh, the pixels it paints; a clip, a fade, a soft mask or a blend as the paint of the piece holding what it
/// changes. A piece paints its own marks before the pieces inside it, so what is painted before any piece opens inside one is its
/// own marks, and what is painted after one gathers in an ink piece of its own: the pieces stand in painting order, and no piece
/// is laid only to hold marks that the piece around them could.
/// </para>
/// <para>
/// Over each run of glyphs go the words it says, each letter placed where its glyph was drawn (<see cref="LayoutPlacedText"/>) —
/// invisible, and what a press, a drag and a search land on. A showing is one piece of words, each of its letters
/// standing for the characters of its string that set it (<see cref="LayoutLetters"/>) — a code of several, the brackets and
/// spacing written between two strings left between two letters — so a showing is pressed, picked out and erased letter by letter
/// without a piece for each glyph.
/// </para>
/// </summary>
internal sealed class PdfPageLaying
{
    private static readonly LayoutColor Paper = LayoutColor.Of(255, 255, 255);

    /// <summary>How finely a mesh is painted, in pixels to a device-independent pixel: a page read at up to twice its size shows no step.</summary>
    private const double MeshResolution = 2;

    /// <summary>The most pixels one mesh is painted in, whatever its size.</summary>
    private const double MeshPixels = 8_000_000;

    private readonly LayoutBuilder _into;
    private readonly Shared _shared;

    /// <summary>From the space what is laid is drawn in to the tree's: device-independent pixels for a page, nothing for a pattern cell.</summary>
    private readonly LayoutMatrix _scale;

    /// <summary>Whether words are laid over glyphs: a page's are, a mask's and a cell's are not, being nowhere a reader reaches.</summary>
    private readonly bool _words;

    /// <summary>As far as anything laid can show, in the tree's space: the page, cut by every clip around what is being laid.</summary>
    private readonly Stack<LayoutRect> _visible = new();

    private bool _inking;

    /// <summary>Whether the innermost piece open holds no piece yet: what is painted now is its own marks, painted before any it will hold.</summary>
    private bool _bare;

    /// <summary>Where each letter of the words being laid is written, gathered here so a showing's letters are counted into one list.</summary>
    private readonly List<int> _letterFrom = [];

    private readonly List<int> _letterTo = [];

    /// <summary>The words being laid, and where along their line each of their characters stands.</summary>
    private readonly StringBuilder _says = new();

    private readonly List<double> _placedFrom = [];

    private readonly List<double> _placedTo = [];

    private PdfPageLaying(LayoutBuilder into, Shared shared, LayoutMatrix scale, bool words, LayoutRect visible)
    {
        _into = into;
        _shared = shared;
        _scale = scale;
        _words = words;
        _visible.Push(visible);
    }

    private ILayoutMedium Medium => _shared.Medium;

    private LayoutRect Visible => _visible.Peek();

    /// <summary>Lays <paramref name="drawing"/> — the page <paramref name="page"/> was read into — at <paramref name="at"/>, on its paper.</summary>
    public static void Page(LayoutBuilder into, ILayoutMedium medium, ContentPart page, PdfPageDrawing drawing, LayoutPoint at)
    {
        var scale = LayoutMatrix.Scaling(PdfPageMeasure.DipsPerPoint, PdfPageMeasure.DipsPerPoint);
        var paper = new LayoutRect(0, 0, drawing.Size.Width * PdfPageMeasure.DipsPerPoint, drawing.Size.Height * PdfPageMeasure.DipsPerPoint);
        var laying = new PdfPageLaying(into, new Shared(medium, page), scale, words: true, paper);

        // Paper is white whatever the window's colours: a page is shown as it prints.
        into.Open(PdfPieceKinds.Page, page, at, paints: new LayoutPaint(Clip: medium.Rectangle(paper)));
        into.PageOn(paper);
        into.Draw(new WashMark(paper, medium.Ink(Paper)));

        // What the page draws is a group of its own, laid on its paper only once it is whole: a blend on the page blends with what the
        // page has painted, never with its paper (11.4.7).
        laying.Open(PdfPieceKinds.Group, paints: new LayoutPaint(Isolated: true));
        laying.Walk(drawing.Content);
        laying.Close();

        foreach (var link in drawing.Links) laying.Link(link);

        into.Close();
    }

    // ── Pieces ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Draws a mark where the painting has reached: onto the innermost piece open while it holds no piece yet, and otherwise into the
    /// ink piece open after the last it holds, opening one where none is.
    /// </summary>
    private void Draw(LayoutMark mark)
    {
        if (!_bare && !_inking)
        {
            _into.Open(PdfPieceKinds.Ink);
            _inking = true;
        }

        _into.Draw(mark);
    }

    /// <summary>Opens a piece where the painting has reached, after the ink before it.</summary>
    private void Open(string kind, ISourcePart? part = null, LayoutPaint? paints = null)
    {
        EndInk();
        _into.Open(kind, part, paints: paints);
        _bare = true;
    }

    /// <summary>Closes the innermost piece, and the ink gathered last inside it: the piece around it holds a piece now.</summary>
    private void Close()
    {
        EndInk();
        _into.Close();
        _bare = false;
    }

    private void EndInk()
    {
        if (!_inking) return;

        _inking = false;
        _into.Close();
    }

    // ── What a page draws ─────────────────────────────────────────────────

    private void Walk(PdfDrawing drawing)
    {
        foreach (var drawn in drawing.Children)
        {
            switch (drawn)
            {
                case PdfDrawing group: Group(group); break;
                case PdfDrawnPath path: Path(path); break;
                case PdfDrawnText text: Text(text); break;
                case PdfDrawnPicture picture: Picture(picture); break;
                case PdfDrawnShading shading: Shading(shading); break;
            }
        }
    }

    /// <summary>
    /// A group that changes how what it holds looks is a piece of its own, carrying the change; one that only keeps its drawings
    /// together — a form, a transparency group at full strength — lays them where it is.
    /// </summary>
    private void Group(PdfDrawing group)
    {
        if (!group.Affects)
        {
            Walk(group);
            return;
        }

        var clip = group.Clip is { IsEmpty: false } contour ? contour.Shaped(Medium, _scale, group.ClipEvenOdd) : null;
        var mask = group.Mask is { } soft ? Mask(soft, group) : null;

        Open(PdfPieceKinds.Group, paints: new LayoutPaint(Clip: clip, Opacity: group.Opacity, Mask: mask, Blend: group.Blend, Isolated: group.Isolated));
        _visible.Push(clip is null ? Visible : LayoutRect.Intersect(Visible, clip.Bounds));

        Walk(group);

        _visible.Pop();
        Close();
    }

    /// <summary>A soft mask's drawing laid on its own, as the ink whose alpha or brightness says how much of the group shows.</summary>
    private LayoutInk Mask(PdfMaskDrawn mask, PdfDrawing masked)
    {
        var reach = LayoutRect.Intersect(PdfGeometry.Transform(masked.Bounds, _scale), Visible);
        var drawn = Alone(mask.Group, _scale, words: false, Visible);

        return Medium.MaskInk(drawn, mask.Reads, mask.Backdrop, mask.Transfer, reach);
    }

    /// <summary><paramref name="drawing"/> laid as a tree of its own, through <paramref name="scale"/>: a mask's, a pattern cell's.</summary>
    private LayoutPiece Alone(PdfDrawing drawing, LayoutMatrix scale, bool words, LayoutRect visible)
    {
        var build = new LayoutBuilder(Medium);
        var laying = new PdfPageLaying(build, _shared, scale, words, visible);

        laying.Open(PdfPieceKinds.Group);
        laying.Walk(drawing);
        laying.Close();

        return build.Seal().Root;
    }

    private void Path(PdfDrawnPath path)
    {
        var toTree = path.ToPage * _scale;

        if (path.Fill is { } fill) Fill(path.Contour.Shaped(Medium, toTree, path.EvenOdd), fill);
        if (path.Stroke is { } stroke && Ink(stroke) is { } ink) Stroke(path.Contour, toTree, path.EvenOdd, ink, path.Style);
    }

    /// <summary>
    /// A line along <paramref name="contour"/>, never thinner than a device-independent pixel — the thinnest a page laid once for
    /// every zoom can promise, and how thin PDF draws a width of nothing. Through a placement that stretches one way more than the
    /// other the line is thicker across one way than the other, which no stroke is: its outline is widened where it was drawn, where
    /// its pen is round, and filled through the placement. A mitred line with a join past its miter limit is bevelled there, as PDF
    /// bevels it, and keeps its miters everywhere else (<see cref="PdfMiters"/>).
    /// </summary>
    private void Stroke(PdfContour contour, LayoutMatrix toTree, bool evenOdd, LayoutInk ink, PdfStrokeStyle style)
    {
        var scale = PdfGeometry.MeanScale(toTree);
        var width = scale <= 0 || style.Width * scale >= 1 ? style.Width : 1 / scale;
        if (width <= 0) return;

        var dashes = Dashes(style, width);
        StrokeEnds Ends(StrokeJoin join) => new(style.Cap, style.Cap, style.Cap, join, Math.Max(style.MiterLimit, 1),
                                                style.Dashes.Count > 0 ? style.DashPhase / width : 0);

        if (PdfGeometry.IsUniform(toTree))
        {
            var shape = contour.Shaped(Medium, toTree, evenOdd);
            var thickness = width * scale;
            if (Miters(contour, toTree, width, style, scale) is { } restored)
                Draw(new GeometryMark(Outlined(shape, Medium.Stroke(ink, thickness, dashes, Ends(StrokeJoin.Bevel)), restored), ink, null));
            else
                Line(shape, Medium.Stroke(ink, thickness, dashes, Ends(style.Join)), style, contour.Joins);

            return;
        }

        var drawn = contour.Shaped(Medium, LayoutMatrix.Identity, evenOdd);
        var widened = Miters(contour, LayoutMatrix.Identity, width, style, 1) is { } miters
            ? Outlined(drawn, Medium.Stroke(ink, width, dashes, Ends(StrokeJoin.Bevel)), miters)
            : Medium.Widen(drawn, Medium.Stroke(ink, width, dashes, Ends(style.Join)));
        Draw(new GeometryMark(Medium.Transformed(widened, toTree), ink, null));
    }

    /// <summary>
    /// <paramref name="shape"/> drawn as a line, the piece it is drawn on reaching as far as the line paints. A mark covers its outline,
    /// and a line paints past that — a straight one covers nothing across — so without this a piece holding only lines, blended into
    /// what is under it, would have no room to blend them in. <paramref name="joins"/> says whether its steps meet anywhere.
    /// </summary>
    private void Line(LayoutShape shape, LayoutStroke stroke, PdfStrokeStyle style, bool joins)
    {
        Draw(new GeometryMark(shape, null, stroke));

        var outline = shape.Bounds;
        if (outline.IsEmpty) return;

        // Half the line's width either side, as far as a square end's corner, and where it has joins, as far as a miter its limit lets out.
        var past = stroke.Thickness / 2 * Math.Max(joins && style.Join == StrokeJoin.Miter ? Math.Max(style.MiterLimit, 1) : 1,
                                                   style.Cap == StrokeCap.Square ? Math.Sqrt(2) : 1);
        _into.Covers(LayoutRect.Inflate(outline, past, past));
    }

    /// <summary>
    /// The miters a mitred line <paramref name="width"/> wide lacks at its joins within its limit once those past it are bevelled,
    /// through <paramref name="through"/> at <paramref name="scale"/> of its units; null where no join is past the limit, or the line is
    /// not mitred, and its own stroke draws it as it stands.
    /// </summary>
    private LayoutShape? Miters(PdfContour contour, LayoutMatrix through, double width, PdfStrokeStyle style, double scale)
    {
        if (style.Join != StrokeJoin.Miter || width <= 0) return null;

        var dashes = new double[style.Dashes.Count];
        for (var at = 0; at < dashes.Length; at++) dashes[at] = style.Dashes[at] * scale;

        return PdfMiters.Restored(Medium, contour, through, width * scale, Math.Max(style.MiterLimit, 1), dashes, style.DashPhase * scale);
    }

    /// <summary>
    /// A line as the area it covers: its outline widened with bevelled joins, and <paramref name="miters"/> given back to the joins within
    /// its limit, filled as one so that a translucent line does not cover itself twice.
    /// </summary>
    private LayoutShape Outlined(LayoutShape shape, LayoutStroke bevelled, LayoutShape miters) =>
        Medium.Group([Medium.Widen(shape, bevelled), miters], evenOdd: false);

    /// <summary>A dash pattern as a stroke takes it: in lengths of the line's width, an odd count said twice over as PDF repeats it.</summary>
    private static double[] Dashes(PdfStrokeStyle style, double width)
    {
        if (style.Dashes.Count == 0) return [];

        var repeat = style.Dashes.Count % 2 == 0 ? 1 : 2;
        var dashes = new double[style.Dashes.Count * repeat];
        for (var at = 0; at < dashes.Length; at++) dashes[at] = style.Dashes[at % style.Dashes.Count] / width;

        return dashes;
    }

    /// <summary>An area filled with a paint: a colour, a shading as far as it paints, or a pattern.</summary>
    private void Fill(LayoutShape area, PdfFill fill)
    {
        switch (fill)
        {
            case PdfFillShading shading:
                Shaded(area, shading.Shading, shading.ToPage * _scale, shading.Alpha, pattern: true);
                break;

            default:
                if (Ink(fill) is { } ink) Draw(new GeometryMark(area, ink, null));
                break;
        }
    }

    /// <summary>A paint as one ink, or null where it paints nothing.</summary>
    private LayoutInk? Ink(PdfFill fill) => fill switch
    {
        PdfFillColour colour => Medium.Ink(colour.Colour),
        PdfFillShading { Shading.Mesh: { } mesh } shading => Meshed(mesh, shading.ToPage * _scale, shading.Alpha) is { } painted
            ? Medium.PictureInk(painted.Picture, painted.Box, LayoutMatrix.Identity)
            : null,
        PdfFillShading shading => Gradient(shading.Shading, shading.ToPage * _scale, shading.Alpha),
        PdfFillTiles tiles => Tiles(tiles),
        _ => null,
    };

    /// <summary>
    /// An area painted with a shading: a gradient as far as the shading paints — one that does not extend past its ends leaves the
    /// rest unpainted — or a mesh's pixels. A shading used as a pattern fills the rest with its background, where it names one.
    /// </summary>
    private void Shaded(LayoutShape area, PdfSmooth smooth, LayoutMatrix toTree, double alpha, bool pattern)
    {
        if (smooth.Mesh is { } mesh)
        {
            if (pattern && smooth.Background is { } under) Draw(new GeometryMark(area, Medium.Ink(Faded(under, alpha)), null));
            if (Meshed(mesh, toTree, alpha) is { } painted) Draw(new GeometryMark(area, Medium.PictureInk(painted.Picture, painted.Box, LayoutMatrix.Identity), null));

            return;
        }

        if (Gradient(smooth, toTree, alpha) is not { } ink) return;

        if (Reach(smooth, toTree) is not { } reach)
        {
            Draw(new GeometryMark(area, ink, null));
            return;
        }

        if (pattern && smooth.Background is { } background)
            Draw(new GeometryMark(Medium.Combine(area, reach, ShapeCombine.Exclude), Medium.Ink(Faded(background, alpha)), null));

        Draw(new GeometryMark(Medium.Combine(area, reach, ShapeCombine.Intersect), ink, null));
    }

    /// <summary>An axial or radial shading as the gradient it is, through <paramref name="toTree"/>.</summary>
    private LayoutInk? Gradient(PdfSmooth smooth, LayoutMatrix toTree, double alpha)
    {
        var stops = smooth.Stops.Select(stop => (Faded(stop.Colour, alpha), stop.Offset)).ToList();
        var c = smooth.Coordinates;

        return smooth.Kind switch
        {
            PdfSmoothKind.Axial when c.Count >= 4 && stops.Count > 0 =>
                Medium.LinearGradient(stops, new LayoutPoint(c[0], c[1]), new LayoutPoint(c[2], c[3]), toTree),
            PdfSmoothKind.Radial when c.Count >= 6 && stops.Count > 0 =>
                Medium.RadialGradient(stops, new LayoutPoint(c[0], c[1]), c[2], new LayoutPoint(c[3], c[4]), c[5], toTree),
            _ => null,
        };
    }

    /// <summary>
    /// Where a shading that does not extend past its ends paints, in the tree's space: the band between an axial shading's end lines,
    /// or a radial one's outer circle less its inner one. Null where it paints everywhere — a gradient pads with its end colours,
    /// which is what extending means.
    /// </summary>
    private LayoutShape? Reach(PdfSmooth smooth, LayoutMatrix toTree)
    {
        if (smooth.ExtendStart && smooth.ExtendEnd || !toTree.HasInverse) return null;

        var c = smooth.Coordinates;

        // Everywhere the shading could show, said in its own space: a length fixed in the shading's units reaches a different
        // distance on every page, and falls short where those units are small.
        var everywhere = PdfGeometry.Transform(PdfGeometry.Everywhere, toTree.Inverted());
        var far = Math.Sqrt((everywhere.Width * everywhere.Width) + (everywhere.Height * everywhere.Height));

        LayoutShape reach;
        if (smooth.Kind == PdfSmoothKind.Axial)
        {
            var (from, to) = (new LayoutPoint(c[0], c[1]), new LayoutPoint(c[2], c[3]));
            var (dx, dy) = (to.X - from.X, to.Y - from.Y);
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length == 0) return null;

            var (ux, uy) = (dx / length, dy / length);
            var (ax, ay) = (-uy * far, ux * far);
            var back = smooth.ExtendStart ? new LayoutPoint(from.X - (ux * far), from.Y - (uy * far)) : from;
            var forth = smooth.ExtendEnd ? new LayoutPoint(to.X + (ux * far), to.Y + (uy * far)) : to;

            var band = Medium.Outline(evenOdd: false);
            band.Begin(new LayoutPoint(back.X + ax, back.Y + ay), filled: true, closed: true, stroked: false);
            band.LineTo(new LayoutPoint(forth.X + ax, forth.Y + ay));
            band.LineTo(new LayoutPoint(forth.X - ax, forth.Y - ay));
            band.LineTo(new LayoutPoint(back.X - ax, back.Y - ay));
            reach = band.Close();
        }
        else
        {
            var big = c[5] >= c[2];
            var outer = big ? (Centre: new LayoutPoint(c[3], c[4]), Radius: c[5]) : (Centre: new LayoutPoint(c[0], c[1]), Radius: c[2]);
            var inner = big ? (Centre: new LayoutPoint(c[0], c[1]), Radius: c[2]) : (Centre: new LayoutPoint(c[3], c[4]), Radius: c[5]);
            var (outerExtends, innerExtends) = big ? (smooth.ExtendEnd, smooth.ExtendStart) : (smooth.ExtendStart, smooth.ExtendEnd);

            var disc = outerExtends ? Medium.Rectangle(everywhere) : Medium.Ellipse(outer.Centre, outer.Radius, outer.Radius);
            reach = innerExtends || inner.Radius <= 0
                ? disc
                : Medium.Combine(disc, Medium.Ellipse(inner.Centre, inner.Radius, inner.Radius), ShapeCombine.Exclude);
        }

        return Medium.Transformed(reach, toTree);
    }

    /// <summary>
    /// A mesh painted into pixels as far as it reaches inside what shows, at twice the layout's resolution or as fine as
    /// <see cref="MeshPixels"/> allows — and where those pixels stand in the tree's space; null where nothing of it shows.
    /// </summary>
    private (LayoutPicture Picture, LayoutRect Box)? Meshed(PdfTriangles mesh, LayoutMatrix toTree, double alpha)
    {
        var region = LayoutRect.Intersect(PdfGeometry.Transform(mesh.Bounds, toTree), Visible);
        if (region.IsEmpty || region.Width <= 0 || region.Height <= 0 || mesh.Triangles.Count == 0) return null;

        var resolution = Math.Min(MeshResolution, Math.Sqrt(MeshPixels / (region.Width * region.Height)));
        var (width, height) = ((int)Math.Ceiling(region.Width * resolution), (int)Math.Ceiling(region.Height * resolution));
        var toPixels = toTree * LayoutMatrix.Translation(-region.X, -region.Y) * LayoutMatrix.Scaling(resolution, resolution);

        return PdfMeshPixels.Paint(mesh, toPixels, width, height, alpha) is { } pixels
            ? (Medium.Picture(pixels), new LayoutRect(region.X, region.Y, width / resolution, height / resolution))
            : null;
    }

    /// <summary>A tiling pattern: its cell laid once in pattern space, and repeated through the pattern's placement onto the page.</summary>
    private LayoutInk Tiles(PdfFillTiles tiles)
    {
        if (!_shared.Cells.TryGetValue(tiles.Cell, out var cell))
            _shared.Cells[tiles.Cell] = cell = Alone(tiles.Cell, LayoutMatrix.Identity, words: false, PdfGeometry.Everywhere);

        var ink = Medium.TileInk(cell, tiles.Bounds, tiles.Step, tiles.ToPage * _scale, Visible, tiles.Tint is { } tint ? Medium.Ink(tint) : null);

        return tiles.Alpha < 1 ? Medium.Faded(ink, tiles.Alpha) : ink;
    }

    /// <summary>A run of text: its glyphs as one outline filled or stroked as its rendering mode says, and over them its words.</summary>
    private void Text(PdfDrawnText text)
    {
        Open(PdfPieceKinds.Text);

        if (text.Fill is not null || text.Stroke is not null)
        {
            ShapeBuilder? outline = null;
            foreach (var glyph in text.Glyphs)
            {
                if (glyph.Outline is not { IsEmpty: false } contour) continue;

                outline ??= Medium.Outline(evenOdd: false);
                contour.Into(outline, glyph.ToPage * _scale);
            }

            if (outline?.Close() is { } shape)
            {
                if (text.Fill is { } fill) Fill(shape, fill);
                if (text.Stroke is { } stroke && Ink(stroke) is { } ink) StrokeShape(shape, ink, text.Style);
            }
        }

        if (_words && !text.Vertical) Words(text);

        Close();
    }

    /// <summary>Glyph outlines stroked: their width already in page space, never thinner than a device-independent pixel.</summary>
    private void StrokeShape(LayoutShape shape, LayoutInk ink, PdfStrokeStyle style)
    {
        var scale = PdfGeometry.MeanScale(_scale);
        var thickness = Math.Max(style.Width * scale, 1);
        var ends = new StrokeEnds(style.Cap, style.Cap, style.Cap, style.Join, Math.Max(style.MiterLimit, 1),
                                  style.Dashes.Count > 0 ? style.DashPhase * scale / thickness : 0);

        Line(shape, Medium.Stroke(ink, thickness, Dashes(style, thickness / Math.Max(scale, 1e-9)), ends), style, joins: true);
    }

    /// <summary>
    /// The run's words: each stretch of glyphs written on this page in the order their strings write them one piece, mapping each of
    /// its letters to what set it; glyphs set by nothing on this page — a string written elsewhere — a piece standing for nothing.
    /// </summary>
    private void Words(PdfDrawnText text)
    {
        var glyphs = text.Glyphs;

        for (var first = 0; first < glyphs.Count;)
        {
            if (glyphs[first].Text.Length == 0)
            {
                first++;
                continue;
            }

            var after = first + 1;
            if (WrittenIn(glyphs[first]) is not { } written)
            {
                while (after < glyphs.Count && WrittenIn(glyphs[after]) is null) after++;
                Set(text, first, after, null, null);
            }
            else
            {
                after = Letters(glyphs, first, written, out var part, out var letters);
                Set(text, first, after, part, letters);
            }

            first = after;
        }
    }

    /// <summary>
    /// The glyphs from <paramref name="first"/> that one piece of words stands for — each written on this page after the one before it,
    /// a glyph saying nothing (one an <c>/ActualText</c> said for) only widening what the letters before it are set across — and where
    /// each of their letters is written: null where each is the one character at its place.
    /// </summary>
    private int Letters(IReadOnlyList<PdfDrawnGlyph> glyphs, int first, ContentPart written, out ISourcePart part, out LayoutLetters? letters)
    {
        var holder = written;
        var (from, to) = Stretch(glyphs[first], written);
        var (start, plain) = (from, true);
        _letterFrom.Clear();
        _letterTo.Clear();

        var after = first;
        while (true)
        {
            foreach (var _ in glyphs[after].Text)
            {
                plain &= from == start + _letterFrom.Count && to == from + 1;
                _letterFrom.Add(from);
                _letterTo.Add(to);
            }

            if (++after == glyphs.Count || WrittenIn(glyphs[after]) is not { } next) break;

            var (nextFrom, nextTo) = Stretch(glyphs[after], next);
            if (!LayoutLetters.Continues(from, to, nextFrom, nextTo)) break;

            // The piece stands for what holds every string it shows: the string, or the array of them a showing spaces.
            var widened = holder;
            while (widened is not null && (next.Start < widened.Start || next.End() > widened.End())) widened = widened.Parent;
            if (widened is null) break;

            (holder, from, to) = (widened, nextFrom, nextTo);
        }

        // A letter to a character, every character of the stretch a letter — not where a glyph saying nothing ends it.
        plain &= to - start == _letterFrom.Count;

        part = new PartSlice(holder, start - holder.Start, to - start);
        letters = plain ? null : new LayoutLetters([.. _letterFrom.Select(at => at - start)], [.. _letterTo.Select(at => at - start)]);
        return after;
    }

    /// <summary>Where in the document the characters that set a glyph are — read as the words are laid, never kept.</summary>
    private static (int From, int To) Stretch(PdfDrawnGlyph glyph, ContentPart written) =>
        (written.Start + glyph.Spelled.Start, written.Start + glyph.Spelled.Start + glyph.Spelled.Length);

    /// <summary>The string on this page that set a glyph, or null where it was written elsewhere.</summary>
    private ContentPart? WrittenIn(PdfDrawnGlyph glyph) => glyph.Written is { } written ? _shared.PartOf(written) : null;

    /// <summary>
    /// The glyphs from <paramref name="first"/> up to <paramref name="after"/> as words a caret can stand in — where they stand for
    /// <paramref name="part"/>, their letters written there as <paramref name="letters"/> says: each letter placed along the run's
    /// baseline from its glyph's origin to its advance, as tall as the font's ascent and descent — so a press on a glyph lands on the
    /// letter it draws, and nothing is shaped to know where that is.
    /// </summary>
    private void Set(PdfDrawnText text, int first, int after, ISourcePart? part, LayoutLetters? letters)
    {
        var (start, last) = (text.Glyphs[first].ToPage * _scale, text.Glyphs[after - 1]);
        var origin = start.Transform(new LayoutPoint(0, 0));
        var end = (last.ToPage * _scale).Transform(new LayoutPoint(last.Advance, 0));
        var (dx, dy) = (end.X - origin.X, end.Y - origin.Y);
        var along = Math.Sqrt((dx * dx) + (dy * dy));
        var up = start.Transform(new LayoutVector(0, 1));
        var em = Math.Sqrt((up.X * up.X) + (up.Y * up.Y));
        if (along <= 0 || em <= 0) return;

        var (acrossX, acrossY) = (dx / along, dy / along);
        double Along(LayoutPoint point) => ((point.X - origin.X) * acrossX) + ((point.Y - origin.Y) * acrossY);

        _says.Clear();
        _placedFrom.Clear();
        _placedTo.Clear();
        for (var at = first; at < after; at++)
        {
            var glyph = text.Glyphs[at];
            var toTree = glyph.ToPage * _scale;
            Place(glyph.Text, Along(toTree.Transform(new LayoutPoint(0, 0))), Along(toTree.Transform(new LayoutPoint(glyph.Advance, 0))));
        }

        var words = new LayoutPlacedText(_says.ToString(), [.. _placedFrom], [.. _placedTo], (text.Ascent - text.Descent) * em, text.Ascent * em);
        var turn = LayoutMatrix.Translation(0, -words.Baseline)
                   * LayoutMatrix.Rotation(Math.Atan2(dy, dx) * 180 / Math.PI)
                   * LayoutMatrix.Translation(origin.X, origin.Y);

        Open(LayoutPieces.Words, part, new LayoutPaint(Turn: [Medium.Turn(turn)]));
        _into.Words(new LayoutWords(words, default, Maps: part is not null, Letters: letters));
        _into.Covers(words.Covers(default, 0, words.Text.Length));
        Close();
    }

    /// <summary>
    /// Places what one glyph says between <paramref name="from"/> and <paramref name="to"/> along the line: each of its letters — a
    /// character and the marks or surrogate set with it — an even share, so a ligature's letters each have a side to press; a glyph
    /// saying nothing only widens the letter before it.
    /// </summary>
    private void Place(string says, double from, double to)
    {
        (from, to) = (Math.Min(from, to), Math.Max(from, to));
        if (says.Length == 0)
        {
            if (_placedTo.Count > 0) _placedTo[^1] = Math.Max(_placedTo[^1], to);
            return;
        }

        var letters = StringInfo.ParseCombiningCharacters(says);
        var share = (to - from) / letters.Length;
        for (var letter = 0; letter < letters.Length; letter++)
        {
            var (begins, ends) = (from + (share * letter), from + (share * (letter + 1)));
            var next = letter + 1 < letters.Length ? letters[letter + 1] : says.Length;

            // A character set with the one before it stands at the letter's end, so a caret never lands inside a letter.
            for (var character = letters[letter]; character < next; character++)
            {
                _placedFrom.Add(character == letters[letter] ? begins : ends);
                _placedTo.Add(ends);
            }
        }

        _says.Append(says);
    }

    /// <summary>
    /// A picture where its placement puts it: upright and unturned, as nearly every picture is, a picture in a rectangle; turned,
    /// skewed or mirrored, the parallelogram it lands on filled with it. A picture that is a mask shows the paint it is set with
    /// through its set samples.
    /// </summary>
    private void Picture(PdfDrawnPicture drawn)
    {
        var box = new LayoutRect(0, 0, drawn.Picture.Pixels.Across, drawn.Picture.Pixels.Down);
        if (box.Width <= 0 || box.Height <= 0) return;

        // From the picture's pixels (row 0 at the top) to the unit square PDF draws pictures into (row 0 at y = 1), then on.
        var placed = new LayoutMatrix(1.0 / box.Width, 0, 0, -1.0 / box.Height, 0, 1) * drawn.ToPage * _scale;
        var area = Medium.Transformed(Medium.Rectangle(box), placed);

        LayoutPicture picture;
        if (drawn.Stencil is PdfFillColour { Colour: var colour })
        {
            // A stencil in one colour is a picture in that colour: drawn as one, it is smoothed as any picture is where it is shown
            // smaller than its samples, which a mask of its bits is not — a scanned page is a stencil four times finer than the screen.
            picture = drawn.Picture.Tinted(Medium, colour);
        }
        else if (drawn.Stencil is { } paint)
        {
            Open(PdfPieceKinds.Group, paints: new LayoutPaint(Opacity: drawn.Opacity, Mask: Medium.PictureInk(drawn.Picture.For(Medium), box, placed)));
            Fill(area, paint);
            Close();
            return;
        }
        else
        {
            picture = drawn.Picture.For(Medium);
        }

        var faded = drawn.Opacity < 1;
        if (faded) Open(PdfPieceKinds.Group, paints: new LayoutPaint(Opacity: drawn.Opacity));

        if (placed is { M12: 0, M21: 0, M11: > 0, M22: > 0 }) Draw(new PictureMark(picture, PdfGeometry.Transform(box, placed)));
        else Draw(new GeometryMark(area, Medium.PictureInk(picture, box, placed), null));

        if (faded) Close();
    }

    /// <summary>A shading painted over what shows (<c>sh</c>): as far as its own box, where it names one, and no background.</summary>
    private void Shading(PdfDrawnShading drawn)
    {
        var toTree = drawn.ToPage * _scale;
        var area = drawn.Shading.Bounds is { } box ? Medium.Transformed(Medium.Rectangle(box), toTree) : Medium.Rectangle(Visible);

        Shaded(area, drawn.Shading, toTree, drawn.Opacity, pattern: false);
    }

    /// <summary>
    /// A link: a piece covering its area that a press lands on, holding nothing, since a press means the deepest piece standing where
    /// it lands and a piece holding others is never that.
    /// </summary>
    private void Link(PdfLinkArea link)
    {
        var href = link.Address ?? (link.Page is { } page ? new PdfPageLink(page, link.Top).Href : null);
        if (href is null) return;

        var area = PdfGeometry.Transform(link.Area, _scale);

        Open(PdfPieceKinds.Link);
        _into.Covers(area);
        _into.Occupies(Medium.Rectangle(area));
        _into.Links(href, link.Address);
        Close();
    }

    private static LayoutColor Faded(LayoutColor colour, double alpha) =>
        alpha >= 1 ? colour : new LayoutColor((byte)Math.Round(colour.A * Math.Clamp(alpha, 0, 1)), colour.R, colour.G, colour.B);

    /// <summary>What every laying of one page shares: its medium and style, the parts its words stand for, and what was laid once for it.</summary>
    private sealed class Shared(ILayoutMedium medium, ContentPart page)
    {
        private Dictionary<ContentNode, ContentPart>? _parts;
        public ILayoutMedium Medium { get; } = medium;

        /// <summary>Pattern cells laid, by the drawing each is — laid once however often the page paints with it.</summary>
        public Dictionary<PdfDrawing, LayoutPiece> Cells { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The part of what was read <paramref name="written"/> is — a string the page wrote — or null for one written elsewhere.</summary>
        public ContentPart? PartOf(ContentNode written)
        {
            if (_parts is null)
            {
                _parts = new Dictionary<ContentNode, ContentPart>(ReferenceEqualityComparer.Instance);
                foreach (var part in page.SelfAndDescendants())
                    if (part.Node.Kind is PdfKinds.String or PdfKinds.Hex) _parts.TryAdd(part.Node, part);
            }

            return _parts.GetValueOrDefault(written);
        }
    }
}
