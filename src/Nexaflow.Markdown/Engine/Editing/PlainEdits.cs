using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine.Editing;

/// <summary>
/// The engine's own answer to a key no language answered — what a key does to text as a text editor does it: what is typed written over what
/// is picked out, and Backspace and Delete taking a character, or all that was written for one where several characters set it. Answered like
/// any language's edit (<see cref="IOnEdit"/>), from what the edit landed on: where the caret and what is picked out stand, and what was laid
/// there — never the source itself.
/// </summary>
internal sealed class PlainEdits : IOnEdit
{
    /// <summary>The one there need ever be: it holds nothing.</summary>
    public static PlainEdits Instance { get; } = new();

    public ContentChange? Edit(ContentEdit edit) => edit.Kind switch
    {
        EditKind.Typing or EditKind.Settling or EditKind.Pasting or EditKind.Dropping => edit.State.Writing(edit.Text),
        EditKind.Erasing => Erased(edit),
        EditKind.Deleting => edit.State.ErasingForward(),
        _ => null,
    };

    /// <summary>Backspace: what is picked out, or what stands behind the caret as the reader sees it — nothing taken where nothing is behind it.</summary>
    private static ContentChange? Erased(ContentEdit edit)
    {
        var state = edit.State;
        if (state is { HasSelection: false, Caret: 0 }) return null;

        return Behind(state, edit.Laid) ?? state.ErasingBack();
    }

    /// <summary>
    /// What Backspace takes where one character of the page was set from several of the source: all that was written for the letter behind the
    /// caret, or a construct drawn behind it shown as written first — read off what was laid. Null where the ordinary backspace is already right.
    /// </summary>
    private static ContentChange? Behind(EditState state, Laid laid)
    {
        if (state.HasSelection || state.Raw is not null) return null;

        // A run of text is letters, so backspace takes the one behind the caret: all that is written for it, where a code of several
        // characters sets it.
        if (laid.Root.WordsAt(state.Caret) is { Words: { } words, Part: { } part })
        {
            var caret = state.Caret - part.Start;
            var behind = words.LettersBefore(caret);
            if (behind > 0 && words.WrittenTo(behind) == caret)
            {
                var from = words.WrittenFrom(behind - 1);
                return caret - from > 1 ? state.Removing(part.Start + from, caret - from) : null;
            }
        }

        if (laid.Root.CaretPlaceAt(state.Caret) is not { Trailing: true } place) return null;

        // Taking the whole of a run behind the caret would delete a slice's value because the reader wanted its last digit gone.
        if (place.Against.Words is { Maps: true }) return null;

        // One character has nothing hidden behind it — the ordinary backspace is already right.
        var sits = place.Against.Sits();
        if (sits.Length <= 1) return null;

        return place.Against.Holds()
            ? state.ErasingBack((sits.Start, sits.Length))
            : state.Removing(sits.Start, sits.Length);
    }
}
