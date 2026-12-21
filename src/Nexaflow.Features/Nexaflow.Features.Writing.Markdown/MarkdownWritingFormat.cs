using System.IO;
using System.Text;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;
using Nexaflow.Plugins;

namespace Nexaflow.Features.Writing.Markdown;

/// <summary>
/// Markdown, as the Writing page opens it: a Markdown file or a Markdown Package (*.mdz), shown rendered and written in place, as its source,
/// or both side by side, with an outline of its headings — and a file of one notation, a tune, which is drawn whole by that notation's own
/// language rather than being a document (<see cref="SingleBlockFiles"/>).
/// </summary>
[Subfeature("writing", FormatId,
    DisplayName = "Markdown",
    Description = "Markdown documents and Markdown Packages (*.mdz), and files of one notation — a tune — drawn whole.",
    Order = 0)]
public sealed class MarkdownWritingFormat : IWritingFormat
{
    /// <summary>The format's id, and its sub-feature's.</summary>
    public const string FormatId = "markdown";

    public string Id => FormatId;

    public string DisplayName => "Markdown";

    public IReadOnlyList<string> Extensions { get; } = [".md", ".markdown", MarkdownPackage.Extension, .. SingleBlockFiles.Extensions];

    /// <summary>A document is offered as a package first, its attachments in it, or as a file beside them; a file of one notation stays that.</summary>
    public IReadOnlyList<WritingFileType> SaveTypesFor(string path)
    {
        if (SingleBlockFiles.LanguageOf(path) is null)
            return [new(Str.Get("Markdown.SaveAs.Package"), MarkdownPackage.Extension), new("Markdown", ".md")];

        var extension = Path.GetExtension(path);
        return [new(extension.TrimStart('.').ToUpperInvariant(), extension)];
    }

    /// <summary>A tune's own notation for a file of one; null — Markdown — for a document.</summary>
    public string WrittenIn(string path) => SingleBlockFiles.LanguageOf(path) ?? ContentLanguages.MarkdownLanguage;

    /// <summary>Found from the file, as any text file's is.</summary>
    public Encoding? Encoding => null;

    public IWritingPackage? Package => MarkdownWritingPackage.Instance;

    public IWritingAttachments? Attachments => MarkdownWritingAttachments.Instance;

    public WritingViews Views => WritingViews.Rendered | WritingViews.Source | WritingViews.Split;

    public bool HasOutline => true;

    public WritingUnit Unit => WritingUnit.SourceLines;

    public bool WritesAsTyped => true;

    /// <summary>Each a line feed while open, which is how Markdown reads a line's end; written back as the file wrote them.</summary>
    public WritingLineEnds LineEnds => WritingLineEnds.LineFeeds;
}
