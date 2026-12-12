using System.Text;
using System.Text.RegularExpressions;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Engine.Odt;

/// <summary>
/// An OpenDocument as the paragraphs its text draws, for the assistant: each paragraph's words on a line of their own — a line broken in one
/// read as <see cref="OdtSpelling.LineBreak"/> — a table's cells each a paragraph of their own, in order.
/// <para>
/// <strong>Written as a reader writes it.</strong> An edit is what a reader's would be, picking the words out and typing over them
/// (<see cref="OdtEdits"/>): the words go in set as the first of those they replace, each line of them a paragraph going on set as the one it
/// was written in, every tag and style round them left as it was. What would join a table's cells is refused.
/// </para>
/// </summary>
public sealed class OdtParagraphUnits : IDocumentUnits
{
    /// <summary>One paragraph: its words, each character with the stretch of source it stands for; where it starts; where its words begin and end.</summary>
    private sealed record Unit(string Words, (int Start, int End)[] From, int Start, int At, int Ends);

    private readonly EditState _state;
    private readonly ContentPart _root;
    private readonly List<Unit> _units;
    private string? _text;

    private OdtParagraphUnits(string source, ContentPart root, List<Unit> units)
    {
        _state = new EditState(source, 0);
        _root = root;
        _units = units;
    }

    /// <summary>The paragraphs of <paramref name="source"/>'s text.</summary>
    public static OdtParagraphUnits Of(string source)
    {
        var root = ContentPart.Of(OdtParser.Worked(source));
        var units = new List<Unit>();

        foreach (var paragraph in Paragraphs(root)) units.Add(Read(root, paragraph));

        return new OdtParagraphUnits(source, root, units);
    }

    /// <summary>The paragraphs of the document's text — <c>office:text</c> — in order, a note's, a frame's and a comment's left out.</summary>
    private static IEnumerable<ContentPart> Paragraphs(ContentPart holder)
    {
        foreach (var child in holder.Children)
        {
            if (child.Derived || child.Node is not OdtElementNode element) continue;

            if (element.Is(OdtNames.Text.P) || element.Is(OdtNames.Text.H)) yield return child;
            else if (element.Is(OdtNames.Text.Note) || element.Is(Office.Annotation) || Shaped(element.Name) || element.Is(OdtNames.Text.TrackedChanges)) continue;
            else if (element.Is(Office.DocumentStyles) || element.Is(Office.Styles) || element.Is(Office.AutomaticStyles) || element.Is(Office.MasterStyles)) continue;
            else foreach (var inner in Paragraphs(child)) yield return inner;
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
            if (first < Count) return Made(OdtEdits.Written(_state.MoveCaretTo(_units[first].At), _root, words + "\n"));

            return Made(OdtEdits.Written(_state.MoveCaretTo(_units[^1].Ends), _root, "\n" + words));
        }

        if (words.Length == 0)
        {
            // Taken away, paragraphs go with the end before them — the first of the document's with the end after the last taken.
            var (from, to) = first > 0 ? (_units[first - 1].Ends, _units[last].Ends) : last + 1 < Count ? (_units[first].At, _units[last + 1].At) : (_units[first].At, _units[last].Ends);

            return OdtEdits.Cleared(_root, [new EditRange(from, to - from)], out _) is { } taken ? new ContentChange(taken, from) : null;
        }

        var start = _units[first].At;
        var until = _units[last].Ends;

        return Made(OdtEdits.Written(until > start ? _state.Select(start, until - start) : _state.MoveCaretTo(start), _root, words));
    }

    /// <summary>A change that writes something, or null for one that writes nothing — refused.</summary>
    private static ContentChange? Made(ContentChange change) => change.Writes.Count > 0 ? change : null;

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
                    ? Made(OdtEdits.Written(_state.Select(start, end - start), _root, said))
                    : OdtEdits.Cleared(_root, [new EditRange(start, end - start)], out _) is { } taken ? new ContentChange(taken, start) : null;

                if (change is not { Writes.Count: > 0 } || (writes.Count > 0 && change.Writes.Min(write => write.Start) < writes.Max(write => write.End))) continue;

                writes.AddRange(change.Writes);
                count++;
            }
        }

        return count == 0 ? (null, 0) : (new ContentChange([.. writes.OrderBy(write => write.Start)], writes.Min(write => write.Start)), count);
    }

    /// <summary>A paragraph as a unit: what it draws, read as an edit reads it, and where its words begin and end.</summary>
    private static Unit Read(ContentPart root, ContentPart paragraph)
    {
        var words = new StringBuilder();
        var from = new List<(int Start, int End)>();
        int? at = null;
        var ends = OdtDrawn.Tags(paragraph).Open?.End ?? paragraph.Start;

        foreach (var piece in OdtDrawn.Within(root, paragraph.Start, paragraph.End))
        {
            if (piece.Kind is OdtPieceKind.Mark or OdtPieceKind.Stop || !Inside(piece.Part, paragraph)) continue;

            if (piece.Kind == OdtPieceKind.Letters)
                for (var letter = 0; letter < piece.Reads.Length; letter++) Add(piece.Reads[letter], piece.Start + letter, piece.Start + letter + 1);
            else
                foreach (var letter in piece.Reads) Add(letter, piece.Start, piece.End);

            at ??= piece.Start;
            ends = piece.End;
        }

        return new Unit(words.ToString(), [.. from], paragraph.Start, at ?? ends, ends);

        void Add(char letter, int start, int end)
        {
            words.Append(letter);
            from.Add((start, end));
        }
    }

    /// <summary>Whether <paramref name="part"/> is drawn in <paramref name="paragraph"/>'s own words — not in a note or a frame it holds.</summary>
    private static bool Inside(ContentPart part, ContentPart paragraph)
    {
        for (var up = part.Parent; up is not null; up = up.Parent)
        {
            if (up == paragraph) return true;
            if (up.Node is OdtElementNode element && (element.Is(OdtNames.Text.Note) || element.Is(Office.Annotation) || Shaped(element.Name))) return false;
        }

        return false;
    }
}
