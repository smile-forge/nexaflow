using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// Another PDF's text, as a page edit joins it into this one's: every object numbered past the objects this document has, so none is
/// named twice, and read as a document of its own — its catalog, its pages and what they name — by the parts of the document that
/// take in what it brings (<see cref="IPdfCarrier"/>).
/// <para>
/// A stream of it whose data the text does not hold names its data as this document holds it (<c>/Held</c> and a number): its own
/// document's data is no data of this one's.
/// </para>
/// </summary>
internal sealed class PdfInsertedDocument
{
    private readonly ContentNode _read;

    /// <param name="text">The other document's text, as <see cref="PdfParser"/> reads one.</param>
    /// <param name="by">How far every object of it is numbered on.</param>
    public PdfInsertedDocument(string text, long by)
    {
        var renumbered = new StringBuilder();
        foreach (var section in PdfParser.Parse(text).Children) Renumbered(section, by, renumbered);

        Text = renumbered.ToString();
        _read = PdfParser.Parse(Text);
        Objects = PdfObjects.Of(ContentDocument.Of(Text));
        Lookup = new PdfLookup(Objects);
        Root = Objects.Root;
        Catalog = Objects.Catalog();
        Highest = Objects.Highest;
        Pages = [.. Enumerable.Range(0, Objects.PageCount).Select(index => Objects.PageObject(index)).OfType<long>()];
        Shared = [.. _read.Children.Where(static section => section.Kind == PdfKinds.Shared)
                         .SelectMany(static section => section.Children).Where(part => part.Kind == PdfKinds.Object && Number(part) != Root).Select(Read)];
        PageObjects = [.. _read.Children.Where(static section => section.Kind == PdfKinds.Page)
                              .Select(section => (IReadOnlyList<ContentNode>)[.. section.Children.Where(static part => part.Kind == PdfKinds.Object).Select(Read)])];
    }

    /// <summary>Its text, numbered on.</summary>
    public string Text { get; }

    /// <summary>Its objects, numbered on.</summary>
    public PdfObjects Objects { get; }

    /// <summary>Its text read beyond one value.</summary>
    public PdfLookup Lookup { get; }

    /// <summary>The number of its catalog, or null.</summary>
    public long? Root { get; }

    /// <summary>Its catalog's dictionary, or null.</summary>
    public ContentNode? Catalog { get; }

    /// <summary>The highest number any object of it has, numbered on.</summary>
    public long Highest { get; }

    /// <summary>Its pages' objects, in order.</summary>
    public IReadOnlyList<long> Pages { get; }

    /// <summary>Every object it shares among its pages but its catalog, as written.</summary>
    public IReadOnlyList<ContentNode> Shared { get; }

    /// <summary>Each page's own objects — the page's first — as written, in order.</summary>
    public IReadOnlyList<IReadOnlyList<ContentNode>> PageObjects { get; }

    /// <summary>The dictionary of object <paramref name="number"/> of it, or null.</summary>
    public ContentNode? Body(long? number) => number is { } said ? Objects.Object(said)?.Part(Roles.Body) : null;

    /// <summary>Whether object <paramref name="number"/> is one of it.</summary>
    public bool Holds(long number) => Objects.Object(number) is not null;

    /// <summary>The number <paramref name="written"/> — an object as written — has.</summary>
    public static long? Number(ContentNode written) => PdfValues.Number(written.Part(PdfRoles.ObjectNumber)) is { } number ? (long)number : null;

    /// <summary>Object <paramref name="written"/>, as the text holds it, read as one object on its own: its parts placed from where it starts.</summary>
    private ContentNode Read(ContentNode written) => Number(written) is { } number && Objects.Object(number) is { } read ? read : written;

    /// <summary><paramref name="node"/> written again into <paramref name="into"/>, every object's number and every reference numbered on by <paramref name="by"/>.</summary>
    private static void Renumbered(ContentNode node, long by, StringBuilder into)
    {
        // A stream's operators name no object.
        if (node.Kind == PdfKinds.Stream || node.Children.Count == 0)
        {
            into.Append(node.Print());
            return;
        }

        var numbered = node.Kind is PdfKinds.Object or PdfKinds.Reference;
        foreach (var child in node.Children)
        {
            if (numbered && child.Role == PdfRoles.ObjectNumber && long.TryParse(child.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                into.Append((number + by).ToString(CultureInfo.InvariantCulture));
            else
                Renumbered(child, by, into);
        }
    }
}
