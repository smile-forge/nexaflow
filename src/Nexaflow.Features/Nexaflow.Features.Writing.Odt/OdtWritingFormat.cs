using System.IO;
using System.Text;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Odt;
using Nexaflow.Markdown.Odt;
using Nexaflow.Plugins;

namespace Nexaflow.Features.Writing.Odt;

/// <summary>
/// OpenDocument text, as the Writing page opens it: an .odt package or .ott template unpacked, or a flat .fodt read whole, drawn as the pages
/// it is printed on and written in place — the words typed spelled as ODF spells them and every tag and style left as it was. It has one
/// view, since its XML is not worth writing by hand, and an outline of its headings.
/// </summary>
[Subfeature("writing", FormatId,
    DisplayName = "OpenDocument text (ODT)",
    Description = "OpenDocument text documents (*.odt, *.ott, *.fodt), drawn as their pages and written in place.",
    Order = 2)]
public sealed class OdtWritingFormat : IWritingFormat
{
    /// <summary>The format's id, and its sub-feature's.</summary>
    public const string FormatId = "odt";

    /// <summary>A flat OpenDocument's extension: the whole document as one XML file.</summary>
    public const string FlatExtension = OdtFlat.Extension;

    public string Id => FormatId;

    public string DisplayName => Str.Get("Odt.Format.Name");

    public IReadOnlyList<string> Extensions { get; } = [.. OdtPackage.Extensions, FlatExtension];

    /// <summary>The type it was opened as first, then the others it may be saved as: a package, a template, or one flat file.</summary>
    public IReadOnlyList<WritingFileType> SaveTypesFor(string path)
    {
        WritingFileType package = new(Str.Get("Odt.Format.Name"), ".odt");
        WritingFileType template = new(Str.Get("Odt.Format.Template"), ".ott");
        WritingFileType flat = new(Str.Get("Odt.Format.Flat"), FlatExtension);

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            FlatExtension => [flat, package, template],
            ".ott" => [template, package, flat],
            _ => [package, template, flat],
        };
    }

    public string? WrittenIn(string path) => OdtParser.Language;

    /// <summary>Found from the file, as XML's is: its mark, else UTF-8.</summary>
    public Encoding? Encoding => null;

    /// <summary>An .odt or .ott: unpacked while it is open, its styles and content parts the text written in.</summary>
    public IWritingPackage? Package => OdtWritingPackage.Instance;

    /// <summary>None: what a package shows is in it, and what a flat document shows is written into it.</summary>
    public IWritingAttachments? Attachments => null;

    /// <summary>A package saved flat has its pictures written into it, and a flat document saved as a package has them written out beside its parts.</summary>
    public IWritingRespelling? Respelling => OdtWritingRespelling.Instance;

    public WritingViews Views => WritingViews.Rendered;

    /// <summary>Yes: its headings are the outline's.</summary>
    public bool HasOutline => true;

    public WritingUnit Unit => WritingUnit.Paragraphs;

    /// <summary>The paragraphs it draws — never its XML — each written as a reader writes one.</summary>
    public IDocumentUnits UnitsOf(string source) => OdtParagraphUnits.Of(source);

    /// <summary>No: what is typed is words among tags and styles, never the source as a whole.</summary>
    public bool WritesAsTyped => false;

    /// <summary>As written: a line's end in XML is a space between tags, and the file keeps whichever it had.</summary>
    public WritingLineEnds LineEnds => WritingLineEnds.AsWritten;

    /// <summary>A file that is no OpenDocument is not drawn as one: its text would be drawn as a document's.</summary>
    public string? ReasonNotOpened(ContentDocument source) => Opens(source) ? null : Str.Get("Odt.Error.NotOdt");

    /// <summary>
    /// Whether <paramref name="source"/> is an OpenDocument: whether its content part — what follows the styles part, or all of a flat document —
    /// binds OpenDocument's office namespace, as every part does.
    /// </summary>
    internal static bool Opens(ContentDocument source)
    {
        var (start, end) = OdtPackage.ContentOf(source);

        return source.IndexOf("urn:oasis:names:tc:opendocument:xmlns:office:1.0", start, end) >= 0;
    }
}

/// <summary>An OpenDocument package, its parts read where they stand while open and written whole on each save (<see cref="OdtPackage"/>).</summary>
internal sealed class OdtWritingPackage : IWritingPackage
{
    public static OdtWritingPackage Instance { get; } = new();

    private OdtWritingPackage() { }

    public bool Names(string path) => OdtPackage.Names(path);

    public Task<WritingUnpacked> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct) =>
        OdtPackage.UnpackAsync(vfs, package, folder, ct);

    public Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, ContentDocument document, IReadOnlyList<PackageTextPart> read, string folder,
                                                 string package, CancellationToken ct) =>
        OdtPackage.PackAsync(vfs, document, read, folder, package, ct);
}
