using System.IO;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.PlainText;

namespace Nexaflow.Features.Writing.Model;

/// <summary>
/// Plain text as the Writing page opens it — a text file opened "As Writing", or a file no format claims: its lines as written, in the
/// encoding found from it, drawn as one page of writing. The page's own format, not a sub-feature's: there is nothing of a language's to
/// load for it.
/// </summary>
public sealed class PlainWritingFormat : IWritingFormat
{
    /// <summary>The format's id, which a page is opened with to read a file as plain text.</summary>
    public const string FormatId = "text";

    public static PlainWritingFormat Instance { get; } = new();

    private PlainWritingFormat() { }

    public string Id => FormatId;

    public string DisplayName => Str.Get("Writing.Format.Text");

    public IReadOnlyList<string> Extensions { get; } = [".txt"];

    /// <summary>A text file is saved as what it is — its own extension, or a .txt where it has none.</summary>
    public IReadOnlyList<WritingFileType> SaveTypesFor(string path)
    {
        var extension = Path.GetExtension(path) is { Length: > 1 } own ? own : ".txt";
        return [new(Str.Format("Writing.SaveAs.TextFormat", extension.TrimStart('.').ToUpperInvariant()), extension)];
    }

    public string? WrittenIn(string path) => TextParser.Language;

    /// <summary>Found from the file, as the text page finds it.</summary>
    public System.Text.Encoding? Encoding => null;

    public WritingViews Views => WritingViews.Rendered;

    public bool HasOutline => false;

    public WritingUnit Unit => WritingUnit.SourceLines;

    public bool WritesAsTyped => true;

    /// <summary>As written: a text file's lines are the text language's, whatever ends them.</summary>
    public WritingLineEnds LineEnds => WritingLineEnds.AsWritten;

    public IWritingTally Tally() => new PlainWritingTally();
}

/// <summary>A text file's footer: its words, its lines, and how long the file is.</summary>
internal sealed class PlainWritingTally : IWritingTally
{
    private readonly DocumentCounts _counts = new();

    public void Count(ContentDocument document) => _counts.Count(document.ToString());

    public void Carry(ContentSourceChange change) => _counts.Carry(change);

    public IReadOnlyList<WritingStatusItem> Status(long bytes) =>
    [
        new(Str.Format("Writing.Footer.WordsFormat", _counts.Words)),
        new(Str.Format("Writing.Footer.LinesFormat", _counts.Lines)),
        new(SizeFormatter.FormatBytes(bytes)),
    ];
}
