using System;
using System.Collections.Generic;
using System.Linq;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Markdown.Engine.Languages;

/// <summary>
/// What Enter and Tab mean in content written line by line — code, plain text — as they mean in a text editor: a line broken carries on
/// at the indent of the line it was broken from; Tab writes a tab at the caret, or over lines picked out indents each of them, leaving
/// them picked out so it can be pressed again; and Shift+Tab takes a level of indent — a tab, or as many as four spaces — off each line
/// it covers.
/// </summary>
internal sealed class LineIndenting : IOnEdit
{
    /// <summary>The one there need ever be: it holds nothing.</summary>
    public static LineIndenting Instance { get; } = new();

    /// <summary>How many spaces make a level of indent, for a line indented with spaces rather than a tab.</summary>
    private const int SpacesPerLevel = 4;

    public ContentChange? Edit(ContentEdit edit) => edit.Kind switch
    {
        EditKind.Settling when edit.Text == "\n" => Broken(edit),
        EditKind.Tabbing => Lines(edit) is { Count: > 1 } lines ? Indented(edit.State, lines) : ContentChange.Typed(edit.State, "\t"),
        EditKind.TabbingBack => Outdented(edit, Lines(edit)),
        _ => null,
    };

    /// <summary>A line break at the caret — over what is picked out — and after it the indent of the line it was broken from, read from the tree.</summary>
    private static ContentChange Broken(ContentEdit edit)
    {
        var (state, root) = (edit.State, edit.Root);
        var from = state.HasSelection ? state.Selection.Min(range => range.Start) : state.Caret;
        if (from < root.Start || from > root.End) return ContentChange.Typed(state, "\n");

        var start = root.PrintedLineAround(from).Start;
        var before = root.PrintedBetween(start, from);

        return ContentChange.Typed(state, "\n" + before[..(before.Length - before.TrimStart(' ', '\t').Length)]);
    }

    /// <summary>
    /// Where each line the caret, or what is picked out, covers starts — a stretch picked out to the start of a line not covering that
    /// line, which is what picking out whole lines leaves — read from the tree, a line at a time.
    /// </summary>
    private static List<int> Lines(ContentEdit edit)
    {
        var (state, root) = (edit.State, edit.Root);
        var (low, high) = state.HasSelection
            ? (state.Selection.Min(range => range.Start), state.Selection.Max(range => range.End))
            : (state.Caret, state.Caret);

        if (low < root.Start || high > root.End) return [];

        var lines = new List<int>();
        for (var start = root.PrintedLineAround(low).Start; ;)
        {
            lines.Add(start);

            var end = root.PrintedLineAround(start).End;
            var next = end + (root.PrintedCharAt(end) == '\r' && root.PrintedCharAt(end + 1) == '\n' ? 2 : end < root.End ? 1 : 0);
            if (next == end || next >= high) return lines;

            start = next;
        }
    }

    /// <summary>A tab at the start of each of <paramref name="lines"/>.</summary>
    private static ContentChange Indented(EditState state, List<int> lines) =>
        Shifted(state, [.. lines.Select(start => new ContentWrite(start, 0, "\t"))]);

    /// <summary>A level of indent off the start of each of <paramref name="lines"/> that has one: a tab, or as many as four spaces.</summary>
    private static ContentChange Outdented(ContentEdit edit, List<int> lines)
    {
        var (state, root) = (edit.State, edit.Root);
        var writes = new List<ContentWrite>();

        foreach (var start in lines)
        {
            var taken = 0;
            if (root.PrintedCharAt(start) == '\t') taken = 1;
            else while (taken < SpacesPerLevel && root.PrintedCharAt(start + taken) == ' ') taken++;

            if (taken > 0) writes.Add(new ContentWrite(start, taken, string.Empty));
        }

        // Nothing to take off is still the key taken: Shift+Tab in code is about its indent, not about moving on from it.
        return writes.Count == 0 ? ContentChange.Stay(state) : Shifted(state, writes);
    }

    /// <summary>
    /// <paramref name="writes"/>, in order down the document, with the caret and what is picked out carried through them — a stretch picked
    /// out from where a tab is written taking the tab in, so lines indented stay picked out whole.
    /// </summary>
    private static ContentChange Shifted(EditState state, IReadOnlyList<ContentWrite> writes)
    {
        int Moved(int offset, bool before)
        {
            var moved = offset;

            foreach (var write in writes)
            {
                if (write.Start > offset || (write.Start == offset && write.Length == 0 && before)) break;

                moved += write.Text.Length - Math.Min(write.Length, offset - write.Start);
            }

            return moved;
        }

        var picked = state.HasSelection
            ? state.Selection.Select(range =>
            {
                var start = Moved(range.Start, before: true);
                return new EditRange(start, Math.Max(0, Moved(range.End, before: false) - start));
            }).ToList()
            : null;

        return new ContentChange(writes, Moved(state.Caret, before: false)) { PicksOut = picked };
    }
}
