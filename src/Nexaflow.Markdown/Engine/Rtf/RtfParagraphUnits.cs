using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Rtf;

namespace Nexaflow.Markdown.Engine.Rtf;

/// <summary>
/// An RTF document as the paragraphs it draws, for the assistant: each paragraph's words on a line of their own — a line broken inside one
/// read as <see cref="RtfSpelling.LineBreak"/> — and each row of a table on one, its cells a tab apart.
/// <para>
/// <strong>Written as a reader writes it.</strong> An edit is what a reader's would be, picking the words out and typing over them
/// (<see cref="RtfEdits"/>): the words go in set as the first of those they replace, each line of them a paragraph that goes on set as the
/// one it was written in, and the machinery round them — groups, fonts, styles, everything this reader does not draw — stays as it was. A
/// table stays a table: its rows are read, and their words found and replaced, but no row is written over or taken away.
/// </para>
/// </summary>
public sealed class RtfParagraphUnits : IDocumentUnits
{
    /// <summary>
    /// One unit: whether it is a table's row; its words, each character with the stretch of source it stands for; where it starts; where its
    /// words begin and end — where its end is, for one with none; and the end of the paragraph it is, where it has one.
    /// </summary>
    private sealed record Unit(bool Row, string Words, (int Start, int End)[] From, int Start, int At, int Ends, (int Start, int End)? Mark);

    private readonly EditState _state;
    private readonly ContentPart _root;
    private readonly List<Unit> _units;
    private string? _text;

    private RtfParagraphUnits(string source, ContentPart root, List<Unit> units)
    {
        _state = new EditState(0);
        _root = root;
        _units = units;
    }

    /// <summary>The paragraphs of <paramref name="source"/>.</summary>
    public static RtfParagraphUnits Of(string source)
    {
        var root = ContentPart.Of(RtfParser.Parse(source));
        var units = new List<Unit>();

        foreach (var block in root.Children)
        {
            if (block.Derived || block.Role == Roles.Trivia) continue;

            if (block.Kind == MarkdownKinds.Paragraph) units.Add(Read(block, row: false));
            else if (block.Kind == MarkdownKinds.Table)
                foreach (var row in block.Children.Where(part => part.Kind == MarkdownKinds.Row)) units.Add(Read(row, row: true));
        }

        // What follows the last paragraph's end — the document's closing brace — is no paragraph, where it draws nothing.
        while (units.Count > 0 && units[^1] is { Row: false, Words.Length: 0, Mark: null }) units.RemoveAt(units.Count - 1);

        return new RtfParagraphUnits(source, root, units);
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
            if (first < Count) return _units[first].Row ? null : RtfEdits.Written(_state.MoveCaretTo(_units[first].At), _root, () => _root, words + "\n");

            var end = _units[^1];
            return end.Row ? null : RtfEdits.Written(_state.MoveCaretTo(end.Ends), _root, () => _root, "\n" + words);
        }

        if (Enumerable.Range(first, last - first + 1).Any(index => _units[index].Row)) return null;

        var from = _units[first].At;

        if (words.Length == 0)
        {
            // Taken away, a paragraph goes with its end — or, the last having none, with the end of the one before it.
            var to = _units[last].Ends;
            if (_units[last].Mark is { } mark) to = mark.End;
            else if (first > 0 && _units[first - 1] is { Row: false, Mark: { } before }) from = before.Start;

            return RtfEdits.Cleared(_root, [new EditRange(from, to - from)], out _) is { } taken ? new ContentChange(taken, from) : null;
        }

        var until = _units[last].Ends;
        return RtfEdits.Written(until > from ? _state.Select(from, until - from) : _state.MoveCaretTo(from), _root, () => _root, words);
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
                // Only what is drawn is written over: a find of nothing is somewhere between the characters that are.
                if (found.Length == 0) continue;

                var start = unit.From[found.Index].Start;
                var end = unit.From[found.Index + found.Length - 1].End;
                var said = found.Result(replacement).Replace("\r\n", "\n", StringComparison.Ordinal);

                var change = said.Length > 0
                    ? RtfEdits.Written(_state.Select(start, end - start), _root, () => _root, said)
                    : RtfEdits.Cleared(_root, [new EditRange(start, end - start)], out _) is { } taken ? new ContentChange(taken, start) : null;

                // What crosses the end of a cell or a row is not written: what is left would not be a table.
                if (change is not { Writes.Count: > 0 } || (writes.Count > 0 && change.Writes[0].Start < writes[^1].End)) continue;

                writes.AddRange(change.Writes);
                count++;
            }
        }

        return count == 0 ? (null, 0) : (new ContentChange(writes, writes[0].Start), count);
    }

    /// <summary>
    /// The unit <paramref name="part"/> is: what it draws, read as <see cref="RtfDrawn"/> reads it for an edit, and where its words and its
    /// end are. A row's cells are a tab apart, and a paragraph ended inside a cell is a space in it.
    /// </summary>
    private static Unit Read(ContentPart part, bool row)
    {
        var words = new StringBuilder();
        var from = new List<(int Start, int End)>();
        (int Start, int End)? mark = null;
        int? at = null;
        var ends = part.Start;

        foreach (var piece in RtfDrawn.Within(part, part.Start, part.End))
        {
            if (Unread(piece.Part, part)) continue;

            switch (piece.Kind)
            {
                case RtfPieceKind.Mark when !row:
                    mark ??= (piece.Start, piece.End);
                    continue;

                case RtfPieceKind.Mark:
                    Add(' ', piece.Start, piece.End);
                    continue;

                case RtfPieceKind.Stop:
                    if (!piece.Part.Text.StartsWith(@"\row", StringComparison.Ordinal) && !piece.Part.Text.StartsWith(@"\nestrow", StringComparison.Ordinal))
                        Add('\t', piece.Start, piece.End);
                    continue;

                case RtfPieceKind.Letters:
                    for (var letter = 0; letter < piece.Reads.Length; letter++) Add(piece.Reads[letter], piece.Start + letter, piece.Start + letter + 1);
                    break;

                default:
                    foreach (var letter in piece.Reads) Add(letter, piece.Start, piece.End);
                    break;
            }

            at ??= piece.Start;
            ends = piece.End;
        }

        // A row's last cell ends it: nothing follows its last tab.
        while (row && words.Length > 0 && words[^1] == '\t')
        {
            words.Length--;
            from.RemoveAt(from.Count - 1);
        }

        var stands = mark?.Start ?? part.Start;
        return new Unit(row, words.ToString(), [.. from], part.Start, at ?? stands, at is null ? stands : ends, mark);

        void Add(char letter, int start, int end)
        {
            words.Append(letter);
            from.Add((start, end));
        }
    }

    /// <summary>Whether <paramref name="part"/> is in something no reader reads — a field's instruction, the document's own trivia — inside <paramref name="unit"/>.</summary>
    private static bool Unread(ContentPart part, ContentPart unit)
    {
        for (var up = part.Parent; up is not null && up != unit; up = up.Parent)
            if (up.Derived || up.Role is Roles.Silent or Roles.Trivia) return true;

        return false;
    }
}
