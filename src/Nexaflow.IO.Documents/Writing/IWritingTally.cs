using System.Collections.Generic;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.IO.Documents.Writing;

/// <summary>
/// What a document holds, as its format's footer says it: words and lines, words and paragraphs, whatever the format counts. Kept in step with
/// the document as it is written, so a keystroke costs what it touched where the format can say that much.
/// </summary>
public interface IWritingTally
{
    /// <summary>Counts <paramref name="document"/> afresh: what was read, or loaded whole.</summary>
    void Count(ContentDocument document);

    /// <summary>The tally carried through <paramref name="change"/> — counted afresh where nothing cheaper says it.</summary>
    void Carry(ContentSourceChange change) => this.Count(change.After.Document);

    /// <summary>The footer's items as they now stand, left to right, for a file of <paramref name="bytes"/> bytes.</summary>
    IReadOnlyList<WritingStatusItem> Status(long bytes);

    /// <summary>
    /// Whether what it counts is only worth counting once a run of changes has settled — a format whose counts are read from the whole
    /// document, not carried through a change — so the page asks for the footer then rather than after every key.
    /// </summary>
    bool CountsWhenSettled => false;
}

/// <summary>One item of a document's footer: what it says, already in the reader's language, and what it says on hover.</summary>
public sealed record WritingStatusItem(string Text, string? Tip = null);
