using Nexaflow.IO.Documents.Writing;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Odt;

namespace Nexaflow.Features.Writing.Odt;

/// <summary>
/// An OpenDocument's footer: how many words and paragraphs its text draws, and how big the file is. What it draws is only known by working
/// the whole document over — which paragraphs a style hides, which spaces collapse — so a change only says the counts are stale, and they
/// are read again the next time the footer asks, which the page does once a run of changes has settled.
/// </summary>
internal sealed class OdtWritingTally : IWritingTally
{
    private ContentDocument? _document;
    private bool _stale;
    private int _words;
    private int _paragraphs;

    public void Count(ContentDocument document) => (_document, _stale) = (document, true);

    public void Carry(ContentSourceChange change) => (_document, _stale) = (change.After.Document, true);

    /// <summary>Yes: the counts are read from the whole document.</summary>
    public bool CountsWhenSettled => true;

    public IReadOnlyList<WritingStatusItem> Status(long bytes)
    {
        if (_stale && _document is { } document)
        {
            (_words, _paragraphs) = Counted(OdtParser.Text(document.ToString()));
            _stale = false;
        }

        return
        [
            new(Str.Format("Odt.Footer.WordsFormat", _words)),
            new(Str.Format("Odt.Footer.ParagraphsFormat", _paragraphs)),
            new(SizeFormatter.FormatBytes(bytes)),
        ];
    }

    /// <summary>Words — runs of anything that is not white space — and paragraphs, a line each, in one pass.</summary>
    internal static (int Words, int Paragraphs) Counted(string drawn)
    {
        if (drawn.Length == 0) return (0, 0);

        var (words, paragraphs, inWord) = (0, 1, false);
        foreach (var c in drawn)
        {
            if (c == '\n') paragraphs++;

            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }

        return (words, paragraphs);
    }
}
