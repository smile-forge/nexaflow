using System.Text;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Docx;
using Nexaflow.Plugins;

namespace Nexaflow.Features.Writing.Docx;

/// <summary>
/// A Word document, as the Writing page opens it: drawn as Word lays it out on its pages — its styles, lists, tables, pictures, shapes,
/// charts, diagrams and equations, its headers and footers — to be read, not written in (<see cref="CanBeEdited"/>). It is a package, worked
/// on unpacked and packed again where it is saved; it has one view, since its markup is not worth writing by hand, and an outline of its
/// headings.
/// </summary>
[Subfeature("writing", FormatId,
    DisplayName = "Word document (DOCX)",
    Description = "Word documents (*.docx), drawn as Word lays them out on their pages, to read.",
    Order = 2)]
public sealed class DocxWritingFormat : IWritingFormat
{
    /// <summary>The format's id, and its sub-feature's.</summary>
    public const string FormatId = "docx";

    public string Id => FormatId;

    public string DisplayName => Str.Get("Docx.Format.Name");

    public IReadOnlyList<string> Extensions => DocxPackage.Extensions;

    /// <summary>Saved as what it was opened as — a document with macros stays one, a template stays one — or as a Word document.</summary>
    public IReadOnlyList<WritingFileType> SaveTypesFor(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        WritingFileType document = new(Str.Get("Docx.Format.Name"), ".docx");
        return extension is ".dotx"
            ? [new WritingFileType(Str.Get("Docx.Format.Name") + $" ({extension})", extension), document]
            : [document];
    }

    public string WrittenIn(string path) => DocxParser.Language;

    /// <summary>The text of its parts is read from its package, as UTF-8 or as each part says; nothing reads the file itself as text.</summary>
    public Encoding? Encoding => System.Text.Encoding.UTF8;

    public IWritingPackage? Package => DocxWritingPackage.Instance;

    public IWritingAttachments? Attachments => null;

    public WritingViews Views => WritingViews.Rendered;

    public bool HasOutline => true;

    public WritingUnit Unit => WritingUnit.Paragraphs;

    /// <summary>The paragraphs its body draws — never its markup — each written as a reader writes one.</summary>
    public IDocumentUnits UnitsOf(string source) => DocxParagraphUnits.Of(source);

    /// <summary>No: what is typed is words among markup, never the source as a whole.</summary>
    public bool WritesAsTyped => false;

    /// <summary>No: Word documents are a preview, opened to be read. Writing in one works, and is held to by its tests, which ask for it here.</summary>
    public bool CanBeEdited { get; init; }

    /// <summary>As written: the text is the package's parts as they are, every character kept.</summary>
    public WritingLineEnds LineEnds => WritingLineEnds.AsWritten;

    /// <summary>In both names Word's markup goes by, transitional and strict, and in no content type: a part said to be Word's need not be written in it.</summary>
    private const string WordMarkup = "wordprocessingml/";

    /// <summary>A package that holds no document part is not drawn as one.</summary>
    public string? ReasonNotOpened(ContentDocument source) =>
        source.Length >= DocxPackageText.Opening.Length && source.Slice(0, DocxPackageText.Opening.Length) == DocxPackageText.Opening
        && source.IndexOf(WordMarkup) >= 0
            ? null
            : Str.Get("Docx.Error.NotDocx");
}

/// <summary>A Word document's package as the Writing page works on one: its parts read where they stand while open, written whole on each save.</summary>
internal sealed class DocxWritingPackage : IWritingPackage
{
    public static DocxWritingPackage Instance { get; } = new();

    private DocxWritingPackage() { }

    /// <summary>Every Word document is a package.</summary>
    public bool Names(string path) => DocxPackage.Names(path);

    public Task<WritingUnpacked> UnpackAsync(IO.Common.IVirtualFileSystem vfs, string package, string folder, CancellationToken ct) =>
        DocxPackage.UnpackAsync(vfs, package, folder, ct);

    public Task<IReadOnlyList<string>> PackAsync(IO.Common.IVirtualFileSystem vfs, ContentDocument document, IReadOnlyList<PackageTextPart> read, string folder,
                                                 string package, CancellationToken ct) =>
        DocxPackage.PackAsync(vfs, document, read, folder, package, ct);
}
