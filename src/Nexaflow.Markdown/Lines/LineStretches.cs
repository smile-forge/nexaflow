using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;
using System.Runtime.InteropServices;

namespace Nexaflow.Markdown.Lines;

/// <summary>
/// Content read line by line — code, text shown as typed — read into its lines (<see cref="LineShape"/>): each a piece naming no place of its own,
/// so a line is the very line wherever a change moves it, what is written on it one run standing for its characters where they are held. Lines are
/// found by the reading's own line index, so nothing of what is read is copied to read it. What a language says of them — colours, which lines
/// belong together — its stages say after.
///
/// <para>
/// Read a stretch at a time (<see cref="ContentStretch"/>): once the stretch's length is behind, it stops after the next line end that a line with
/// something on it follows, carrying nothing, since such content has nothing open where a line starts. A stretch that stops says the next carries
/// on from it (<see cref="LineKinds.CarriedOn"/>); a line, or a run of empty lines, longer than the window asks for a longer one.
/// </para>
/// <para>
/// Read again after a change (<see cref="ContentStretch.ReadBefore"/>), a stretch reads again only the lines the change reached — and the lines
/// after them it ran into — and says so (<see cref="ContentParse.Change"/>): every other line is the very line it was. Where the change moved where
/// the stretch stops otherwise than by what it wrote, or emptied it, it is read from nothing.
/// </para>
/// </summary>
public static class LineStretches
{
    /// <summary>
    /// <paramref name="stretch"/> read into lines read as <paramref name="shape"/> says, under the top <paramref name="rooted"/> makes of them, as
    /// far as it stops.
    /// </summary>
    public static ContentParse Read(ContentStretch stretch, LineShape shape, Func<ContentList<ContentNode>, ContentNode> rooted)
    {
        var (stop, needsMore) = Stop(stretch);
        if (needsMore) return ContentParse.Of(rooted([])) with { NeedsMore = true };

        var length = stop ?? stretch.Length;

        if (stretch.ReadBefore is { } before && stretch.WrittenSince is { } written
            && Again(stretch, before, written, length, stop is not null, shape) is { } again)
            return again with { Stopped = stop };

        var lines = new List<ContentNode>();
        Into(stretch.Characters, stretch.From, length, shape, lines, empty: true);
        if (stop is not null) lines.Add(ContentNode.Holding(LineKinds.CarriedOn, Roles.Derived, true));

        return ContentParse.Of(rooted(ContentList.Of<ContentNode>(CollectionsMarshal.AsSpan(lines)))) with { Stopped = stop };
    }

    /// <summary>The lines of the <paramref name="length"/> characters of <paramref name="characters"/> from <paramref name="from"/>, read as <paramref name="shape"/> says — one empty line, for none.</summary>
    public static ContentList<ContentNode> Lines(IContentCharacters characters, int from, int length, LineShape shape)
    {
        var lines = new List<ContentNode>();
        Into(characters, from, length, shape, lines, empty: true);

        return ContentList.Of<ContentNode>(CollectionsMarshal.AsSpan(lines));
    }

    /// <summary>
    /// Where <paramref name="stretch"/> stops — after the first line end past its length that a line with something on it follows — or null where it
    /// reads to the end of the reading; and whether it needs a longer window to say.
    /// </summary>
    private static (int? Stop, bool NeedsMore) Stop(ContentStretch stretch)
    {
        var (characters, from, length) = (stretch.Characters, stretch.From, stretch.Length);
        var end = stretch.SoftMaxLength < length ? Feed(characters, from, length, Math.Max(stretch.SoftMaxLength - 1, 0)) : -1;

        // A stretch stops before a line with something written on it, so the next starts where a caret stands before words, as it does in the content
        // read whole — an empty line has nothing for a caret to stand against.
        while (end >= 0 && end + 1 < length && characters[from + end + 1] is '\n' or '\r') end = Feed(characters, from, length, end + 1);

        if (end < 0 || end + 1 == length) return stretch.Ends ? (null, false) : (null, true);

        return (end + 1, false);
    }

    /// <summary>Where the first line feed at or after <paramref name="at"/> stands among the <paramref name="length"/> characters from <paramref name="from"/>, counted from there — or -1 where none does.</summary>
    private static int Feed(IContentCharacters characters, int from, int length, int at)
    {
        for (var row = characters.LineOf(from + at); ; row++)
        {
            if (row >= characters.LineOf(characters.Length)) return -1;

            var next = characters.OffsetOf(row + 1);
            if (next - from > length) return -1;
            if (next > from + at && characters[next - 1] == '\n') return next - 1 - from;
        }
    }

    /// <summary>
    /// The lines of the <paramref name="length"/> characters from <paramref name="from"/>, added to <paramref name="into"/> — one empty line, for none,
    /// where <paramref name="empty"/> says. A line ends where a line feed does, wherever else the reading's line index breaks.
    /// </summary>
    private static void Into(IContentCharacters characters, int from, int length, LineShape shape, List<ContentNode> into, bool empty)
    {
        if (length == 0)
        {
            if (empty) into.Add(shape.Read(characters, from, from));
            return;
        }

        var (end, last) = (from + length, characters.LineOf(characters.Length));

        for (var (start, row) = (from, characters.LineOf(from)); start < end;)
        {
            var stop = end;
            for (; row < last; row++)
            {
                var next = characters.OffsetOf(row + 1);
                if (next >= end) break;
                if (next > start && characters[next - 1] == '\n')
                {
                    stop = next;
                    row++;
                    break;
                }
            }

            into.Add(shape.Read(characters, start, stop));
            start = stop;
        }
    }

    /// <summary>
    /// <paramref name="stretch"/> read again from <paramref name="before"/>, what it was read as before <paramref name="written"/> wrote over it, to
    /// <paramref name="length"/> characters: the lines the change reached read again, and every line after them it ran into, the others the very
    /// lines they were — or null where it is read from nothing: where it stops otherwise than the change moved where it stopped, or is left empty.
    /// </summary>
    private static ContentParse? Again(ContentStretch stretch, ContentNode before, (int From, int To, int By) written, int length, bool stopped, LineShape shape)
    {
        var children = before.Children;
        var carried = children.Count > 0 && children[^1].Kind == LineKinds.CarriedOn;
        var count = children.Count - (carried ? 1 : 0);
        var (from, to, by) = written;

        if (carried != stopped || count == 0 || before.Width + by != length || from < 0 || to < from || to > before.Width) return null;

        var first = Holding(children, from, count);
        var last = Math.Max(first, to > from ? Holding(children, to - 1, count) : first);
        var start = Start(children, first);
        var end = Start(children, last) + children[last].Width + by;

        // A line read again ends where a line feed does: each line after it that the change ran into is read again with it.
        var characters = stretch.Characters;
        while (end > start && end < length && characters[stretch.From + end - 1] != '\n')
        {
            if (++last == count) return null;
            end += children[last].Width;
        }

        if (end < start) return null;

        var made = new List<ContentNode>();
        Into(characters, stretch.From + start, end - start, shape, made, empty: false);

        var removed = last - first + 1;
        if (count - removed + made.Count == 0) return null;

        var lines = children.Spliced(first, removed, CollectionsMarshal.AsSpan(made));
        return ContentParse.Of(before.With(lines)) with { Change = new SyntaxChange(before, [ChildChange.Spliced(first, removed, made.Count)]) };
    }

    /// <summary>Which of the first <paramref name="count"/> of <paramref name="lines"/> holds the character at <paramref name="offset"/> — the last, past them all.</summary>
    private static int Holding(ContentList<ContentNode> lines, int offset, int count) =>
        Math.Min(lines.FirstReaching<ContentFlow, ContentFlow>(flow => flow.Width > offset), count - 1);

    /// <summary>Where the line at <paramref name="index"/> of <paramref name="lines"/> starts, counted from the first.</summary>
    private static int Start(ContentList<ContentNode> lines, int index) => index == 0 ? 0 : lines.KeptBefore<ContentFlow, ContentFlow>(index).Width;
}
