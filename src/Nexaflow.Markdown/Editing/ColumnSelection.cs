using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// A block picked out by column rather than by line: the same columns of every line laid from one to another, as a text editor picks out with
/// Alt and a drag — one stretch a line, carried as what is picked out (<see cref="EditState.Selected"/>) so every edit knows to write on each
/// of them. A line too short to reach the columns has a stretch of nothing at its end, and says how many spaces would fill it out to them.
///
/// <para>
/// <strong>Picked out on the page.</strong> Lines are the lines laid, and a column is as wide as a space is set — so a block picks out what
/// stands in a column on the page however each line's indent was written. Whatever shows the content works that out once, from what it laid
/// (<see cref="Rows"/>, <see cref="Pads"/>), so writing over a block, and the block it leaves, are worked out from the block alone — nothing
/// of the source is read again.
/// </para>
/// </summary>
public sealed class ColumnRanges : ReadOnlyCollection<EditRange>
{
    /// <param name="ranges">What is picked out on each line of the block, in order down the page.</param>
    /// <param name="rows">Where each of those lines starts and ends, before its line end.</param>
    /// <param name="pads">How many spaces fill out each line too short to reach the block — nought for one that reaches it.</param>
    /// <param name="anchor">Where the block was begun: the laid line, and the column on it.</param>
    /// <param name="caret">Where the block was stretched to.</param>
    /// <param name="tabWidth">How many columns apart tab stops stand, which what is written over the block is counted by.</param>
    public ColumnRanges(IList<EditRange> ranges, IReadOnlyList<(int Start, int End)> rows, IReadOnlyList<int> pads,
                        (int Row, int Column) anchor, (int Row, int Column) caret, int tabWidth) : base(ranges)
    {
        this.Rows = rows;
        this.Pads = pads;
        this.Anchor = anchor;
        this.Caret = caret;
        this.TabWidth = tabWidth;
    }

    /// <summary>Where each line of the block starts and ends, before its line end, in order down the page.</summary>
    public IReadOnlyList<(int Start, int End)> Rows { get; }

    /// <summary>How many spaces fill out each line of the block too short to reach it — nought for one that reaches it.</summary>
    public IReadOnlyList<int> Pads { get; }

    /// <summary>Where the block was begun: the laid line, and the column on it.</summary>
    public (int Row, int Column) Anchor { get; }

    /// <summary>Where the block was stretched to: the laid line, and the column on it.</summary>
    public (int Row, int Column) Caret { get; }

    /// <summary>How many columns apart tab stops stand, which what is written over the block is counted by.</summary>
    public int TabWidth { get; }

    /// <summary>The first laid line of the block.</summary>
    public int FirstRow => Math.Min(this.Anchor.Row, this.Caret.Row);

    /// <summary>The column the block starts at.</summary>
    public int Low => Math.Min(this.Anchor.Column, this.Caret.Column);

    /// <summary>The column the block ends at.</summary>
    public int High => Math.Max(this.Anchor.Column, this.Caret.Column);

    /// <summary>Where the caret stands in the block: on the line it was stretched to, at the column it was stretched to.</summary>
    public int CaretOffset
    {
        get
        {
            var range = this[Math.Clamp(this.Caret.Row - this.FirstRow, 0, this.Count - 1)];
            return this.Caret.Column == this.Low ? range.Start : range.End;
        }
    }
}

/// <summary>
/// Writing over and taking out a block of columns (<see cref="ColumnRanges"/>): what typing, Backspace, Delete and pasting do to one — every
/// line of it at once, as one change to take back — and the block each leaves, worked out from the block and what was written.
/// </summary>
public static class ColumnSelection
{
    /// <summary>
    /// What writing <paramref name="text"/> over <paramref name="block"/> comes to: the text on every line of it in place of what was picked
    /// out there — a line of a pasted text on each line, where it has as many lines as the block — a line too short to reach the block
    /// filled out with spaces only where it is written to; and after it, a block of no width standing after what was written, so typing goes
    /// on writing on every line.
    /// </summary>
    public static (ContentChange Change, ColumnRanges Block) Written(EditState state, ColumnRanges block, string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var each = lines.Length > 1 && lines.Length == block.Count ? lines : null;
        var writes = new List<ContentWrite>(block.Count);
        var (ranges, rows, pads) = (new List<EditRange>(block.Count), new List<(int, int)>(block.Count), new List<int>(block.Count));
        var shift = 0;

        for (var row = 0; row < block.Count; row++)
        {
            var range = block[row];
            var written = each?[row] ?? text;
            var (start, end) = block.Rows[row];

            // A line ending before the block is filled out to it, and only because something is written there.
            var pad = range.Length == 0 && range.Start == end && block.Pads[row] > 0 && written.Length > 0 ? new string(' ', block.Pads[row]) : string.Empty;
            var put = pad + written;

            writes.Add(new ContentWrite(range.Start, range.Length, put));
            ranges.Add(new EditRange(range.Start + shift + put.Length, 0));
            rows.Add((start + shift, end + shift + put.Length - range.Length));
            pads.Add(written.Length > 0 ? 0 : block.Pads[row]);
            shift += put.Length - range.Length;
        }

        var column = block.Low + Widest(each ?? [text], block.TabWidth);
        var after = new ColumnRanges(ranges, rows, pads, (block.Anchor.Row, column), (block.Caret.Row, column), block.TabWidth);

        return (new ContentChange(writes, after.CaretOffset), after);
    }

    /// <summary>
    /// What Backspace, or Delete where <paramref name="forward"/> says, does to <paramref name="block"/>: takes out what is picked out on every
    /// line of it — or, from a block of no width, the character before it, or after it, on every line that reaches it and has one there.
    /// </summary>
    public static (ContentChange Change, ColumnRanges Block)? Erased(EditState state, ColumnRanges block, bool forward)
    {
        if (block.High > block.Low) return Written(state, block, string.Empty);

        var writes = new List<ContentWrite>(block.Count);
        var (ranges, rows, pads) = (new List<EditRange>(block.Count), new List<(int, int)>(block.Count), new List<int>(block.Count));
        var shift = 0;

        for (var row = 0; row < block.Count; row++)
        {
            var range = block[row];
            var (start, end) = block.Rows[row];
            var reaches = block.Pads[row] == 0;

            // Only a line reaching the block has a character at its edge to take.
            var taken = reaches && (forward ? range.Start < end : range.Start > start);
            if (taken) writes.Add(new ContentWrite(forward ? range.Start : range.Start - 1, 1, string.Empty));

            ranges.Add(new EditRange(range.Start + shift - (taken && !forward ? 1 : 0), 0));
            rows.Add((start + shift, end + shift - (taken ? 1 : 0)));
            pads.Add(forward || reaches ? block.Pads[row] : Math.Max(0, block.Pads[row] - 1));
            shift -= taken ? 1 : 0;
        }

        if (writes.Count == 0) return null;

        var column = forward ? block.Low : Math.Max(0, block.Low - 1);
        var after = new ColumnRanges(ranges, rows, pads, (block.Anchor.Row, column), (block.Caret.Row, column), block.TabWidth);

        return (new ContentChange(writes, after.CaretOffset), after);
    }

    /// <summary>What <paramref name="block"/> picks out, a line of it a line, as the document ends its lines.</summary>
    public static string Text(ContentDocument document, ColumnRanges block) =>
        string.Join(document.LineEnding, block.Select(range => document.Slice(range.Start, range.Length)));

    /// <summary>How far a tab at <paramref name="column"/> reaches: to the next stop.</summary>
    private static int Stop(int column, int tabWidth) => Math.Max(1, tabWidth) - (column % Math.Max(1, tabWidth));

    /// <summary>The widest of <paramref name="texts"/> as a block counts columns.</summary>
    private static int Widest(IEnumerable<string> texts, int tabWidth)
    {
        var widest = 0;

        foreach (var text in texts)
        {
            var column = 0;
            foreach (var character in text) column += character == '\t' ? Stop(column, tabWidth) : 1;
            widest = Math.Max(widest, column);
        }

        return widest;
    }
}
