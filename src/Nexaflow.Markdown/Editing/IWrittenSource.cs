using System;
using System.Collections.Generic;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// What is written, asked of the parser holding it — the only thing that reads its source. What shows a document, steps through it, copies from
/// it or marks it asks this rather than the characters: how long it is, its lines, a stretch of it, where a word ends. A parser answers as its
/// source reads, and a language whose source is not what a reader reads can answer as the reader reads it instead.
/// </summary>
public interface IWrittenSource
{
    /// <summary>How long what is written is: the bound a caret, a pick or a write stands within.</summary>
    int LengthWritten { get; }

    /// <summary>How many lines are written: one more than the line breaks, so nothing written is one line.</summary>
    int LinesWritten { get; }

    /// <summary>The line, counting from nought, holding <paramref name="offset"/>.</summary>
    int LineOfWritten(int offset);

    /// <summary>Where line <paramref name="line"/>, counting from nought, starts.</summary>
    int LineWrittenAt(int line);

    /// <summary>Where the line holding <paramref name="offset"/> starts, and where it ends before its line ending.</summary>
    (int Start, int End) LineAroundWritten(int offset);

    /// <summary>What is written from <paramref name="start"/> for <paramref name="length"/> — what a copy, or something picked out, carries.</summary>
    string WrittenBetween(int start, int length);

    /// <summary>All that is written — what a copy of everything carries.</summary>
    string AllWritten();

    /// <summary>What a block of columns picks out, a line of it a line, as what is written ends its lines.</summary>
    string ColumnsWritten(ColumnRanges block);

    /// <summary>
    /// Where the word or run of punctuation <paramref name="at"/> stands in ends, with the space after it, going forward — or where the one before
    /// it starts, going back (<see cref="ContentWordEdges"/>).
    /// </summary>
    int WordEdgeWritten(int at, bool forward);

    /// <summary>
    /// What is written as it now stands, to be named back later (<see cref="ChangeWrittenSince"/>, <see cref="FoundAgain"/>,
    /// <see cref="CarriedSince"/>) — nothing to read, only to hold and hand back.
    /// </summary>
    object VersionWritten { get; }

    /// <summary>Every place <paramref name="occurrences"/> finds in all that is written, read as one, in order.</summary>
    IReadOnlyList<(int Start, int Length)> FoundWritten(Func<string, IReadOnlyList<(int Index, int Length)>> occurrences);

    /// <summary>Every place <paramref name="occurrences"/> finds, a line at a time — nothing found across a line break — in order.</summary>
    List<(int Start, int Length)> FoundOnLines(Func<string, IReadOnlyList<(int Index, int Length)>> occurrences);

    /// <summary>
    /// What was <paramref name="found"/> a line at a time in <paramref name="version"/>, found again as it now stands: the lines written in since
    /// searched again, every other place carried to where it now stands — or all of it searched again, where nothing says how the two differ.
    /// </summary>
    List<(int Start, int Length)> FoundAgain(object version, IReadOnlyList<(int Start, int Length)> found,
                                             Func<string, IReadOnlyList<(int Index, int Length)>> occurrences);

    /// <summary>What changed what was written as <paramref name="version"/> into what is written now, or null where nothing says.</summary>
    ContentChange? ChangeWrittenSince(object version);

    /// <summary>
    /// Where <paramref name="offset"/> in <paramref name="version"/> now stands — a write over it narrowed first to what it really changed, so what
    /// is written over whole, as one write, keeps a place where its text is the same; it stays where it was where nothing says how the two differ.
    /// </summary>
    int CarriedSince(object version, int offset);
}
