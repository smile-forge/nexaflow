namespace Nexaflow.Markdown.Editing;

/// <summary>
/// An edit whose meaning is the content's to say — what a palette key, a paste or a host writing a change comes to where the caret is —
/// asked of a view of the document (<see cref="ContentEditor.Make"/>). Whatever shows the view makes it as the language there says it is
/// made, as it makes a key; with nothing showing it, it is made as it plainly reads (<see cref="Plainly"/>).
/// </summary>
public abstract record ContentEditing
{
    private protected ContentEditing() { }

    /// <summary>What the edit plainly comes to from <paramref name="state"/>, with no language to say otherwise — and whether it writes.</summary>
    internal abstract (EditState Next, bool Written) Plainly(EditState state);

    /// <summary>
    /// <paramref name="Text"/> written at the caret over what is picked out — how a palette key types itself; <paramref name="CaretBack"/>
    /// walks the caret back into a template's first hole.
    /// </summary>
    public sealed record Insert(string Text, int CaretBack = 0) : ContentEditing
    {
        internal override (EditState Next, bool Written) Plainly(EditState state) => (state.Insert(Text, CaretBack), true);
    }

    /// <summary>What is picked out wrapped in <paramref name="Before"/> and <paramref name="After"/>, or the pair written at the caret.</summary>
    public sealed record Wrap(string Before, string After) : ContentEditing
    {
        internal override (EditState Next, bool Written) Plainly(EditState state) => (state.Wrap(Before, After), true);
    }

    /// <summary>
    /// What was pasted written where the caret is: <paramref name="Words"/> as the language there writes them, and where it says nothing of
    /// them, <paramref name="Markdown"/> as it is.
    /// </summary>
    public sealed record Paste(string Words, string Markdown) : ContentEditing
    {
        internal override (EditState Next, bool Written) Plainly(EditState state) =>
            (state.Insert((Words.Length > 0 ? Words : Markdown).ReplaceLineEndings("\n")), true);
    }

    /// <summary><paramref name="Change"/> written as it was given — another view of the document, or a host, writing it — the caret after it.</summary>
    public sealed record WriteAsGiven(ContentChange Change) : ContentEditing
    {
        internal override (EditState Next, bool Written) Plainly(EditState state) => (state.Made(Change), Change.Writes.Count > 0);
    }

    /// <summary>The content takes the caret at <paramref name="Offset"/>, where it is shown writing.</summary>
    public sealed record TakeCaret(int Offset) : ContentEditing
    {
        internal override (EditState Next, bool Written) Plainly(EditState state) => (state.MoveCaretTo(Offset), false);
    }
}
