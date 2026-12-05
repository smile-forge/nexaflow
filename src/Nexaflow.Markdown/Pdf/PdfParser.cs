using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// Reads a PDF written out as text (<c>PdfAsText</c>, in Nexaflow.IO.Documents) — the objects its pages draw with, in PDF's own
/// syntax, a character to each byte — into the tree its pages are drawn from.
///
/// <para>
/// <strong>The parser only copies.</strong> Every character is a leaf at the offset it was read from, so the tree prints back as
/// exactly what was written: the objects (<see cref="PdfKinds.Object"/>), their values as PDF spells them — names, numbers,
/// strings, arrays, dictionaries of entries, references — and the streams a page is drawn from read as the operations they
/// hold (<see cref="PdfKinds.Operation"/>), each its operands and the operator after them. What any of it means — which font a
/// name is, where a run of text stands — is the stages' to work out.
/// </para>
/// <para>
/// <strong>A page is a stretch of its own.</strong> What the pages share comes first (<see cref="PdfKinds.Shared"/>), then
/// each page from the line opening it (<see cref="PdfKinds.Page"/>) to the next's; read a stretch at a time, a stretch is one
/// of them, so a page is a unit the engine lays and keeps on its own.
/// </para>
/// <para>
/// Nothing is refused. A value cut short, an object never ended, a stream that runs out are read as far as they go and say what
/// is wrong with them; whatever is not PDF is a piece saying it is unreadable, and reading carries on after it.
/// </para>
/// </summary>
public static class PdfParser
{
    /// <summary>The word naming what a document is written in — what its root says it is (<see cref="BlockNode"/>).</summary>
    public const string Language = "pdf";

    /// <summary>
    /// A parse for one document, which hands back what it read last time while the document is the same, so laying it out
    /// again reads none of it again.
    /// </summary>
    public static Func<string, ContentParse> Parsing()
    {
        string? last = null;
        ContentParse? read = null;

        return source =>
        {
            if (read is not null && string.Equals(source, last, StringComparison.Ordinal)) return read;

            last = source;

            return read = new PdfParsing(source).Read(cutsAtPages: false, ends: true);
        };
    }

    /// <summary><paramref name="source"/> — the document as text — as what the pages share and each page.</summary>
    public static ContentNode Parse(string? source) => new PdfParsing(source ?? string.Empty).Read(cutsAtPages: false, ends: true).Tree;

    /// <summary>
    /// A parse for a document read a stretch at a time (<see cref="ContentStretch"/>): each stretch what the pages share or one page,
    /// stopped where the next page opens — however long it is, since a page is laid as a whole.
    /// </summary>
    public static Func<ContentStretch, ContentParse> Windowed() =>
        stretch => new PdfParsing(stretch.Window).Read(cutsAtPages: true, stretch.Ends);

    /// <summary>
    /// One page of a document as text — its stretch, from the line that opens it (<see cref="PdfObjects.PageStretch"/>) — read alone, its
    /// pieces placed from the start of the stretch: what draws the page by itself reads no other.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="stretch"/> does not open a page.</exception>
    public static ContentNode Page(string stretch) =>
        new PdfParsing(stretch).Read(cutsAtPages: true, ends: true).Tree.Children.FirstOrDefault(static section => section.Kind == PdfKinds.Page)
        ?? throw new ArgumentException("A page's stretch opens with the line that opens a page.", nameof(stretch));

    /// <summary>
    /// The object starting at <paramref name="at"/> in <paramref name="source"/> — its number, its value and any stream it holds —
    /// its pieces placed where they stand in <paramref name="source"/>. What the pages share is read this way, an object at a time,
    /// by whatever needs one a page names.
    /// </summary>
    public static ContentNode ObjectAt(string source, int at) => new PdfParsing(source, at).Object();
}

/// <summary>What a piece of a PDF written as text is.</summary>
public static class PdfKinds
{
    /// <summary>What the pages share: everything before the first page.</summary>
    public const string Shared = "pdf-shared";

    /// <summary>One page: the line opening it, its object and the streams it is drawn from.</summary>
    public const string Page = "pdf-page";

    /// <summary>The line opening a section — <c>%%Shared</c>, <c>%%Page 3</c>.</summary>
    public const string Marker = "pdf-marker";

    /// <summary><c>trailer</c> and what it says: which object the document is read from.</summary>
    public const string Trailer = "pdf-trailer";

    /// <summary><c>7 0 obj … endobj</c> — an object, its value and any stream it holds.</summary>
    public const string Object = "pdf-object";

    /// <summary><c>stream … endstream</c> — what an object is drawn from.</summary>
    public const string Stream = "pdf-stream";

    /// <summary>What a stream holds: operations, and the space between them.</summary>
    public const string Content = "pdf-content";

    /// <summary>One operation: its operands, then the operator that works on them — <c>20 150 Td</c>.</summary>
    public const string Operation = "pdf-operation";

    /// <summary>The word an operation ends with — <c>Td</c>, <c>re</c>, <c>Do</c>.</summary>
    public const string Operator = "pdf-operator";

    /// <summary><c>BI … ID … EI</c> — a picture written into a stream, its dictionary and its data.</summary>
    public const string InlineImage = "pdf-inline-image";

    /// <summary>A picture's data written into a stream, read past.</summary>
    public const string ImageData = "pdf-image-data";

    /// <summary>A word of PDF's syntax — <c>obj</c>, <c>R</c>, <c>stream</c>, <c>BI</c>.</summary>
    public const string Keyword = "pdf-keyword";

    /// <summary><c>/Name</c>.</summary>
    public const string Name = "pdf-name";

    /// <summary><c>(a string)</c>, its escapes as written.</summary>
    public const string String = "pdf-string";

    /// <summary><c>&lt;48656C6C6F&gt;</c> — a string spelled in hex.</summary>
    public const string Hex = "pdf-hex";

    /// <summary><c>true</c>, <c>false</c>.</summary>
    public const string Boolean = "pdf-boolean";

    /// <summary><c>null</c>.</summary>
    public const string Null = "pdf-null";

    /// <summary><c>[ … ]</c>.</summary>
    public const string Array = "pdf-array";

    /// <summary><c>&lt;&lt; … &gt;&gt;</c> — its entries.</summary>
    public const string Dictionary = "pdf-dictionary";

    /// <summary>One entry of a dictionary: its key, then its value.</summary>
    public const string Entry = "pdf-entry";

    /// <summary><c>7 0 R</c> — the object numbered 7.</summary>
    public const string Reference = "pdf-reference";

    /// <summary>Characters that are not PDF where they stand.</summary>
    public const string Unreadable = "pdf-unreadable";
}

/// <summary>What a piece of a PDF written as text is to what holds it.</summary>
public static class PdfRoles
{
    /// <summary>The number naming an object, where it is written and where it is referred to.</summary>
    public const string ObjectNumber = "pdf-object-number";

    /// <summary>The generation an object's number is in.</summary>
    public const string Generation = "pdf-generation";

    /// <summary>An entry's key.</summary>
    public const string Key = "pdf-key";

    /// <summary>An entry's value.</summary>
    public const string Value = "pdf-value";
}
