using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>Text (9.4): where each glyph a string's codes draw stands, what it says, and the run one showing sets.</summary>
internal sealed partial class PdfPainting
{
    /// <summary>How deep Type 3 glyphs may draw Type 3 glyphs before a document is taken to be looping.</summary>
    private const int GlyphProcedureDepth = 4;

    private LayoutMatrix _tm = LayoutMatrix.Identity;
    private LayoutMatrix _tlm = LayoutMatrix.Identity;
    private PdfContour.Writer? _textClip;
    private Run? _run;
    private int _shown;
    private int _glyphProcedures;

    /// <summary>Whether colours set are ignored: inside a Type 3 glyph that said, with <c>d1</c>, it is a shape painted in the colour in force.</summary>
    private bool _uncoloured;

    private void Text(string name, List<ContentNode> operands)
    {
        switch (name)
        {
            case "BT":
                _tm = _tlm = LayoutMatrix.Identity;
                _textClip = null;
                break;

            case "ET":
                FlushRun();
                if (_textClip is { IsEmpty: false } clip) Clip(clip.Take(), evenOdd: false, LayoutMatrix.Identity);
                _textClip = null;
                break;

            case "Tc": _state.CharSpacing = Number(operands, 0); break;
            case "Tw": _state.WordSpacing = Number(operands, 0); break;
            case "Tz": _state.Scaling = Number(operands, 0) / 100; break;
            case "TL": _state.Leading = Number(operands, 0); break;
            case "Tr": _state.Render = (int)Number(operands, 0); break;
            case "Ts": _state.Rise = Number(operands, 0); break;

            case "Tf":
                var written = Resource("Font", operands);
                if (written is null) Omitted(PdfOmissionKind.MissingResource, $"font {operands.ElementAtOrDefault(0)?.Text}");
                _state.Font = written is null ? null : Font(written);
                _state.FontWritten = written;
                _state.FontSize = Number(operands, 1);
                break;

            case "Td": Line(Number(operands, 0), Number(operands, 1)); break;

            case "TD":
                _state.Leading = -Number(operands, 1);
                Line(Number(operands, 0), Number(operands, 1));
                break;

            case "Tm": _tm = _tlm = Matrix(operands); break;
            case "T*": Line(0, -_state.Leading); break;

            case "Tj": Show(operands.Take(1)); break;
            case "TJ": Show(PdfValues.Items(operands.ElementAtOrDefault(0))); break;

            case "'":
                Line(0, -_state.Leading);
                Show(operands.Take(1));
                break;

            case "\"":
                _state.WordSpacing = Number(operands, 0);
                _state.CharSpacing = Number(operands, 1);
                Line(0, -_state.Leading);
                Show(operands.Skip(2).Take(1));
                break;

            case "d1": _uncoloured = _glyphProcedures > 0; break;
            case "d0": break;
        }
    }

    private void Line(double x, double y) => _tm = _tlm = LayoutMatrix.Translation(x, y) * _tlm;

    /// <summary>The font a resource names, read once for the page.</summary>
    private IPdfFont? Font(ContentNode written)
    {
        var key = written.Print();
        if (_log.Fonts.TryGetValue(key, out var known)) return known;

        var font = _resources?.Font(key);
        if (font is null && _resources is not null) Omitted(PdfOmissionKind.MissingResource, $"font {key}");

        return _log.Fonts[key] = font;
    }

    /// <summary>Strings shown one after another, and the adjustments between them (<c>TJ</c>), as one run.</summary>
    private void Show(IEnumerable<ContentNode> items)
    {
        if (_state.Font is not { } font) return;

        _shown++;
        var size = _state.FontSize;

        foreach (var item in items)
        {
            if (PdfValues.Number(item) is { } adjustment)
            {
                var by = -adjustment / 1000 * size;
                _tm = font.Vertical ? LayoutMatrix.Translation(0, by) * _tm : LayoutMatrix.Translation(by * _state.Scaling, 0) * _tm;
                continue;
            }

            if (item.Kind is not (PdfKinds.String or PdfKinds.Hex)) continue;

            var bytes = PdfValues.Bytes(item);
            var spelled = PdfValues.Spelled(item);
            var own = item.Offset is not null ? item : null;

            for (var at = 0; at < bytes.Length;)
            {
                var length = Math.Clamp(font.Code(bytes.AsSpan(at), out var code), 1, bytes.Length - at);
                var from = spelled[Math.Min(at, spelled.Length - 1)];
                var to = spelled[Math.Min(at + length, spelled.Length - 1)];

                Glyph(font, code, length == 1, own, (from, Math.Max(0, to - from)));
                at += length;
            }
        }

        if (_glyphProcedures == 0) FlushRun();
    }

    /// <summary>One glyph set where the text matrix stands, and the pen moved past it.</summary>
    private void Glyph(IPdfFont font, int code, bool single, ContentNode? written, (int Start, int Length) spelled)
    {
        var shape = font.Glyph(code);
        var size = _state.FontSize;
        var sizing = new LayoutMatrix(size * _state.Scaling, 0, 0, size, 0, _state.Rise);

        var glyphToUser = font.Vertical
            ? LayoutMatrix.Translation(-shape.VerticalOrigin.X, -shape.VerticalOrigin.Y) * sizing * _tm * _state.Ctm
            : sizing * _tm * _state.Ctm;
        var toPage = glyphToUser * _output;

        if (_hidden == 0)
        {
            var mode = _state.Render;
            var fills = mode is 0 or 2 or 4 or 6;
            var strokes = mode is 1 or 2 or 5 or 6;
            var clips = mode >= 4;
            var text = GlyphText(shape.Text);

            PdfContour? outline = null;
            if (font.Procedure(code) is { } procedure)
            {
                if (fills || strokes) GlyphProcedure(font, procedure, glyphToUser);
            }
            else
            {
                outline = shape.Outline;
                if (outline is null && !string.IsNullOrWhiteSpace(text)) Omitted(PdfOmissionKind.MissingGlyph, font.Name);

                if (clips && outline is { IsEmpty: false })
                {
                    _textClip ??= new PdfContour.Writer();
                    _textClip.Append(outline, toPage);
                }
            }

            // The run is painted as the rendering mode says, whatever its first glyph: a space that leaves no ink is set in the same
            // paint as the glyphs after it.
            Set(font, outline, toPage, text, shape, fills, strokes, written, spelled);
        }

        // How far the pen moves (9.4.4): the glyph's own width, the spacing between characters, and between words after a
        // single-byte code 32.
        var words = single && code == 32 ? _state.WordSpacing : 0;
        _tm = font.Vertical
            ? LayoutMatrix.Translation(0, (shape.VerticalAdvance * size) + _state.CharSpacing + words) * _tm
            : LayoutMatrix.Translation(((shape.Advance * size) + _state.CharSpacing + words) * _state.Scaling, 0) * _tm;
    }

    /// <summary>What a glyph says, giving way to the <c>/ActualText</c> of the marked content it is in — said once, by its first glyph.</summary>
    private string GlyphText(string unicode)
    {
        if (_actualText is null) return unicode;
        if (!_actualPending) return string.Empty;

        _actualPending = false;
        return _actualText;
    }

    private void Set(IPdfFont font, PdfContour? outline, LayoutMatrix toPage, string text, PdfGlyphShape shape, bool fills, bool strokes,
                     ContentNode? written, (int Start, int Length) spelled)
    {
        // One showing sets one run: nothing about its paint can change part-way through it.
        if (_run is null || _run.Font != font || _run.Shown != _shown)
        {
            FlushRun();

            var style = Style();
            _run = new Run(font, _shown,
                           fills ? Paint(_state.Fill, _state.FillAlpha) : null,
                           strokes ? Paint(_state.Stroke, _state.StrokeAlpha) : null,
                           style with { Width = style.Width * PdfGeometry.MeanScale(_state.Ctm * _output) });
        }

        var box = new LayoutRect(new LayoutPoint(0, _run.Descent), new LayoutPoint(Math.Max(shape.Advance, 0), _run.Ascent));

        _run.Glyphs.Add(new PdfDrawnGlyph(outline, toPage, text, Math.Max(shape.Advance, 0), PdfGeometry.Transform(box, toPage), written, spelled));
    }

    /// <summary>A Type 3 glyph: its procedure drawn where the glyph is set, in the graphics state it is set in.</summary>
    private void GlyphProcedure(IPdfFont font, string procedure, LayoutMatrix glyphToUser)
    {
        if (_glyphProcedures >= GlyphProcedureDepth || _depth >= Deepest) return;

        var dictionary = _reach.Resolved(_state.FontWritten);
        if (_reach.Operations(PdfValues.Entry(_reach.Entry(dictionary, "CharProcs"), procedure)) is not { } operations) return;

        // The run setting this glyph is set aside while its procedure draws: what the procedure sets — a path, or text in a font of its
        // own — is drawn in the glyph's frame, and the run goes on after it as one showing.
        var saved = (_tm, _tlm, _resourcesInForce, _uncoloured, _run, _shown);
        _run = null;
        var glyph = new Frame(PdfDrawingRole.Glyph);
        Open.Items.Add(glyph);
        _glyphProcedures++;

        try
        {
            _nextFrame = glyph;
            Save();
            _state.Ctm = font.FontMatrix * glyphToUser;
            _resourcesInForce = _reach.Entry(dictionary, "Resources") ?? _resourcesInForce;
            Operations(operations);
            FlushRun();
            Restore();
        }
        finally
        {
            _glyphProcedures--;
            (_tm, _tlm, _resourcesInForce, _uncoloured, _run, _shown) = saved;
        }
    }

    /// <summary>
    /// Closes the run being set: it joins the open group — unless the page's crop box or a clip leaves all of it out, when it is no
    /// part of the page shown, neither drawn on it nor found on it.
    /// </summary>
    private void FlushRun()
    {
        var run = _run;
        _run = null;
        if (run is null || run.Glyphs.Count == 0) return;
        if (_onPage && !run.Glyphs.Any(glyph => glyph.Box.IntersectsWith(_visible))) return;

        // A run that paints nothing still counts: invisible text over a scanned page is how its words are found.
        Add(new PdfDrawnText(run.Glyphs, run.Fill, run.Stroke, run.Style, run.Font.Name, run.Font.Vertical, run.Ascent, run.Descent));
    }

    private sealed class Run(IPdfFont font, int shown, PdfFill? fill, PdfFill? stroke, PdfStrokeStyle style)
    {
        public IPdfFont Font { get; } = font;

        public int Shown { get; } = shown;

        public PdfFill? Fill { get; } = fill;

        public PdfFill? Stroke { get; } = stroke;

        public PdfStrokeStyle Style { get; } = style;

        /// <summary>How far above the baseline the font's letters reach, in ems — as it says, where what it says is a height a letter has.</summary>
        public double Ascent { get; } = font.Ascent is > 0 and <= 2 ? font.Ascent : 0.8;

        /// <summary>How far below the baseline they reach, in ems — as it says, where what it says is a depth a letter has.</summary>
        public double Descent { get; } = font.Descent is < 0 and >= -1 ? font.Descent : -0.2;

        public List<PdfDrawnGlyph> Glyphs { get; } = [];
    }
}

/// <summary>What one page's painting could not carry, and what it worked out once for every stream it reads.</summary>
/// <param name="begun">How many pictures had arrived when the painting began (<see cref="IPdfResources.PicturesArrived"/>).</param>
internal sealed class PdfPaintingLog(PdfOptionalShown optional, long begun)
{
    private readonly HashSet<string> _reported = [];
    private readonly HashSet<ContentNode> _entered = new(ReferenceEqualityComparer.Instance);

    /// <summary>What was not carried, once each, in the order met.</summary>
    public List<PdfOmission> Omissions { get; } = [];

    /// <summary>Tiling patterns' cells, by their objects.</summary>
    public Dictionary<long, PdfDrawing> Cells { get; } = [];

    /// <summary>Soft masks, by where they were set.</summary>
    public Dictionary<object, PdfMaskDrawn?> Masks { get; } = [];

    /// <summary>Fonts, by how their resources were written.</summary>
    public Dictionary<string, IPdfFont?> Fonts { get; } = [];

    /// <summary>
    /// Where each marked content the page's own streams name lies, by its identifier, in page space — gathered only where it is asked
    /// for, by this being given; null otherwise.
    /// </summary>
    public Dictionary<int, LayoutRect>? Marked { get; init; }

    /// <summary>Which optional content shows.</summary>
    public PdfOptionalShown Optional { get; } = optional;

    /// <summary>Whether a picture asked for was not there to draw — on its way, or unreadable — so the page was drawn without it.</summary>
    public bool Waiting { get; set; }

    /// <summary>How many pictures had arrived when the painting began: what every picture it asks for is asked with.</summary>
    public long Begun { get; } = begun;

    public void Omitted(PdfOmissionKind kind, string detail)
    {
        if (_reported.Add($"{kind}:{detail}")) Omissions.Add(new PdfOmission(kind, detail));
    }

    /// <summary>Whether a form may be drawn: one already being drawn, drawing itself again, may not.</summary>
    public bool Entering(ContentNode form) => _entered.Add(form);

    public void Leaving(ContentNode form) => _entered.Remove(form);
}

/// <summary>Which optional content shows (8.11.4): the groups the document's default configuration turns off, and those memberships hide.</summary>
internal sealed class PdfOptionalShown
{
    /// <summary>Every group shown: a document with no optional content.</summary>
    public static PdfOptionalShown Everything { get; } = new([], [], baseOff: false);

    private readonly HashSet<long> _off;
    private readonly HashSet<long> _on;
    private readonly bool _baseOff;

    private PdfOptionalShown(HashSet<long> off, HashSet<long> on, bool baseOff)
    {
        _off = off;
        _on = on;
        _baseOff = baseOff;
    }

    /// <summary>The default configuration of the document whose catalog is <paramref name="catalog"/>.</summary>
    public static PdfOptionalShown From(ContentNode? catalog, PdfReach reach)
    {
        var configuration = reach.Entry(reach.Entry(catalog, "OCProperties"), "D");
        if (configuration is null) return Everything;

        static HashSet<long> Groups(ContentNode? array) => [.. PdfValues.Items(array).Select(PdfValues.Reference).OfType<long>()];

        return new PdfOptionalShown(Groups(reach.Entry(configuration, "OFF")), Groups(reach.Entry(configuration, "ON")),
                                    reach.Name(configuration, "BaseState") == "OFF");
    }

    /// <summary>Whether content in <paramref name="membership"/> — a group, or a membership dictionary over several — shows.</summary>
    public bool Shows(ContentNode membership, PdfReach reach)
    {
        var dictionary = reach.Resolved(membership);

        if (reach.Name(dictionary, "Type") == "OCMD")
        {
            var named = PdfValues.Entry(dictionary, "OCGs");
            var groups = (reach.Resolved(named) is { Kind: PdfKinds.Array } array ? PdfValues.Items(array) : named is null ? [] : [named])
                         .Select(PdfValues.Reference).OfType<long>().Select(Group).ToList();
            if (groups.Count == 0) return true;

            return reach.Name(dictionary, "P") switch
            {
                "AllOn" => groups.All(static on => on),
                "AnyOff" => groups.Any(static on => !on),
                "AllOff" => groups.All(static on => !on),
                _ => groups.Any(static on => on),
            };
        }

        return PdfValues.Reference(membership) is not { } group || Group(group);
    }

    private bool Group(long group) => _baseOff ? _on.Contains(group) : !_off.Contains(group);
}
