using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine.Docx;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// What a Word paragraph reads as, for what reads a document as its words rather than its XML — a search, a copy, a step by words: a line of
/// what it draws, each letter standing for where it was written and each mark — a tab, a break — for the element it was written as; and after
/// it, a line for each paragraph of a text box it draws. What it draws is what writing in it takes as its words (<see cref="DocxDrawn"/>), so
/// a reader finds and steps over exactly what they can write. A place is counted as the paragraph's own parts count theirs
/// (<see cref="IDrawnWords"/>).
/// </summary>
internal sealed partial class DocxParagraph : IDrawnWords
{
    public IEnumerable<IReadOnlyList<(string Says, SourcePlace From)>> Lines
    {
        get
        {
            var read = ContentPart.Of(this, this.IsOrigin ? 0 : this.Offset ?? 0);

            foreach (var paragraph in DocxDrawn.Paragraphs(read, read.Start, read.End))
            {
                var line = new List<(string, SourcePlace)>();

                foreach (var piece in DocxDrawn.Pieces(paragraph))
                    switch (piece.Kind)
                    {
                        case DocxPieceKind.Letters:
                            for (var letter = 0; letter < piece.Reads.Length; letter++) line.Add((piece.Reads[letter].ToString(), new SourcePlace(piece.Start + letter, 1)));
                            break;

                        // A line broken inside the paragraph reads as the end of a line, as it is drawn.
                        case DocxPieceKind.Letter or DocxPieceKind.Mark when piece.Reads.Length > 0:
                            line.Add((piece.Reads == "\u2028" ? "\n" : piece.Reads, new SourcePlace(piece.Start, piece.End - piece.Start)));
                            break;
                    }

                yield return line;
            }
        }
    }
}
