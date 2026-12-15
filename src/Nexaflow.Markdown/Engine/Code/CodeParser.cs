using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Code;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Lines;
using Nexaflow.Syntax;
using System;
using System.Buffers;
using System.Collections.Generic;

namespace Nexaflow.Markdown.Engine.Code;

/// <summary>
/// Code, read: its lines (<see cref="LineStretches"/>), each holding what is written on it as written — and then coloured, each line cut into what its
/// reading's grammar calls each stretch of it (<see cref="Coloured(ReadOnlySpan{ContentNode}, int, IReadOnlyList{HighlightSpan}, Func{int, bool}?)"/>),
/// each a piece whose kind is what the grammar called it, so a keyword is a keyword in the tree and not a colour, and the builder colours by kind
/// knowing nothing about tree-sitter.
///
/// <para>
/// The grammar's spans may overlap and the last one wins, which is what a grammar means by a pattern later in its query being
/// more specific. So they are flattened a character at a time and the runs that agree are joined back up — a token is one piece,
/// as a run of words is.
/// </para>
/// </summary>
public static class CodeParser
{
    /// <summary>What a line of code is read as: a line holding what is written on it as written, until a stage colours it.</summary>
    public static readonly LineShape Shape = new(CodeKinds.Line, Kinds.Verbatim);

    /// <summary>Code, read as written: its lines, which a stage colours from its reading's syntax (<see cref="Stages.CodeHighlights"/>).</summary>
    /// <param name="language">The grammar the code is read against, or nothing for code in a language no grammar reads.</param>
    public static ContentNode Parse(string? source, string language)
    {
        var text = ContentDocument.Of(source ?? string.Empty);
        return new BlockNode(language, LineStretches.Lines(text, 0, text.Length, Shape), CodeKinds.Code, offset: 0);
    }

    /// <summary>A parse reading code a stretch at a time, as everything read line by line is, and again from the lines a change reached (<see cref="LineStretches"/>).</summary>
    /// <param name="language">The grammar the code is read against, or nothing for code in a language no grammar reads.</param>
    public static Func<ContentStretch, ContentParse> Windowed(string language) =>
        stretch => LineStretches.Read(stretch, Shape, lines => new BlockNode(language, lines, CodeKinds.Code, offset: 0));

    /// <summary><paramref name="tree"/>, code read into lines, with each line coloured by the parts of <paramref name="spans"/> — in the tree's own offsets — reaching into it.</summary>
    internal static ContentNode Coloured(ContentNode tree, IReadOnlyList<HighlightSpan> spans)
    {
        var count = LineGroups.Lines(tree.Children);
        var lines = new ContentNode[count];
        for (var at = 0; at < count; at++) lines[at] = tree.Children[at];

        var coloured = Coloured(lines, 0, spans);
        var parts = new ContentNode[tree.Children.Count];
        coloured.CopyTo(parts, 0);
        for (var at = count; at < parts.Length; at++) parts[at] = tree.Children[at];

        return tree.With(new ContentList<ContentNode>(parts));
    }

    /// <summary>
    /// <paramref name="lines"/>, standing one after another from <paramref name="start"/>, each <paramref name="recolour"/> picks — every one, where it
    /// picks none — coloured by the parts of <paramref name="spans"/> reaching into it, in their order, and every other as it stands. A line coloured
    /// as it is cut already is the very line it was. What each line is coloured as is counted into one array lent for the colouring.
    /// </summary>
    internal static ContentNode[] Coloured(ReadOnlySpan<ContentNode> lines, int start, IReadOnlyList<HighlightSpan> spans, Func<int, bool>? recolour = null)
    {
        var count = lines.Length;
        var starts = ArrayPool<int>.Shared.Rent(count + 1);
        var begins = ArrayPool<int>.Shared.Rent(count + 1);
        var filled = ArrayPool<int>.Shared.Rent(count + 1);

        try
        {
            starts[0] = start;
            for (var line = 0; line < count; line++) starts[line + 1] = starts[line] + lines[line].Width;

            Array.Clear(begins, 0, count + 1);
            var picked = new bool[count];
            for (var line = 0; line < count; line++) picked[line] = recolour?.Invoke(line) ?? true;

            // How many parts of the spans reach each line coloured again, then where each line's run of them begins in the one array they are put into.
            foreach (var span in spans)
                for (var line = Reaching(starts, count, span); line >= 0 && line < count && starts[line] < span.Start + span.Length; line++)
                    if (picked[line] && Cut(starts, line, span) is not null) begins[line + 1]++;

            for (var line = 0; line < count; line++) begins[line + 1] += begins[line];

            var colours = ArrayPool<HighlightSpan>.Shared.Rent(Math.Max(begins[count], 1));
            Array.Copy(begins, filled, count + 1);

            try
            {
                foreach (var span in spans)
                    for (var line = Reaching(starts, count, span); line >= 0 && line < count && starts[line] < span.Start + span.Length; line++)
                        if (picked[line] && Cut(starts, line, span) is { } cut) colours[filled[line]++] = new HighlightSpan(cut.From, cut.Length, span.Capture);

                var made = new ContentNode[count];
                for (var line = 0; line < count; line++)
                    made[line] = picked[line] ? Line(lines[line].Print(), colours.AsSpan(begins[line], begins[line + 1] - begins[line]), lines[line]) : lines[line];

                return made;
            }
            finally
            {
                ArrayPool<HighlightSpan>.Shared.Return(colours);
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(starts);
            ArrayPool<int>.Shared.Return(begins);
            ArrayPool<int>.Shared.Return(filled);
        }
    }

    /// <summary>
    /// A line saying <paramref name="text"/> — what is written on it and its line end — cut into what <paramref name="colours"/>, counted from its
    /// start, call its characters, the last over a character winning and the runs that agree joined back up, and its line end a piece of its own;
    /// <paramref name="same"/> where it is cut so already. A line names no place of its own, so it is the line wherever it stands.
    /// </summary>
    internal static ContentNode Line(string text, ReadOnlySpan<HighlightSpan> colours, ContentNode? same = null)
    {
        var end = text.Length;
        var written = end > 0 && text[end - 1] == '\n' ? end - 1 > 0 && text[end - 2] == '\r' ? end - 2 : end - 1 : end;
        var called = ArrayPool<string?>.Shared.Rent(Math.Max(written, 1));

        try
        {
            Array.Clear(called, 0, written);
            foreach (var span in colours)
                for (var place = Math.Max(span.Start, 0); place < Math.Min(span.Start + span.Length, written); place++) called[place] = span.Capture;

            if (same is not null && CutAs(same, called, written)) return same;

            var parts = new List<ContentNode>();
            for (var (from, place) = (0, 1); place <= written; place++)
                if (place == written || called[place] != called[from])
                {
                    // What the grammar had no name for is held as written, which is what it looks like: text.
                    parts.Add(ContentNode.Leaf(called[from] ?? Kinds.Verbatim, text[from..place], offset: from));
                    from = place;
                }

            if (end > written) parts.Add(ContentNode.Leaf(LineKinds.LineEnd, text[written..end], Roles.Separator, offset: written));

            return ContentNode.OriginBranch(CodeKinds.Line, ContentList.Of<ContentNode>(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(parts)));
        }
        finally
        {
            ArrayPool<string?>.Shared.Return(called);
        }
    }

    /// <summary>Whether <paramref name="line"/>'s pieces before its line end are the runs <paramref name="called"/> says, its first <paramref name="written"/> characters: each called what its run is, as long.</summary>
    private static bool CutAs(ContentNode line, string?[] called, int written)
    {
        var pieces = line.Children;
        var (piece, from) = (0, 0);

        for (var place = 1; place <= written; place++)
        {
            if (place < written && called[place] == called[from]) continue;

            if (piece >= pieces.Count || pieces[piece].Kind != (called[from] ?? Kinds.Verbatim) || pieces[piece].Width != place - from) return false;

            piece++;
            from = place;
        }

        return piece == pieces.Count || piece == pieces.Count - 1 && pieces[piece].Kind == LineKinds.LineEnd;
    }

    /// <summary>The first of the lines starting at <paramref name="starts"/> that <paramref name="span"/> reaches into, or -1 where it reaches none.</summary>
    private static int Reaching(int[] starts, int count, HighlightSpan span)
    {
        if (span.Length <= 0 || span.Start >= starts[count] || span.Start + span.Length <= starts[0]) return -1;

        var (low, high) = (0, count - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (starts[middle] <= span.Start) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    /// <summary>The part of <paramref name="span"/> on the line at <paramref name="line"/> of the lines starting at <paramref name="starts"/>, counted from that line's start — or null where it holds none.</summary>
    private static (int From, int Length)? Cut(int[] starts, int line, HighlightSpan span)
    {
        var (from, to) = (Math.Max(span.Start, starts[line]), Math.Min(span.Start + span.Length, starts[line + 1]));
        return to > from ? (from - starts[line], to - from) : null;
    }
}
