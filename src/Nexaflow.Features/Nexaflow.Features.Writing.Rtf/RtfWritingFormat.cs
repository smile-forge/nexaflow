using System.Text;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Rtf;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Plugins;

namespace Nexaflow.Features.Writing.Rtf;

/// <summary>
/// Rich text, as the Writing page opens it: an RTF document drawn as its writer laid it out — its fonts, colours, tables and pictures —
/// and written in place, the words typed spelled as RTF spells them and everything nobody types by hand left as it was. It has one view,
/// since its control words are not worth writing by hand, and no outline, since its headings are styles its reader does not name.
/// </summary>
[Subfeature("writing", FormatId,
    DisplayName = "Rich text (RTF)",
    Description = "Rich-text documents (*.rtf), drawn as they are laid out and written in place.",
    Order = 1)]
public sealed class RtfWritingFormat : IWritingFormat
{
    /// <summary>The format's id, and its sub-feature's.</summary>
    public const string FormatId = "rtf";

    public string Id => FormatId;

    public string DisplayName => Str.Get("Rtf.Format.Name");

    public IReadOnlyList<string> Extensions { get; } = [".rtf"];

    public IReadOnlyList<WritingFileType> SaveTypesFor(string path) => [new(Str.Get("Rtf.Format.Name"), ".rtf")];

    public string? WrittenIn(string path) => RtfParser.Language;

    /// <summary>
    /// Each byte one character, as Latin-1 maps them: RTF escapes everything past seven bits, and a byte a writer left in anyway is a
    /// character of whichever code page the document names at that point, which only the reader knows — so bytes reach it as bytes.
    /// </summary>
    public Encoding? Encoding => Encoding.Latin1;

    public IWritingPackage? Package => null;

    public IWritingAttachments? Attachments => null;

    public WritingViews Views => WritingViews.Rendered;

    public bool HasOutline => false;

    public WritingUnit Unit => WritingUnit.Paragraphs;

    /// <summary>The paragraphs it draws — never its control words — each written as a reader writes one.</summary>
    public IDocumentUnits UnitsOf(string source) => RtfParagraphUnits.Of(source);

    /// <summary>No: what is typed is words among formatting, never the source as a whole.</summary>
    public bool WritesAsTyped => false;

    /// <summary>As written: a line's end in RTF is a space between tokens, and the file keeps whichever it had.</summary>
    public WritingLineEnds LineEnds => WritingLineEnds.AsWritten;

    /// <summary>A file that does not open the way every RTF document does is not drawn as one: its text would be drawn as a document's.</summary>
    public string? ReasonNotOpened(ContentDocument source) => Opens(source) ? null : Str.Get("Rtf.Error.NotRtf");

    /// <summary>Whether <paramref name="source"/> opens as an RTF document — its outermost group and the control word naming the format.</summary>
    internal static bool Opens(string source) => source.StartsWith(@"{\rtf", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="source"/> opens as a Rich Text file does.</summary>
    internal static bool Opens(ContentDocument source) => source.Length >= 5 && source.Slice(0, 5) == @"{\rtf";
}

