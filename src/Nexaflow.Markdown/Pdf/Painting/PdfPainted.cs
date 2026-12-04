using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// Each page of a PDF written as text worked out into what it draws (<see cref="PdfDrawnPage"/>): its size as shown, its content
/// and its annotations' appearances painted (<see cref="PdfPainting"/>), and where its links go. What the pages share is left as
/// it was read.
/// </summary>
/// <param name="resources">Whoever read the document; null where none did, so only what the text says is drawn.</param>
/// <param name="objects">Every object of the reading, where a page names one it does not hold.</param>
public sealed class PdfPainted(IPdfResources? resources, PdfObjects? objects) : IAstStage
{
    public string Name => "pdf-painted";

    public ContentNode Run(ContentNode tree)
    {
        if (!tree.Children.Any(static section => section.Kind == PdfKinds.Page)) return tree;

        // A reading that keeps nothing beside it is read whole, so the tree is all there is to find an object in.
        var known = objects ?? PdfObjects.Of(ContentDocument.Of(tree.Print()));
        resources?.Reading(known);

        return tree.With([.. tree.Children.Select(section => Painted(section, known))]);
    }

    private ContentNode Painted(ContentNode section, PdfObjects known) =>
        section.Kind != PdfKinds.Page || section is PdfDrawnPage ? section : Drawn(section, known);

    /// <summary>
    /// One page drawn alone, as <see cref="Run"/> draws each of a document's (<see cref="PdfDrawnPages"/>): <paramref name="section"/>, read
    /// by itself (<see cref="PdfParser.Page"/>), finding what it names among the objects of the reading this stage was made for.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stage was made without the objects of its reading.</exception>
    /// <exception cref="ArgumentException"><paramref name="section"/> is no page.</exception>
    public PdfDrawnPage Page(ContentNode section)
    {
        if (section is PdfDrawnPage drawn) return drawn;
        if (section.Kind != PdfKinds.Page) throw new ArgumentException("Only a page is drawn alone.", nameof(section));

        var known = objects ?? throw new InvalidOperationException("A page is drawn alone among the objects of its reading, which this stage was made without.");
        resources?.Reading(known);

        return Drawn(section, known);
    }

    private PdfDrawnPage Drawn(ContentNode section, PdfObjects known)
    {
        var page = new PdfPageSection(section, known);
        var (reach, dictionary, size, fromUser) = (page.Reach, page.Dictionary, page.Box.Size, page.Box.FromUser);
        var shown = new LayoutRect(size);

        var log = new PdfPaintingLog(PdfOptionalShown.From(known.Catalog(), reach), resources?.PicturesArrived ?? 0);

        var contents = PdfValues.Entry(dictionary, "Contents");
        var streams = (reach.Resolved(contents) is { Kind: PdfKinds.Array } array ? PdfValues.Items(array) : contents is null ? [] : [contents])
                      .Select(reach.Operations).OfType<ContentNode>().ToList();

        var painted = new List<PdfDrawn>
        {
            new PdfPainting(reach, resources, fromUser, log, onPage: true, shown).Paint(streams, PdfValues.Entry(dictionary, "Resources"), LayoutMatrix.Identity),
        };

        var links = new List<PdfLinkArea>();
        foreach (var annotation in PdfValues.Items(reach.Entry(dictionary, "Annots")))
            Annotation(reach.Resolved(annotation), reach, known, fromUser, log, shown, painted, links);

        var drawing = new PdfDrawing(PdfDrawingRole.Root, painted, Rectangle(shown));

        return new PdfDrawnPage(section, new PdfPageDrawing(size, fromUser, drawing, links, log.Omissions) { Waiting = log.Waiting });
    }

    private static PdfContour Rectangle(LayoutRect box)
    {
        var writer = new PdfContour.Writer();
        writer.Rectangle(box.X, box.Y, box.Width, box.Height);

        return writer.Take();
    }

    /// <summary>An annotation (12.5): its appearance drawn over the page where it shows, and where it goes where it is a link.</summary>
    private void Annotation(ContentNode? annotation, PdfReach reach, PdfObjects known, LayoutMatrix fromUser, PdfPaintingLog log, LayoutRect shown,
                            List<PdfDrawn> painted, List<PdfLinkArea> links)
    {
        if (annotation is null || reach.Rectangle(PdfValues.Entry(annotation, "Rect")) is not { } rect) return;

        // Hidden (bit 2) and not to be viewed (bit 6) are not drawn; a popup is drawn only when opened, which a page is not.
        var flags = (int)reach.Number(annotation, "F", 0);
        var subtype = reach.Name(annotation, "Subtype");
        if ((flags & (2 | 32)) != 0 || subtype == "Popup") return;
        if (PdfValues.Entry(annotation, "OC") is { } membership && !log.Optional.Shows(membership, reach)) return;

        if (subtype == "Link" && Link(annotation, reach, known, PdfGeometry.Transform(rect, fromUser)) is { } link) links.Add(link);

        if (Appearance(annotation, reach) is not { } appearance) return;

        var form = appearance.Part(Roles.Body);
        if (reach.Rectangle(PdfValues.Entry(form, "BBox")) is not { Width: > 0, Height: > 0 } box) return;

        // The appearance's box, through its matrix, is stretched onto the annotation's rectangle (12.5.5).
        var placed = PdfGeometry.Transform(box, reach.Matrix(PdfValues.Entry(form, "Matrix"), LayoutMatrix.Identity));
        if (placed.Width <= 0 || placed.Height <= 0) return;

        var onto = LayoutMatrix.Translation(-placed.X, -placed.Y)
                   * LayoutMatrix.Scaling(rect.Width / placed.Width, rect.Height / placed.Height)
                   * LayoutMatrix.Translation(rect.X, rect.Y);

        var painting = new PdfPainting(reach, resources, fromUser, log, onPage: true, shown);
        painted.Add(painting.PaintForm(appearance, onto, subtype ?? "Annot", PdfDrawingRole.Appearance));
    }

    /// <summary>The appearance an annotation shows normally: its <c>/AP /N</c>, or the state its <c>/AS</c> picks of several.</summary>
    private static ContentNode? Appearance(ContentNode annotation, PdfReach reach)
    {
        var normal = PdfValues.Entry(reach.Entry(annotation, "AP"), "N");
        if (normal is null) return null;

        if (reach.ObjectOf(normal) is { } found && found.Children.Any(static part => part.Kind == PdfKinds.Stream)) return found;

        var state = reach.Name(annotation, "AS");
        return state is null ? null : reach.ObjectOf(PdfValues.Entry(reach.Resolved(normal), state));
    }

    /// <summary>Where a link goes (12.5.6.5): its action's address, or the page and height its destination names.</summary>
    private static PdfLinkArea? Link(ContentNode annotation, PdfReach reach, PdfObjects known, LayoutRect area)
    {
        var action = reach.Entry(annotation, "A");

        if (reach.Name(action, "S") == "URI" && reach.Entry(action, "URI") is { } address)
            return new PdfLinkArea(area, Encoding.Latin1.GetString(PdfValues.Bytes(address)), null, null);

        var destination = reach.Name(action, "S") == "GoTo" ? reach.Entry(action, "D") : reach.Entry(annotation, "Dest");
        if (Destination(destination, reach, known, 0) is not { } items || items.Count == 0) return null;

        var top = PdfValues.Name(items.ElementAtOrDefault(1)) switch
        {
            "XYZ" => PdfValues.Number(reach.Resolved(items.ElementAtOrDefault(3))),
            "FitH" or "FitBH" => PdfValues.Number(reach.Resolved(items.ElementAtOrDefault(2))),
            "FitR" => PdfValues.Number(reach.Resolved(items.ElementAtOrDefault(5))),
            _ => null,
        };

        return PdfValues.Reference(items[0]) is { } target && known.PageNumber(target) is { } page ? new PdfLinkArea(area, null, page, top) : null;
    }

    /// <summary>
    /// A destination as its array (12.3.2.2): written out, or named — by a name in the catalog's <c>/Dests</c>, or by a string in its
    /// name tree — and, either way, perhaps a dictionary holding it as <c>/D</c>.
    /// </summary>
    private static List<ContentNode>? Destination(ContentNode? destination, PdfReach reach, PdfObjects known, int depth)
    {
        if (destination is null || depth > 4) return null;

        switch (destination.Kind)
        {
            case PdfKinds.Array:
                return [.. PdfValues.Items(destination)];

            case PdfKinds.Dictionary:
                return Destination(reach.Entry(destination, "D"), reach, known, depth + 1);

            case PdfKinds.Name:
                return Destination(reach.Entry(reach.Entry(known.Catalog(), "Dests"), PdfValues.Name(destination)!), reach, known, depth + 1);

            case PdfKinds.String or PdfKinds.Hex:
                var tree = reach.Entry(reach.Entry(known.Catalog(), "Names"), "Dests");
                return Destination(reach.Resolved(Named(tree, PdfValues.Bytes(destination), reach, 0)), reach, known, depth + 1);

            default:
                return null;
        }
    }

    /// <summary>The value a name tree (7.9.6) holds under <paramref name="key"/>, or null.</summary>
    private static ContentNode? Named(ContentNode? tree, byte[] key, PdfReach reach, int depth)
    {
        if (tree is null || depth > 32) return null;

        var names = PdfValues.Items(reach.Entry(tree, "Names")).ToList();
        for (var at = 0; at + 1 < names.Count; at += 2)
            if (PdfValues.Bytes(reach.Resolved(names[at])).AsSpan().SequenceEqual(key)) return names[at + 1];

        foreach (var kid in PdfValues.Items(reach.Entry(tree, "Kids")))
        {
            var child = reach.Resolved(kid);
            var limits = PdfValues.Items(reach.Entry(child, "Limits")).Select(limit => PdfValues.Bytes(reach.Resolved(limit))).ToList();
            if (limits.Count == 2 && (Compare(key, limits[0]) < 0 || Compare(key, limits[1]) > 0)) continue;

            if (Named(child, key, reach, depth + 1) is { } found) return found;
        }

        return null;

        static int Compare(byte[] a, byte[] b) => a.AsSpan().SequenceCompareTo(b);
    }
}

/// <summary>
/// A page of a PDF written as text, as it is drawn (<see cref="PdfPainted"/>): the same characters, and its drawing — whose glyphs
/// are the page's words (<see cref="IDrawnWords"/>), not the codes its strings hold.
/// </summary>
public sealed class PdfDrawnPage : ContentNode, IDrawnWords
{
    private IReadOnlyList<IReadOnlyList<(string Says, SourcePlace From)>>? _lines;

    internal PdfDrawnPage(ContentNode written, PdfPageDrawing drawing) : base(written) => Drawing = drawing;

    /// <summary>What the page draws.</summary>
    public PdfPageDrawing Drawing { get; }

    /// <summary>
    /// Each line of the page's words (<see cref="IDrawnWords"/>), each place counted as the page was read: from the start of the text in
    /// a document read whole, from where the page starts in a page drawn alone (<see cref="PdfDrawnPages.Drawn"/>).
    /// </summary>
    public IEnumerable<IReadOnlyList<(string Says, SourcePlace From)>> Lines => _lines ??= PdfPageWords.Lines(Drawing.Content);

    protected override ContentNode Reshaped(ContentNode shape) => new PdfDrawnPage(shape, Drawing);
}
