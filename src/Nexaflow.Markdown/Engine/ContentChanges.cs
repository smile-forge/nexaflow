using System;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine;

/// <summary>What about content as it is shown changed — said to whatever shows it (<see cref="ContentEngine.Changed"/>).</summary>
[Flags]
public enum ContentChanged
{
    None = 0,

    /// <summary>Something drawn over the content is different — the corner, what is picked out, the caret — and is painted again; nothing was laid.</summary>
    Drawn = 1 << 0,

    /// <summary>The reader wrote or moved something, so the caret is held in sight rather than blinked out mid-keystroke.</summary>
    Typed = 1 << 1,

    /// <summary>The content was laid out again: it is measured, and what stands beside it told.</summary>
    Laid = 1 << 2,

    /// <summary>The caret moved.</summary>
    Caret = 1 << 3,

    /// <summary>The content took the caret or let it go.</summary>
    CaretTaken = 1 << 4,

    /// <summary>The marks laid over the content changed.</summary>
    Marks = 1 << 5,

    /// <summary>The view moved, or was sized again.</summary>
    View = 1 << 6,

    /// <summary>A heading came, went, or now says or answers to something else.</summary>
    Outline = 1 << 7,

    /// <summary>A slower reading of what is shown landed, and what it was asked for by is laid with it.</summary>
    Reread = 1 << 8,

    /// <summary>The reader was taken to a place — what holds content shown whole is about to bring it onto its screen.</summary>
    Revealed = 1 << 9,

    /// <summary>A stretch of content shown whole is to be brought onto the screen of whatever holds it: <see cref="ContentChanges.Bring"/>.</summary>
    Bring = 1 << 10,

    /// <summary>A line of the document is to be brought onto the page: <see cref="ContentChanges.Line"/>.</summary>
    Line = 1 << 11,

    /// <summary>What is laid of a long document moved under the view, by <see cref="ContentChanges.Shift"/>.</summary>
    Shifted = 1 << 12,

    /// <summary>What the pointer over the content shows is different — its shape, or what the piece under it says: <see cref="ContentChanges.Pointer"/>.</summary>
    Pointer = 1 << 13,
}

/// <summary>What the pointer over content shows: its shape, and what the piece under it says while it rests there — null where it says nothing.</summary>
public readonly record struct ContentPointer(PointerShape Shape, string? Tip);

/// <summary>
/// One telling of what changed about content as it is shown — <see cref="What"/>, and what goes with the parts that carry something. Always
/// told on the thread the engine was made on.
/// </summary>
public readonly record struct ContentChanges(ContentChanged What)
{
    /// <summary>
    /// With <see cref="ContentChanged.Bring"/>: the stretch, in the content's own units, to bring onto the screen. With
    /// <see cref="ContentChanged.Revealed"/>: where the reader was taken.
    /// </summary>
    public LayoutRect Bring { get; init; }

    /// <summary>With <see cref="ContentChanged.Line"/>: the line, counting from nought, and where on the page it is to stand.</summary>
    public (int Line, ShownPlace Place) Line { get; init; }

    /// <summary>With <see cref="ContentChanged.Shifted"/>: how far what is laid moved down under the view, in the content's own units.</summary>
    public double Shift { get; init; }

    /// <summary>With <see cref="ContentChanged.Pointer"/>: what the pointer over the content shows now.</summary>
    public ContentPointer Pointer { get; init; }

    /// <summary>Whether any of <paramref name="parts"/> changed.</summary>
    public bool Has(ContentChanged parts) => (What & parts) != 0;
}
