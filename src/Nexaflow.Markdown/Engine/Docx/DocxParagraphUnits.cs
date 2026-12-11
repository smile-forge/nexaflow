using System.Text;
using System.Text.RegularExpressions;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Engine.Docx;

/// <summary>
/// A Word document as the paragraphs its body draws, for the assistant: each paragraph's words on a line of their own — a line broken inside
/// one read as <see cref="DocxSpelling.LineBreak"/> — and each row of a table on one, its cells a tab apart.
/// <para>
/// <strong>Written as a reader writes it.</strong> An edit is what a reader's would be, picking the words out and typing over them
/// (<see cref="DocxEdits"/>): the words go in set as the first of those they replace, each line of them a paragraph set as the one it was
/// written in, and the markup round them — properties, styles, everything nobody types — stays as it was. A table stays a table: its rows are
/// read, and their words found and replaced, but no row is written over or taken away.
/// </para>
/// </summary>
public sealed class DocxParagraphUnits : IDocumentUnits
{
    /// <summary>One unit: whether it is a table's row; its words, each character with the stretch it stands for; where its words start and end.</summary>
    private sealed record Unit(bool Row, string Words, (int Start, int End)[] From, int Start, int At, int Ends);

    private readonly EditState _state;
    private readonly ContentPart _root;
    private readonly List<Unit> _units;
    private string? _text;

    private DocxParagraphUnits(string source, ContentPart root, List<Unit> units)
    {
        _state = new EditState(source, 0);
        _root = root;
        _units = units;
    }

    /// <summary>The paragraphs of the body of <paramref name="source"/> — a package as its text.</summary>
    public static DocxParagraphUnits Of(string source)
    {
        var tree = DocxParser.Parse(source);
        foreach (var stage in (IAstStage[])[DocxNaming.Instance, DocxReadPackage.Instance, DocxFormatting.Instance, DocxFields.Instance, DocxBlocks.Instance])
            tree = stage.Run(tree);

        var root = ContentPart.Of(tree);
        var units = new List<Unit>();
        var inBody = false;
        foreach (var block in root.Children)
        {
            if (block.Node is DocxBodyHead) { inBody = true; continue; }
            if (block.Node is DocxBodyTail) break;
            if (!inBody) continue;

            Blocks(block, units);
        }

        return new DocxParagraphUnits(source, root, units);
    }

    private static void Blocks(ContentPart block, List<Unit> units)
    {
        switch (block.Node)
        {
            case DocxParagraph:
                units.Add(Read(block, row: false));
                break;

            case DocxTable:
                foreach (var row in block.SelfAndDescendants().Where(part => part.Node is DocxRow))
                    units.Add(Read(row, row: true));
                break;

            case DocxElement { Local: "sdt" or "sdtContent" or "customXml" or "ins" or "moveTo" }:
                foreach (var child in block.Children) Blocks(child, units);
                break;
        }
    }

    /// <inheritdoc/>
    public int Count => _units.Count;

    /// <inheritdoc/>
    public string Text => _text ??= string.Join('\n', _units.Select(unit => unit.Words));

    /// <inheritdoc/>
    public string this[int index] => _units[index].Words;

    /// <inheritdoc/>
    public int UnitAt(int offset)
    {
        var (low, high) = (0, _units.Count - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (_units[middle].Start <= offset) low = middle + 1;
            else high = middle - 1;
        }

        return Math.Max(high, 0);
    }

    /// <inheritdoc/>
    public ContentChange? Written(int first, int last, string words)
    {
        if (first < 0 || first > Count || last < first - 1 || last >= Count || Count == 0) return null;

        words = words.Replace("\r\n", "\n", StringComparison.Ordinal);

        if (last == first - 1)
        {
            if (first < Count) return _units[first].Row ? null : DocxEdits.Written(_state.MoveCaretTo(_units[first].At), _root, words + "\n");

            var end = _units[^1];
            return end.Row ? null : DocxEdits.Written(_state.MoveCaretTo(end.Ends), _root, "\n" + words);
        }

        if (Enumerable.Range(first, last - first + 1).Any(index => _units[index].Row)) return null;

        var from = _units[first].At;
        var until = _units[last].Ends;

        if (words.Length == 0)
        {
            // Taken away, a paragraph goes with its end — or, the last having none, with the end of the one before it.
            var to = last + 1 < Count && !_units[last + 1].Row ? _units[last + 1].At : until;
            if (to == until && first > 0 && !_units[first - 1].Row) from = _units[first - 1].Ends;

            return DocxEdits.Cleared(_root, [new EditRange(from, to - from)], out _) is { } taken ? new ContentChange(taken, from) : null;
        }

        return DocxEdits.Written(until > from ? _state.Select(from, until - from) : _state.MoveCaretTo(from), _root, words);
    }

    /// <inheritdoc/>
    public (ContentChange? Change, int Count) Replaced(Regex pattern, string replacement, int first, int last)
    {
        first = Math.Max(first, 0);
        last = Math.Min(last, Count - 1);

        var writes = new List<ContentWrite>();
        var count = 0;

        for (var index = first; index <= last; index++)
        {
            var unit = _units[index];
            foreach (Match found in pattern.Matches(unit.Words))
            {
                if (found.Length == 0) continue;

                var start = unit.From[found.Index].Start;
                var end = unit.From[found.Index + found.Length - 1].End;
                var said = found.Result(replacement).Replace("\r\n", "\n", StringComparison.Ordinal);

                var change = said.Length > 0
                    ? DocxEdits.Written(_state.Select(start, end - start), _root, said)
                    : DocxEdits.Cleared(_root, [new EditRange(start, end - start)], out _) is { } taken ? new ContentChange(taken, start) : null;

                // What crosses the end of a cell or a row is not written: what is left would not be a table.
                if (change is not { Writes.Count: > 0 } || (writes.Count > 0 && change.Writes[0].Start < writes[^1].End)) continue;

                writes.AddRange(change.Writes);
                count++;
            }
        }

        return count == 0 ? (null, 0) : (new ContentChange(writes, writes[0].Start), count);
    }

    /// <summary>The unit <paramref name="part"/> is: what it draws, and where its words begin and end. A row's cells are a tab apart.</summary>
    private static Unit Read(ContentPart part, bool row)
    {
        var words = new StringBuilder();
        var from = new List<(int, int)>();
        int? at = null;
        var ends = part.Start;
        var cell = default(ContentPart);

        foreach (var paragraph in DocxDrawn.Paragraphs(part, part.Start, part.End))
        {
            var inCell = row ? paragraph.Ancestors().FirstOrDefault(up => up.Node is DocxCell) : null;
            if (row && inCell is not null && cell is not null && !ReferenceEquals(inCell, cell)) Add('\t', paragraph.Start, paragraph.Start);
            else if (row && words.Length > 0) Add(' ', paragraph.Start, paragraph.Start);
            cell = inCell;

            foreach (var piece in DocxDrawn.Pieces(paragraph))
            {
                switch (piece.Kind)
                {
                    case DocxPieceKind.End or DocxPieceKind.Stop:
                        continue;

                    case DocxPieceKind.Letters:
                        for (var letter = 0; letter < piece.Reads.Length; letter++) Add(piece.Reads[letter], piece.Start + letter, piece.Start + letter + 1);
                        break;

                    default:
                        foreach (var letter in piece.Reads) Add(letter, piece.Start, piece.End);
                        break;
                }

                at ??= piece.Start;
                ends = piece.End;
            }

            if (!row) break;
        }

        var stands = row ? part.Start : DocxDrawn.Closing(part);
        return new Unit(row, words.ToString(), [.. from], part.Start, at ?? stands, at is null ? stands : ends);

        void Add(char letter, int start, int end)
        {
            words.Append(letter);
            from.Add((start, end));
        }
    }
}
