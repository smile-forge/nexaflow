namespace Nexaflow.Markdown.Editing;

/// <summary>Where the caret and what is picked out stand once a page's own write is written (<see cref="EditedDocument"/>).</summary>
public enum PickedAfter
{
    /// <summary>Carried through the change, as everything else in the document is: what is written before them moves them along.</summary>
    Carried,

    /// <summary>Kept where they stood — as far as the document still reaches — whatever the change wrote round them.</summary>
    Kept,

    /// <summary>The caret at the start, nothing picked out: the document read afresh by whoever is reading it.</summary>
    Cleared,
}
