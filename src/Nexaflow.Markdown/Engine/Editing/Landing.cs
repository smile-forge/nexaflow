using System;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Engine.Editing;

/// <summary>Where an edit landed: state, layout, and which place the caret sits at.</summary>
/// <param name="State">Source, caret, selection, and the stretch shown as its own characters.</param>
/// <param name="Laid">What the builder made of it — the tree every question about the picture is asked of.</param>
/// <param name="At">The caret's place, or -1 where it is standing at none of them.</param>
public readonly record struct Landing(EditState State, Laid Laid, CaretPlace? At)
{
    /// <summary>True when the caret sits inside whatever ends at its offset, not stepped out past it — a 3 typed just inside the exponent of <c>x^2</c> makes it twenty-three; one mark to the right, it doesn't.</summary>
    public bool Innermost => At is not { } place || place == Laid.Root.CaretPlaceAt(State.Caret);

    /// <summary>
    /// The language the whole content is written in, where it is written in one rather than being a document — the one an edit is told to
    /// where nothing laid names a part for it to land in, as in a formula with nothing written yet. Null for a document.
    /// </summary>
    public ContentLanguage? WrittenIn { get; init; }

    /// <summary>
    /// What the stages of the reading whose root an edit reaches keep of their own work — asked of that root, since an edit may land in
    /// content read inside the document by a reading of its own. Null where nothing keeps any.
    /// </summary>
    public Func<ContentNode, StageMemory?>? Memories { get; init; }

    /// <summary>
    /// The whole document as one tree, for an edit reaching past the stretch of a long document its landing read — read only when asked, from the
    /// reading of the document kept whole (<see cref="SourceParser.WholeTree"/>). Null where nothing is handed over.
    /// </summary>
    public Lazy<ContentPart>? Whole { get; init; }
}
