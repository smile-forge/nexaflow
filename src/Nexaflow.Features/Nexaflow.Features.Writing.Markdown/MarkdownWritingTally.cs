using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Writing.Markdown;

/// <summary>A Markdown document's footer: how many words and lines its source holds, carried through each change.</summary>
internal sealed class MarkdownWritingTally : IWritingTally
{
    private readonly DocumentCounts _counts = new();

    public void Count(ContentDocument document) => _counts.Count(document.ToString());

    public void Carry(ContentSourceChange change) => _counts.Carry(change);

    public IReadOnlyList<WritingStatusItem> Status(long bytes) =>
    [
        new(Str.Format("Markdown.Footer.WordsFormat", _counts.Words)),
        new(Str.Format("Markdown.Footer.LinesFormat", _counts.Lines)),
    ];
}
