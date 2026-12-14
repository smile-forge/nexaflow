using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// Lays an OpenDocument text out as the pages it is printed on: each page its paper at its own size, its margins, its header and footer, its
/// body set in its columns, the footnotes its lines cite at its foot — one under another, as a reader turns them.
///
/// <para>
/// <strong>Laid once, placed by the pages.</strong> Every line of every paragraph, every row of every table is laid once as a tree of its
/// own (<see cref="OdtSlice"/>), knowing nothing of where it will stand; the pages are then filled with them in order, a slice moving whole
/// to the next page where it does not fit or where what it must keep with does not, and each is put down where it fell.
/// </para>
/// <para>
/// <strong>A page is the size it is written to be.</strong> Every measure the document says in points is laid at the screen's points (a
/// point is 1/72 inch, a device-independent pixel 1/96), scaled as the reader scales the text — so a page is laid at its own size
/// whatever room it lands in, and zooming is the element's.
/// </para>
/// <para>
/// Nothing here reads the source or decides anything from an offset (R12, R13): what each element is and how it is set is on the tree its
/// stages worked over (<see cref="OdtElementNode"/>, <see cref="OdtDocumentNode"/>).
/// </para>
/// </summary>
public sealed partial class OdtBuilder(ContentReading reading, EditState state, LayoutStyle style, bool isReadOnly, ILayoutMedium medium,
                                       LayoutHost host)
    : ContentBuilder(reading, state, style, isReadOnly, medium, host)
{
    /// <summary>The room round every page, and twice it between two pages, in device-independent pixels.</summary>
    internal const double PageMargin = 12;

    /// <summary>Device-independent pixels to a point.</summary>
    internal const double DipsPerPoint = 96.0 / 72.0;

    /// <summary>What every measure in points is laid at: a point in pixels, scaled as the reader's text size is.</summary>
    private double K => DipsPerPoint * Style.TextSize / LayoutStyle.DefaultTextSize;

    /// <summary>The document as its stages worked it out.</summary>
    private OdtDocumentNode Document => (OdtDocumentNode)Reading.Root.Node;

    private readonly List<LayoutDiagnostic> _trouble = [];

    protected override Laid? Build()
    {
        if (Reading.Root.Node is not OdtDocumentNode document) return null;

        if (document.Body is null)
            return document.Roots.Any() ? AsSource("This is not an OpenDocument text: it holds no office:text.") : null;

        var pages = Paginate(document);
        var laid = Emit(pages);

        // What was kept and not laid holds its heights alone from here, not what measured them.
        foreach (var block in _touched) block.LetGo();
        _shapes?.Aged();
        _regions?.Aged();

        return laid;
    }

    /// <summary>How the source of a document that will not lay out is set.</summary>
    protected override LayoutCharacters Characters => new(Style.Face(Style.MonoFont), Style.TextSize, Style.Text);

    /// <summary>A page is drawn at its own size, whatever room it lands in.</summary>
    protected override double Within(double room) => double.PositiveInfinity;

    // ── Parts ───────────────────────────────────────────────────────────────

    /// <summary>The part laid from <paramref name="node"/>, found under <paramref name="holder"/>.</summary>
    private static IEnumerable<ContentPart> Elements(ContentPart holder)
    {
        foreach (var child in holder.Children)
            if (!child.Derived && child.Node is OdtElementNode) yield return child;
    }

    private static OdtElementNode Element(ContentPart part) => (OdtElementNode)part.Node;

    private static bool Is(ContentPart part, OdtName name) => part.Node is OdtElementNode element && element.Name == name;

    /// <summary>The first element under <paramref name="holder"/> named <paramref name="name"/>.</summary>
    private static ContentPart? Child(ContentPart holder, OdtName name) => Elements(holder).FirstOrDefault(part => Is(part, name));

    /// <summary>The part standing for the document's own text — <c>office:text</c>.</summary>
    private ContentPart? TextPart()
    {
        foreach (var root in Elements(Reading.Root))
        {
            if (!Is(root, OdtNames.Office.DocumentContent) && !Is(root, OdtNames.Office.Document)) continue;
            if (Child(root, OdtNames.Office.Body) is not { } body) continue;
            if ((Child(body, OdtNames.Office.Text) ?? Elements(body).FirstOrDefault(held => !OdtNames.OtherDocument(Element(held).Name))) is { } text) return text;
        }

        return null;
    }

    /// <summary>Where, between an element's tags, something written into it would go: just after its opening tag.</summary>
    private static ISourcePart Inside(ContentPart element)
    {
        var opening = element.Children.FirstOrDefault(child => !child.Derived && child.Kind == OdtKinds.Tag && child.Role == Roles.Open);

        // One written shut holds its one place where its tag shuts, which an edit there opens — not at its end, where whatever follows begins.
        if (opening?.Children.LastOrDefault(child => !child.Derived) is { Text: "/>" } closer) return new SourceSpan(closer.Start, 0);

        return new SourceSpan(opening?.End ?? element.Start, 0);
    }

    // ── Inks and faces ──────────────────────────────────────────────────────

    private readonly Dictionary<uint, LayoutInk> _inks = [];

    internal LayoutInk Ink(uint argb)
    {
        if (_inks.TryGetValue(argb, out var ink)) return ink;

        return _inks[argb] = Medium.Ink(new LayoutColor((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
    }

    /// <summary>What ink is on paper where the document says none: black.</summary>
    private const uint Paper = 0xFFFFFFFF;

    private const uint Black = 0xFF000000;

    /// <summary>The family a document sets text in where its styles name none — what an office suite sets it in.</summary>
    private const string DocumentFace = "Liberation Serif, Times New Roman, serif";

    internal LayoutFace Face(OdtRunLook run) => Style.Face(run.Font is { Length: > 0 } font ? Family(font) : DocumentFace, run.Weight, run.Italic);

    /// <summary>The family a run naming <paramref name="font"/> is set in: that font, falling back on the document's — said once for each font a laying sets.</summary>
    private string Family(string font) => _families.TryGetValue(font, out var family) ? family : _families[font] = font + ", " + DocumentFace;

    private readonly Dictionary<string, string> _families = [];

    /// <summary>The words this document's layings set, kept from one to the next — or null where nothing keeps the document's laying.</summary>
    private KeptShapes? Shapes
    {
        get
        {
            if (_shapes is not null || Memory is not { } memory) return _shapes;
            if (memory.Recalled<KeptShapes>(typeof(KeptShapes)) is not { } kept) memory.Keep(typeof(KeptShapes), kept = new KeptShapes());

            return _shapes = kept;
        }
    }

    private KeptShapes? _shapes;

    /// <summary><paramref name="text"/> set as <see cref="ILayoutMedium.Shape"/> sets it — the words an earlier laying set the same way, where one did.</summary>
    private IShapedText ShapedOnce(string text, LayoutFace face, double size, LayoutInk ink, TextLines lines = TextLines.None, LayoutInk? dots = null) =>
        Shapes is { } kept ? kept.Shaped(Medium, text, face, size, ink, lines, dots) : Medium.Shape(text, face, size, ink, lines, dots);

    /// <summary>How big <paramref name="run"/>'s letters are laid, raised or lowered ones smaller.</summary>
    internal double Size(OdtRunLook run) => Math.Max(1, run.Size * (run.Raise != 0 ? run.Scale : run.Scale < 1 ? run.Scale : 1) * K);

    /// <summary>The colour <paramref name="run"/>'s letters are drawn in: its own, or black — white on a dark wash.</summary>
    internal LayoutInk Inked(OdtRunLook run, uint? behind)
    {
        if (run.Ink is { } own) return Ink(own);

        return Ink(behind is { } wash && Dark(wash) ? Paper : Black);
    }

    private static bool Dark(uint argb) =>
        (0.299 * ((argb >> 16) & 0xFF)) + (0.587 * ((argb >> 8) & 0xFF)) + (0.114 * (argb & 0xFF)) < 128;
}

/// <summary>The kinds of piece an OpenDocument's pages are laid out of.</summary>
public static class OdtPieceKinds
{
    public const string Pages = "odt-pages";
    public const string Page = "odt-page";
    public const string Header = "odt-header";
    public const string Footer = "odt-footer";
    public const string Body = "odt-body";
    public const string Notes = "odt-notes";
    public const string Line = "odt-line";
    public const string Words = "odt-words";
    public const string Label = "odt-label";
    public const string Tab = "odt-tab";
    public const string Row = "odt-row";
    public const string Cell = "odt-cell";
    public const string Frame = "odt-frame";
    public const string Picture = "odt-picture";
    public const string Shape = "odt-shape";
    public const string Comment = "odt-comment";
    public const string Box = "odt-box";

    /// <summary>What a slice or a frame is held under to be put down by a mount: a top standing for nothing, which no question of the layout meets.</summary>
    public const string Slice = "odt-slice";
}
