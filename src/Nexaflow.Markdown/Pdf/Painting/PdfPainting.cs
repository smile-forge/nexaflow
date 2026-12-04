using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// What a stretch of a page's operations draws, worked out an operation at a time with the graphics state PDF keeps (ISO 32000-1,
/// 8.4): the paths, text, pictures and shadings painted, gathered into the groups clips, forms, transparency and marked content
/// put them in — a page's drawing (<see cref="PdfDrawing"/>), placed in page space through <c>output</c>.
///
/// <para>
/// One operation that cannot be carried out on what it was given — a resource that is not there, an operand that is not a
/// number — costs what it would have drawn and nothing after it, and is said (<see cref="PdfOmission"/>). What is drawn by other
/// content — a form, a pattern's cell, a soft mask's group, a Type 3 glyph — is drawn by a painting of its own, as deep as
/// <see cref="Deepest"/> and never round a loop.
/// </para>
/// </summary>
internal sealed partial class PdfPainting
{
    /// <summary>How deep content drawn by other content is followed — forms in forms, patterns in glyphs — before the rest is left out.</summary>
    private const int Deepest = 12;

    private readonly PdfReach _reach;
    private readonly IPdfResources? _resources;
    private readonly LayoutMatrix _output;
    private readonly PdfPaintingLog _log;
    private readonly bool _onPage;
    private readonly int _depth;

    private GraphicsState _state;
    private readonly Stack<GraphicsState> _saved = new();
    private readonly Frame _root = new(PdfDrawingRole.Root);
    private readonly Stack<Frame> _frames = new();
    private Frame? _nextFrame;

    /// <summary>The matrix each stream being read started from — the page's, or a form's in its place — what a pattern is placed by.</summary>
    private readonly Stack<LayoutMatrix> _bases = new();

    /// <summary>The resources the stream being read names things from.</summary>
    private ContentNode? _resourcesInForce;

    private readonly PdfContour.Writer _path = new();
    private bool? _pendingClipEvenOdd;

    /// <summary>What of the page the clips in force leave showing, in page space: text wholly outside it is no part of the page shown.</summary>
    private LayoutRect _visible;

    private readonly Stack<LayoutRect> _savedVisible = new();

    private int _hidden;
    private readonly Stack<Marked> _marked = new();
    private string? _actualText;
    private bool _actualPending;

    /// <summary>The marked content of the page's own streams what is drawn now lies in, where the log gathers where each lies.</summary>
    private int? _mcid;

    /// <param name="reach">The objects the page reaches.</param>
    /// <param name="resources">Whoever read the document, answering what its text does not say; null where none does, so only what
    /// the text says is drawn.</param>
    /// <param name="output">From the space the first stream's matrix maps into to the space the drawing is placed in: page space for
    /// a page, a mask or an appearance; pattern space for a pattern's cell.</param>
    /// <param name="log">What the page could not carry, and what it worked out once for all its streams.</param>
    /// <param name="onPage">Whether what the stream draws lands on a page, where a blend has a backdrop and text is the page's.</param>
    /// <param name="shown">The page as shown, in page space — what the clips narrow.</param>
    /// <param name="depth">How deep inside other content this painting is.</param>
    public PdfPainting(PdfReach reach, IPdfResources? resources, LayoutMatrix output, PdfPaintingLog log, bool onPage, LayoutRect shown, int depth = 0)
    {
        _reach = reach;
        _resources = resources;
        _output = output;
        _log = log;
        _onPage = onPage;
        _depth = depth;
        _visible = shown;
        _state = new GraphicsState();
        _frames.Push(_root);
    }

    /// <summary>
    /// What <paramref name="contents"/> draw, one after another as one stream, naming things from <paramref name="resources"/>, the
    /// first drawn through <paramref name="matrix"/>.
    /// </summary>
    public PdfDrawing Paint(IEnumerable<ContentNode> contents, ContentNode? resources, LayoutMatrix matrix)
    {
        _state.Ctm = matrix;
        _bases.Push(matrix);
        _resourcesInForce = _reach.Resolved(resources);

        Save();
        foreach (var content in contents) Operations(content);
        Restore();

        return Finish();
    }

    /// <summary>
    /// What the form <paramref name="form"/> draws on its own — a soft mask's group, an annotation's appearance — placed by
    /// <paramref name="matrix"/> as though drawn where that matrix is in force.
    /// </summary>
    public PdfDrawing PaintForm(ContentNode form, LayoutMatrix matrix, string tag, PdfDrawingRole role)
    {
        _state.Ctm = matrix;
        _bases.Push(matrix);
        Form(form, tag, role);

        return Finish();
    }

    private PdfDrawing Finish()
    {
        FlushRun();
        while (_frames.Count > 1) _frames.Pop();

        return _root.Build();
    }

    // ── Operations ──────────────────────────────────────────────────────────

    /// <summary>Every operation of a stream, in order, each on its own so that one failing costs only itself.</summary>
    private void Operations(ContentNode content)
    {
        foreach (var part in content.Children)
        {
            if (part.Kind == PdfKinds.InlineImage)
            {
                Guarded("BI", () => InlineImage(part));
                continue;
            }

            if (part.Kind != PdfKinds.Operation || part.Trouble is not null) continue;

            var operands = new List<ContentNode>(part.Children.Count);
            string? name = null;
            foreach (var piece in part.Children)
            {
                if (piece.Kind == PdfKinds.Operator) name = piece.Text;
                else if (piece.Role != Roles.Trivia && piece.Kind != Kinds.Comment) operands.Add(piece);
            }

            if (name is not null) Guarded(name, () => Operate(name, operands));
        }
    }

    private void Guarded(string name, Action operate)
    {
        try
        {
            operate();
        }
        catch (Exception failure) when (failure is not (OperationCanceledException or OutOfMemoryException or InsufficientExecutionStackException))
        {
            Omitted(PdfOmissionKind.DamagedContent, $"{name}: {failure.Message}");
        }
    }

    private void Operate(string name, List<ContentNode> operands)
    {
        // A Type 3 glyph that said it is a shape (d1) is painted in the colour it is set in, whatever colours it sets.
        if (_uncoloured && name is "CS" or "cs" or "SC" or "SCN" or "sc" or "scn" or "G" or "g" or "RG" or "rg" or "K" or "k") return;

        switch (name)
        {
            // General graphics state.
            case "q": Save(); break;
            case "Q": Restore(); break;
            case "cm": _state.Ctm = Matrix(operands) * _state.Ctm; break;
            case "w": _state.LineWidth = Number(operands, 0); break;
            case "J": _state.Cap = Cap((int)Number(operands, 0)); break;
            case "j": _state.Join = Join((int)Number(operands, 0)); break;
            case "M": _state.MiterLimit = Number(operands, 0); break;
            case "d": Dash(operands.ElementAtOrDefault(0), operands.ElementAtOrDefault(1)); break;
            case "gs": NamedState(Resource("ExtGState", operands)); break;
            case "ri" or "i": break;

            // Paths.
            case "m": _path.MoveTo(Number(operands, 0), Number(operands, 1)); break;
            case "l": if (!_path.IsEmpty) _path.LineTo(Number(operands, 0), Number(operands, 1)); break;
            case "c":
                if (!_path.IsEmpty) _path.CubicTo(Number(operands, 0), Number(operands, 1), Number(operands, 2), Number(operands, 3), Number(operands, 4), Number(operands, 5));
                break;
            case "v":
                if (!_path.IsEmpty)
                {
                    var from = _path.Current;
                    _path.CubicTo(from.X, from.Y, Number(operands, 0), Number(operands, 1), Number(operands, 2), Number(operands, 3));
                }

                break;
            case "y":
                if (!_path.IsEmpty) _path.CubicTo(Number(operands, 0), Number(operands, 1), Number(operands, 2), Number(operands, 3), Number(operands, 2), Number(operands, 3));
                break;
            case "h": _path.Close(); break;
            case "re": _path.Rectangle(Number(operands, 0), Number(operands, 1), Number(operands, 2), Number(operands, 3)); break;

            // Painting them.
            case "S": PaintPath(fill: null, stroke: true); break;
            case "s": _path.Close(); PaintPath(fill: null, stroke: true); break;
            case "f" or "F": PaintPath(fill: false, stroke: false); break;
            case "f*": PaintPath(fill: true, stroke: false); break;
            case "B": PaintPath(fill: false, stroke: true); break;
            case "B*": PaintPath(fill: true, stroke: true); break;
            case "b": _path.Close(); PaintPath(fill: false, stroke: true); break;
            case "b*": _path.Close(); PaintPath(fill: true, stroke: true); break;
            case "n": FinishPath(_path.Take()); break;
            case "W": _pendingClipEvenOdd = false; break;
            case "W*": _pendingClipEvenOdd = true; break;

            // Colour.
            case "CS": _state.Stroke = Colouring.In(Space(operands.ElementAtOrDefault(0))); break;
            case "cs": _state.Fill = Colouring.In(Space(operands.ElementAtOrDefault(0))); break;
            case "SC" or "SCN": _state.Stroke = Coloured(_state.Stroke, operands); break;
            case "sc" or "scn": _state.Fill = Coloured(_state.Fill, operands); break;
            case "G": _state.Stroke = Device(PdfColourSpace.Gray, operands); break;
            case "g": _state.Fill = Device(PdfColourSpace.Gray, operands); break;
            case "RG": _state.Stroke = Device(PdfColourSpace.Rgb, operands); break;
            case "rg": _state.Fill = Device(PdfColourSpace.Rgb, operands); break;
            case "K": _state.Stroke = Device(PdfColourSpace.Cmyk, operands); break;
            case "k": _state.Fill = Device(PdfColourSpace.Cmyk, operands); break;

            // What other objects draw.
            case "Do": XObject(operands.ElementAtOrDefault(0)); break;
            case "sh": Shading(operands.ElementAtOrDefault(0)); break;

            // Marked content.
            case "BMC": BeginMarked(operands.ElementAtOrDefault(0), null); break;
            case "BDC": BeginMarked(operands.ElementAtOrDefault(0), operands.ElementAtOrDefault(1)); break;
            case "EMC": EndMarked(); break;
            case "MP" or "DP" or "BX" or "EX": break;

            default: Text(name, operands); break;
        }
    }

    // ── Graphics state ──────────────────────────────────────────────────────

    private void Save()
    {
        if (_glyphProcedures == 0) FlushRun();

        _saved.Push(_state.Copy());
        _frames.Push(_nextFrame ?? Open);
        _savedVisible.Push(_visible);
        _nextFrame = null;
    }

    private void Restore()
    {
        if (_saved.Count == 0 || _frames.Count <= 1) return;
        if (_glyphProcedures == 0) FlushRun();

        _state = _saved.Pop();
        _frames.Pop();
        _visible = _savedVisible.Pop();
        _path.Clear();
        _pendingClipEvenOdd = null;
    }

    private Frame Open => _frames.Peek();

    /// <summary>A named graphics state's settings (8.4.5): the stroke's, the font's, alpha, blending and a soft mask.</summary>
    private void NamedState(ContentNode? dictionary)
    {
        dictionary = _reach.Resolved(dictionary);
        if (dictionary is null) return;

        foreach (var (key, written) in PdfValues.Entries(dictionary))
        {
            var value = _reach.Resolved(written);
            switch (key)
            {
                case "LW": _state.LineWidth = PdfValues.Number(value) ?? _state.LineWidth; break;
                case "LC": _state.Cap = Cap((int)(PdfValues.Number(value) ?? 0)); break;
                case "LJ": _state.Join = Join((int)(PdfValues.Number(value) ?? 0)); break;
                case "ML": _state.MiterLimit = PdfValues.Number(value) ?? _state.MiterLimit; break;
                case "D":
                    var dash = PdfValues.Items(value).ToList();
                    Dash(dash.ElementAtOrDefault(0), dash.ElementAtOrDefault(1));
                    break;
                case "Font":
                    var font = PdfValues.Items(value).ToList();
                    _state.Font = font.Count > 0 ? Font(font[0]) : _state.Font;
                    _state.FontSize = PdfValues.Number(_reach.Resolved(font.ElementAtOrDefault(1))) ?? _state.FontSize;
                    break;
                case "CA": _state.StrokeAlpha = Clamped(PdfValues.Number(value) ?? 1); break;
                case "ca": _state.FillAlpha = Clamped(PdfValues.Number(value) ?? 1); break;
                case "BM": _state.Blend = Blend(value); break;
                case "SMask":
                    _state.Mask = value is { Kind: PdfKinds.Dictionary } ? new MaskSet(value, _state.Ctm) : null;
                    break;
            }
        }
    }

    private void Dash(ContentNode? array, ContentNode? phase)
    {
        var dashes = PdfValues.Numbers(_reach.Resolved(array)) ?? [];
        _state.Dashes = dashes.Any(static length => length > 0) ? dashes : [];
        _state.DashPhase = _state.Dashes.Length > 0 ? PdfValues.Number(_reach.Resolved(phase)) ?? 0 : 0;
    }

    private static StrokeCap Cap(int style) => style switch { 1 => StrokeCap.Round, 2 => StrokeCap.Square, _ => StrokeCap.Flat };

    private static StrokeJoin Join(int style) => style switch { 1 => StrokeJoin.Round, 2 => StrokeJoin.Bevel, _ => StrokeJoin.Miter };

    /// <summary>The blend a name says (11.3.5) — the first one known, where an array lists several.</summary>
    private LayoutBlend Blend(ContentNode? value)
    {
        foreach (var name in value is { Kind: PdfKinds.Array } ? PdfValues.Items(value).Select(PdfValues.Name) : [PdfValues.Name(value)])
            if (name is not null && Blends.TryGetValue(name, out var blend)) return blend;

        return LayoutBlend.Normal;
    }

    private static readonly Dictionary<string, LayoutBlend> Blends = new(StringComparer.Ordinal)
    {
        ["Normal"] = LayoutBlend.Normal, ["Compatible"] = LayoutBlend.Normal, ["Multiply"] = LayoutBlend.Multiply,
        ["Screen"] = LayoutBlend.Screen, ["Overlay"] = LayoutBlend.Overlay, ["Darken"] = LayoutBlend.Darken,
        ["Lighten"] = LayoutBlend.Lighten, ["ColorDodge"] = LayoutBlend.ColorDodge, ["ColorBurn"] = LayoutBlend.ColorBurn,
        ["HardLight"] = LayoutBlend.HardLight, ["SoftLight"] = LayoutBlend.SoftLight, ["Difference"] = LayoutBlend.Difference,
        ["Exclusion"] = LayoutBlend.Exclusion, ["Hue"] = LayoutBlend.Hue, ["Saturation"] = LayoutBlend.Saturation,
        ["Color"] = LayoutBlend.Color, ["Luminosity"] = LayoutBlend.Luminosity,
    };

    // ── Paths ───────────────────────────────────────────────────────────────

    /// <param name="fill">Whether the path is filled by the even-odd rule, by non-zero winding, or — null — not filled.</param>
    private void PaintPath(bool? fill, bool stroke)
    {
        var contour = _path.Take();

        if (!contour.IsEmpty && _hidden == 0)
        {
            var filled = fill is null ? null : Paint(_state.Fill, _state.FillAlpha);
            var stroked = stroke ? Paint(_state.Stroke, _state.StrokeAlpha) : null;

            if (filled is not null || stroked is not null)
            {
                FlushRun();
                Add(new PdfDrawnPath(contour, UserToOutput(), fill == true, filled, stroked, Style()));
            }
        }

        FinishPath(contour);
    }

    /// <summary>Ends a path: the clip <c>W</c> asked for takes effect now, after the painting, as PDF says.</summary>
    private void FinishPath(PdfContour contour)
    {
        if (_pendingClipEvenOdd is { } evenOdd && !contour.IsEmpty) Clip(contour, evenOdd, UserToOutput());

        _pendingClipEvenOdd = null;
        _path.Clear();
    }

    /// <summary>Content drawn from here until the graphics state is restored is drawn through <paramref name="contour"/>.</summary>
    private void Clip(PdfContour contour, bool evenOdd, LayoutMatrix toOutput)
    {
        FlushRun();

        var writer = new PdfContour.Writer();
        writer.Append(contour, toOutput);
        var clip = new Frame(PdfDrawingRole.Clip) { Clip = writer.Take(), ClipEvenOdd = evenOdd };

        _visible = LayoutRect.Intersect(_visible, clip.Clip.Bounds(LayoutMatrix.Identity));
        Open.Items.Add(clip);
        _frames.Pop();
        _frames.Push(clip);
    }

    private PdfStrokeStyle Style() => new(_state.LineWidth, _state.Cap, _state.Join, _state.MiterLimit, _state.Dashes, _state.DashPhase);

    private LayoutMatrix UserToOutput() => _state.Ctm * _output;

    // ── Colour ──────────────────────────────────────────────────────────────

    /// <summary>The colour space a value names (8.6): a device's own, or one the resources name, or one written out as an array.</summary>
    private PdfColourSpace Space(ContentNode? written, int depth = 0)
    {
        if (written is null || depth > 4) return PdfColourSpace.Gray;

        switch (PdfValues.Name(written))
        {
            case "DeviceGray" or "G": return PdfColourSpace.Gray;
            case "DeviceRGB" or "RGB": return PdfColourSpace.Rgb;
            case "DeviceCMYK" or "CMYK": return PdfColourSpace.Cmyk;
            case "Pattern": return PdfColourSpace.Pattern(null);
            case { } named when written is { Kind: PdfKinds.Name }:
                return PdfValues.Entry(_reach.Resolved(PdfValues.Entry(_resourcesInForce, "ColorSpace")), named) is { } resource
                    ? Space(resource, depth + 1)
                    : Missing(named);
        }

        var value = _reach.Resolved(written);
        if (value is { Kind: PdfKinds.Name }) return Space(value, depth + 1);

        var items = PdfValues.Items(value).ToList();
        var family = PdfValues.Name(items.ElementAtOrDefault(0));
        var text = written.Print();

        return family switch
        {
            "CalGray" => new PdfColourSpace(PdfColourSpaceKind.Other, text, 1),
            "CalRGB" or "Lab" => new PdfColourSpace(PdfColourSpaceKind.Other, text, 3),
            "ICCBased" => new PdfColourSpace(PdfColourSpaceKind.Other, text, (int)_reach.Number(_reach.StreamDictionary(items.ElementAtOrDefault(1)), "N", 3)),
            "Indexed" or "I" => new PdfColourSpace(PdfColourSpaceKind.Other, text, 1, Indexed: true),
            "Separation" => new PdfColourSpace(PdfColourSpaceKind.Other, text, 1, Tints: true),
            "DeviceN" => new PdfColourSpace(PdfColourSpaceKind.Other, text, Math.Max(1, PdfValues.Items(_reach.Resolved(items.ElementAtOrDefault(1))).Count()), Tints: true),
            "Pattern" => PdfColourSpace.Pattern(items.Count > 1 ? Space(items[1], depth + 1) : null),
            "DeviceGray" or "G" => PdfColourSpace.Gray,
            "DeviceRGB" or "RGB" => PdfColourSpace.Rgb,
            "DeviceCMYK" or "CMYK" => PdfColourSpace.Cmyk,
            _ => Missing(text),
        };

        PdfColourSpace Missing(string what)
        {
            Omitted(PdfOmissionKind.MissingResource, $"colour space {what}");
            return PdfColourSpace.Gray;
        }
    }

    /// <summary>The colour <c>sc</c>/<c>scn</c> sets in the space in force: its components, and the pattern a name after them names.</summary>
    private Colouring Coloured(Colouring colouring, List<ContentNode> operands)
    {
        var values = operands.Select(operand => PdfValues.Number(operand)).Where(static n => n is not null).Select(static n => n!.Value).ToArray();

        if (colouring.Space.Kind == PdfColourSpaceKind.Pattern)
        {
            var named = operands.LastOrDefault(static operand => operand.Kind == PdfKinds.Name);
            var pattern = named is null ? null : PdfValues.Entry(_reach.Resolved(PdfValues.Entry(_resourcesInForce, "Pattern")), PdfValues.Name(named)!);
            if (named is not null && pattern is null) Omitted(PdfOmissionKind.MissingResource, $"pattern {named.Text}");

            return colouring with { Values = values, Pattern = pattern };
        }

        return colouring with { Values = values.Length > 0 ? values : colouring.Values };
    }

    private static Colouring Device(PdfColourSpace space, List<ContentNode> operands) =>
        new(space, [.. operands.Select(operand => PdfValues.Number(operand) ?? 0)], null);

    /// <summary>What a colour paints with — a colour, a shading, a tiled cell — or null where it paints nothing that can be carried.</summary>
    private PdfFill? Paint(Colouring colouring, double alpha)
    {
        if (colouring.Space.Kind != PdfColourSpaceKind.Pattern) return new PdfFillColour(Colour(colouring.Space, colouring.Values, alpha));
        if (colouring.Pattern is not { } written) return null;

        var pattern = _reach.Resolved(written);
        var dictionary = pattern;
        var cellObject = _reach.ObjectOf(written);
        if (cellObject is not null && cellObject.Children.Any(static part => part.Kind == PdfKinds.Stream)) dictionary = cellObject.Part(Roles.Body);

        var toOutput = _reach.Matrix(PdfValues.Entry(dictionary, "Matrix"), LayoutMatrix.Identity) * _bases.Peek() * _output;

        switch (_reach.Number(dictionary, "PatternType", 0))
        {
            case 2:
                return PdfValues.Entry(dictionary, "Shading") is { } shading && Smooth(shading) is { } smooth
                    ? new PdfFillShading(smooth, toOutput, alpha)
                    : null;

            case 1 when cellObject is not null:
                var box = _reach.Rectangle(PdfValues.Entry(dictionary, "BBox")) ?? new LayoutRect(0, 0, 1, 1);
                var step = new LayoutVector(_reach.Number(dictionary, "XStep", box.Width), _reach.Number(dictionary, "YStep", box.Height));
                LayoutColor? tint = null;

                if (_reach.Number(dictionary, "PaintType", 1) == 2 && colouring.Space.Underlying is { } underlying)
                    tint = Colour(underlying, colouring.Values, 1);

                return new PdfFillTiles(Cell(cellObject, dictionary), box, step, toOutput, alpha, tint);

            default:
                return null;
        }
    }

    /// <summary>A tiling pattern's cell, drawn once in pattern space with a graphics state of its own.</summary>
    private PdfDrawing Cell(ContentNode cell, ContentNode? dictionary)
    {
        var number = PdfValues.Number(cell.Part(PdfRoles.ObjectNumber)) is { } n ? (long)n : -1;
        if (number >= 0 && _log.Cells.TryGetValue(number, out var known)) return known;
        if (_depth >= Deepest) return PdfDrawing.Nothing;

        var painting = new PdfPainting(_reach, _resources, LayoutMatrix.Identity, _log, onPage: false, PdfGeometry.Everywhere, _depth + 1);
        var drawn = _reach.Operations(cell) is { } operations
            ? painting.Paint([operations], PdfValues.Entry(dictionary, "Resources") ?? _resourcesInForce, LayoutMatrix.Identity)
            : PdfDrawing.Nothing;

        if (number >= 0) _log.Cells[number] = drawn;

        return drawn;
    }

    /// <summary>A colour as it shows: its components in its space, with the alpha it is painted at.</summary>
    private LayoutColor Colour(PdfColourSpace space, ReadOnlySpan<double> values, double alpha)
    {
        var colour = space.Kind switch
        {
            PdfColourSpaceKind.Gray => Grey(values.Length > 0 ? values[0] : 0),
            PdfColourSpaceKind.Rgb when values.Length >= 3 => LayoutColor.Of(Byte(values[0]), Byte(values[1]), Byte(values[2])),
            PdfColourSpaceKind.Rgb => LayoutColor.Of(0, 0, 0),
            _ when _resources is not null => _resources.Colour(space.Written, values),
            PdfColourSpaceKind.Cmyk when values.Length >= 4 => Cmyk(values[0], values[1], values[2], values[3]),
            _ => LayoutColor.Of(0, 0, 0),
        };

        return colour with { A = Byte(alpha * (colour.A / 255.0)) };
    }

    private static LayoutColor Grey(double level) => LayoutColor.Of(Byte(level), Byte(level), Byte(level));

    /// <summary>A CMYK colour as plain arithmetic puts it, where nobody who read the document says how it shows.</summary>
    private static LayoutColor Cmyk(double c, double m, double y, double k) =>
        LayoutColor.Of(Byte((1 - c) * (1 - k)), Byte((1 - m) * (1 - k)), Byte((1 - y) * (1 - k)));

    private static byte Byte(double level) => (byte)Math.Round(Clamped(level) * 255);

    private static double Clamped(double level) => double.IsNaN(level) ? 0 : Math.Clamp(level, 0, 1);

    // ── Pictures, forms, shadings ──────────────────────────────────────────

    /// <summary><c>Do</c>: the picture or form the resources name drawn where the matrix in force puts it.</summary>
    private void XObject(ContentNode? named)
    {
        if (_hidden > 0 || named is null) return;

        var written = PdfValues.Entry(_reach.Resolved(PdfValues.Entry(_resourcesInForce, "XObject")), PdfValues.Name(named) ?? string.Empty);
        if (written is null)
        {
            Omitted(PdfOmissionKind.MissingResource, $"XObject {named.Text}");
            return;
        }

        var dictionary = _reach.StreamDictionary(written);
        if (!Shows(PdfValues.Entry(dictionary, "OC"))) return;

        switch (_reach.Name(dictionary, "Subtype"))
        {
            case "Image":
                Picture(written, dictionary);
                break;

            case "Form":
                if (_reach.ObjectOf(written) is { } form) Form(form, named.Text[1..], PdfDrawingRole.Form);
                break;

            case "PS":
                Omitted(PdfOmissionKind.PostScript, named.Text);
                break;
        }
    }

    private void Picture(ContentNode written, ContentNode? dictionary)
    {
        if (_resources?.Picture(written.Print()) is not { } picture) return;

        // A picture with a soft mask of its own is masked by that alone (8.9.5.4): its mask takes the place of the graphics state's.
        var ownMask = PdfValues.Entry(dictionary, "SMask") is not null
                      || (_reach.Name(dictionary, "Filter") == "JPXDecode" && _reach.Number(dictionary, "SMaskInData", 0) > 0);

        Drawn(picture, ownMask, PdfReach.Number(written));
    }

    /// <summary>A picture written into the content (8.9.7): its dictionary, its data, and the colour space it names from the resources.</summary>
    private void InlineImage(ContentNode image)
    {
        if (_hidden > 0 || _resources is null) return;

        var entries = image.Children.Where(static part => part.Kind == PdfKinds.Entry).ToList();
        var data = image.Children.FirstOrDefault(static part => part.Kind == PdfKinds.ImageData)?.Text ?? string.Empty;

        string? named = null;
        foreach (var entry in entries)
        {
            if (PdfValues.Name(entry.Part(PdfRoles.Key)) is not ("CS" or "ColorSpace")) continue;

            var space = PdfValues.Name(entry.Part(PdfRoles.Value));
            if (space is not null && space is not ("G" or "RGB" or "CMYK" or "I" or "DeviceGray" or "DeviceRGB" or "DeviceCMYK" or "Indexed"))
                named = PdfValues.Entry(_reach.Resolved(PdfValues.Entry(_resourcesInForce, "ColorSpace")), space)?.Print();
        }

        var dictionary = "<< " + string.Join(" ", entries.Select(static entry => entry.Print())) + " >>";
        if (_resources.Inline(dictionary, data, named) is { } picture) Drawn(picture, ownMask: false, named: null);
    }

    private void Drawn(PdfRaster picture, bool ownMask, long? named)
    {
        FlushRun();

        var stencil = picture.Stencil ? Paint(_state.Fill, _state.FillAlpha) : null;
        Add(new PdfDrawnPicture(picture, UserToOutput(), _state.FillAlpha, stencil, named), ownMask);
    }

    /// <summary><c>sh</c>: a shading the resources name, painted over all the clip in force lets it.</summary>
    private void Shading(ContentNode? named)
    {
        if (_hidden > 0 || named is null) return;

        var written = PdfValues.Entry(_reach.Resolved(PdfValues.Entry(_resourcesInForce, "Shading")), PdfValues.Name(named) ?? string.Empty);
        if (written is null)
        {
            Omitted(PdfOmissionKind.MissingResource, $"shading {named.Text}");
            return;
        }

        if (Smooth(written) is not { } smooth) return;

        FlushRun();
        Add(new PdfDrawnShading(smooth, UserToOutput(), _state.FillAlpha));
    }

    private PdfSmooth? Smooth(ContentNode written)
    {
        if (_resources?.Shading(written.Print()) is { } smooth) return smooth;

        if (_reach.Number(_reach.StreamDictionary(written) ?? _reach.Resolved(written), "ShadingType", 0) == 1)
            Omitted(PdfOmissionKind.FunctionShading, written.Print());

        return null;
    }

    /// <summary>
    /// A form's content (8.10), drawn through its matrix and its box in a group of its own — a transparency group, composited
    /// before the alpha, mask and blend in force apply to it as a whole, where it says it is one.
    /// </summary>
    private void Form(ContentNode form, string tag, PdfDrawingRole role)
    {
        if (_depth + _forms >= Deepest || !_log.Entering(form)) return;

        try
        {
            FlushRun();

            var dictionary = form.Part(Roles.Body);
            var group = _reach.Entry(dictionary, "Group");
            var transparency = _reach.Name(group, "S") == "Transparency";

            var frame = new Frame(transparency ? PdfDrawingRole.Transparency : role) { Tag = tag };
            if (transparency)
            {
                frame.Opacity = _state.FillAlpha;
                frame.Mask = _state.Mask is { } mask ? Mask(mask) : null;
                frame.Blend = _state.Blend;
                frame.Isolated = PdfValues.Boolean(_reach.Entry(group, "I")) == true;
            }

            Open.Items.Add(frame);
            _nextFrame = frame;

            var matrix = _reach.Matrix(PdfValues.Entry(dictionary, "Matrix"), LayoutMatrix.Identity);
            var resources = _resourcesInForce;
            var saves = _saved.Count;
            _forms++;

            Save();
            try
            {
                _state.Ctm = matrix * _state.Ctm;
                _bases.Push(_state.Ctm);
                _resourcesInForce = _reach.Resolved(PdfValues.Entry(dictionary, "Resources")) ?? resources;

                if (transparency)
                {
                    _state.FillAlpha = _state.StrokeAlpha = 1;
                    _state.Mask = null;
                    _state.Blend = LayoutBlend.Normal;
                }

                if (_reach.Rectangle(PdfValues.Entry(dictionary, "BBox")) is { } box)
                {
                    var outline = new PdfContour.Writer();
                    outline.Rectangle(box.X, box.Y, box.Width, box.Height);
                    Clip(outline.Take(), evenOdd: false, UserToOutput());
                }

                if (_reach.Operations(form) is { } operations) Operations(operations);
            }
            finally
            {
                // A form leaves the state it was drawn in as it found it, however its own saves and restores were balanced.
                while (_saved.Count > saves) Restore();
                _bases.Pop();
                _resourcesInForce = resources;
                _forms--;
                _nextFrame = null;
            }
        }
        finally
        {
            _log.Leaving(form);
        }
    }

    /// <summary>How many forms deep the content being read is, inside this painting.</summary>
    private int _forms;

    // ── Effects ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Adds <paramref name="drawn"/> to the open group — inside a group of its own where the graphics state gives it a soft mask
    /// or a blend, which apply to it alone.
    /// </summary>
    private void Add(PdfDrawn drawn, bool ownMask = false)
    {
        if (_hidden > 0) return;
        if (_mcid is { } marked && _log.Marked is { } located)
            located[marked] = located.TryGetValue(marked, out var was) ? LayoutRect.Union(was, drawn.Bounds) : drawn.Bounds;

        var mask = !ownMask && _state.Mask is { } set ? Mask(set) : null;
        var blend = _state.Blend;
        if (blend != LayoutBlend.Normal && !_onPage) Omitted(PdfOmissionKind.BlendMode, blend.ToString());

        if (mask is null && blend == LayoutBlend.Normal)
        {
            Open.Items.Add(drawn);
            return;
        }

        Open.Items.Add(new PdfDrawing(PdfDrawingRole.Effects, [drawn], mask: mask, blend: _onPage ? blend : LayoutBlend.Normal));
    }

    /// <summary>A soft mask's group (11.6.5.2), drawn once in page space from where the mask was set.</summary>
    private PdfMaskDrawn? Mask(MaskSet set)
    {
        if (_log.Masks.TryGetValue(set, out var known)) return known;

        PdfMaskDrawn? made = null;
        if (_depth < Deepest && _reach.ObjectOf(PdfValues.Entry(set.Dictionary, "G")) is { } group)
        {
            var painting = new PdfPainting(_reach, _resources, _output, _log, onPage: false, PdfGeometry.Everywhere, _depth + 1);
            var drawn = painting.PaintForm(group, set.Ctm, "SMask", PdfDrawingRole.Form);

            var reads = _reach.Name(set.Dictionary, "S") == "Luminosity" ? LayoutMaskReads.Luminosity : LayoutMaskReads.Alpha;
            var transfer = PdfValues.Entry(set.Dictionary, "TR") is { } function && PdfValues.Name(_reach.Resolved(function)) != "Identity"
                ? _resources?.Transfer(set.Dictionary.Print())
                : null;

            made = new PdfMaskDrawn(reads, drawn, Backdrop(set.Dictionary, group), transfer);
        }

        _log.Masks[set] = made;
        return made;
    }

    /// <summary>
    /// The colour a mask's group is drawn over: its <c>/BC</c>, in the colour space the group names its own, or read as grey, RGB or
    /// CMYK by how many components it has where the group names none.
    /// </summary>
    private LayoutColor Backdrop(ContentNode mask, ContentNode group)
    {
        var components = PdfValues.Numbers(_reach.Entry(mask, "BC")) ?? [];
        var named = PdfValues.Entry(_reach.Entry(group.Part(Roles.Body), "Group"), "CS");

        if (components.Length > 0 && named is not null)
        {
            var space = Space(named);
            if (space.Count == components.Length) return Colour(space, components, 1);
        }

        return components switch
        {
            [var grey] => Grey(grey),
            [var r, var g, var b] => LayoutColor.Of(Byte(r), Byte(g), Byte(b)),
            [_, _, _, _] => Colour(PdfColourSpace.Cmyk, components, 1),
            _ => LayoutColor.Of(0, 0, 0),
        };
    }

    // ── Marked and optional content ─────────────────────────────────────────

    private void BeginMarked(ContentNode? tag, ContentNode? properties)
    {
        var named = properties is { Kind: PdfKinds.Name }
            ? PdfValues.Entry(_reach.Resolved(PdfValues.Entry(_resourcesInForce, "Properties")), PdfValues.Name(properties)!)
            : properties;

        var hides = PdfValues.Name(tag) == "OC" && !Shows(named);
        var actual = PdfValues.Entry(_reach.Resolved(named), "ActualText") is { } said ? TextOf(PdfValues.Bytes(_reach.Resolved(said))) : null;

        _marked.Push(new Marked(hides, _actualText, _actualPending, _mcid));

        // Marked content of the page's own streams is located; a form's names its own, from a key of the form's.
        if (_log.Marked is not null && _forms == 0 && _depth == 0 && PdfValues.Number(_reach.Resolved(PdfValues.Entry(_reach.Resolved(named), "MCID"))) is { } mcid)
        {
            FlushRun();
            _mcid = (int)mcid;
        }

        if (hides) _hidden++;

        if (actual is not null)
        {
            _actualText = actual;
            _actualPending = true;
        }
    }

    private void EndMarked()
    {
        if (_marked.Count == 0) return;

        var frame = _marked.Pop();
        if (frame.Hides) _hidden--;

        if (_mcid != frame.Mcid)
        {
            FlushRun();
            _mcid = frame.Mcid;
        }

        _actualText = frame.ActualText;
        _actualPending = frame.ActualPending;
    }

    /// <summary>Whether content in the optional content group or membership <paramref name="membership"/> shows — and content in none does.</summary>
    private bool Shows(ContentNode? membership) => membership is null || _log.Optional.Shows(membership, _reach);

    /// <summary>A text string (7.9.2.2): UTF-16 or UTF-8 where it opens with their marks, otherwise a byte a character.</summary>
    internal static string TextOf(byte[] bytes)
    {
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        return Encoding.Latin1.GetString(bytes);
    }

    // ── Reading operands ────────────────────────────────────────────────────

    private ContentNode? Resource(string category, List<ContentNode> operands) =>
        operands.ElementAtOrDefault(0) is { Kind: PdfKinds.Name } named
            ? PdfValues.Entry(_reach.Resolved(PdfValues.Entry(_resourcesInForce, category)), PdfValues.Name(named)!)
            : null;

    private static double Number(List<ContentNode> operands, int at) =>
        PdfValues.Number(operands.ElementAtOrDefault(at)) ?? throw new FormatException(string.Format(CultureInfo.InvariantCulture, "operand {0} is no number", at + 1));

    private static LayoutMatrix Matrix(List<ContentNode> operands) =>
        new(Number(operands, 0), Number(operands, 1), Number(operands, 2), Number(operands, 3), Number(operands, 4), Number(operands, 5));

    private void Omitted(PdfOmissionKind kind, string detail) => _log.Omitted(kind, detail);

    // ── What is kept ────────────────────────────────────────────────────────

    /// <summary>The graphics state (8.4.1), copied whole by <c>q</c> and put back by <c>Q</c>.</summary>
    private sealed class GraphicsState
    {
        public LayoutMatrix Ctm = LayoutMatrix.Identity;
        public Colouring Fill = Colouring.In(PdfColourSpace.Gray);
        public Colouring Stroke = Colouring.In(PdfColourSpace.Gray);
        public double LineWidth = 1;
        public StrokeCap Cap = StrokeCap.Flat;
        public StrokeJoin Join = StrokeJoin.Miter;
        public double MiterLimit = 10;
        public double[] Dashes = [];
        public double DashPhase;
        public double FillAlpha = 1;
        public double StrokeAlpha = 1;
        public LayoutBlend Blend = LayoutBlend.Normal;
        public MaskSet? Mask;

        // The text state (9.3), which q and Q keep with the rest.
        public double CharSpacing;
        public double WordSpacing;
        public double Scaling = 1;
        public double Leading;
        public IPdfFont? Font;
        public double FontSize;
        public int Render;
        public double Rise;

        public GraphicsState Copy() => (GraphicsState)MemberwiseClone();
    }

    /// <summary>A soft mask as a named graphics state set it: its dictionary, and the matrix in force when it was set, which its group is drawn by.</summary>
    private sealed record MaskSet(ContentNode Dictionary, LayoutMatrix Ctm);

    private readonly record struct Marked(bool Hides, string? ActualText, bool ActualPending, int? Mcid);

    /// <summary>A group being gathered: its items are what it draws, and groups still being gathered, in painting order.</summary>
    private sealed class Frame(PdfDrawingRole role)
    {
        public PdfDrawingRole Role { get; } = role;

        public PdfContour? Clip { get; init; }

        public bool ClipEvenOdd { get; init; }

        public double Opacity { get; set; } = 1;

        public PdfMaskDrawn? Mask { get; set; }

        public LayoutBlend Blend { get; set; } = LayoutBlend.Normal;

        public bool Isolated { get; set; }

        public string? Tag { get; init; }

        public List<object> Items { get; } = [];

        /// <summary>The group as drawn. A group left with nothing in it is dropped by the one holding it.</summary>
        public PdfDrawing Build()
        {
            var children = new List<PdfDrawn>(Items.Count);
            foreach (var item in Items)
            {
                var drawn = item is Frame nested ? nested.Build() : (PdfDrawn)item;
                if (drawn is PdfDrawing { Children.Count: 0 }) continue;

                children.Add(drawn);
            }

            return new PdfDrawing(Role, children, Clip, ClipEvenOdd, Opacity, Mask, Blend, Isolated, Tag);
        }
    }
}

/// <summary>Which of the kinds of colour space a space is, as far as painting needs to know.</summary>
internal enum PdfColourSpaceKind
{
    Gray,
    Rgb,
    Cmyk,
    Pattern,
    Other,
}

/// <summary>A colour space as painting holds it: what it is, as the document wrote it, and how many components a colour in it has.</summary>
/// <param name="Kind">Which kind.</param>
/// <param name="Written">The space as written, for whoever read the document to measure colours in.</param>
/// <param name="Count">How many components a colour has.</param>
/// <param name="Indexed">Whether a colour is an index into a table.</param>
/// <param name="Tints">Whether a colour is tints of colourants — whose starting colour is all of them in full.</param>
/// <param name="Underlying">For a pattern space, the space an uncoloured pattern's colour is in.</param>
internal sealed record PdfColourSpace(PdfColourSpaceKind Kind, string Written, int Count, bool Indexed = false, bool Tints = false, PdfColourSpace? Underlying = null)
{
    public static PdfColourSpace Gray { get; } = new(PdfColourSpaceKind.Gray, "/DeviceGray", 1);

    public static PdfColourSpace Rgb { get; } = new(PdfColourSpaceKind.Rgb, "/DeviceRGB", 3);

    public static PdfColourSpace Cmyk { get; } = new(PdfColourSpaceKind.Cmyk, "/DeviceCMYK", 4);

    public static PdfColourSpace Pattern(PdfColourSpace? underlying) => new(PdfColourSpaceKind.Pattern, "/Pattern", underlying?.Count ?? 0, Underlying: underlying);

    /// <summary>The colour every space starts at (8.6.5–8.6.6): black, or every colourant in full.</summary>
    public double[] Initial => Kind switch
    {
        PdfColourSpaceKind.Cmyk => [0, 0, 0, 1],
        _ when Tints => Enumerable.Repeat(1.0, Count).ToArray(),
        _ => new double[Math.Max(0, Count)],
    };
}

/// <summary>A colour as painting holds it: its space, its components, and the pattern it paints with where its space is a pattern's.</summary>
internal sealed record Colouring(PdfColourSpace Space, double[] Values, ContentNode? Pattern)
{
    /// <summary>The colour a space starts at, set by choosing it.</summary>
    public static Colouring In(PdfColourSpace space) => new(space, space.Initial, null);
}
