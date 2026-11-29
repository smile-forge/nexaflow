using System.Collections.Generic;
using System.Linq;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Markdown;

namespace Nexaflow.Tests.Visuals;

/// <summary>
/// A test's hands on what a surface shows — the state of writing it, the caret, what is picked out, the keys as the engine takes them —
/// reaching the engine the surface keeps, as only a test may: a page has the surface's own members and nothing under them.
/// </summary>
internal static class SurfaceHands
{
    extension(NexaTextSurface surface)
    {
        /// <summary>The document as it is being written: its source, the caret, what is picked out, and what is shown as typed.</summary>
        public EditState Current => surface.Engine.State;

        /// <summary>Puts the document back as <paramref name="state"/> had it, telling nobody it was written in.</summary>
        public void Restore(EditState state) => surface.Engine.Apply(state, notify: false);

        /// <summary>The text shown, as it stands.</summary>
        public string Markdown => surface.Engine.State.Document.ToString();

        /// <summary>Where the caret sits.</summary>
        public int Caret => surface.Engine.State.Caret;

        /// <summary>The start of the selected stretch.</summary>
        public int SelectionStart => surface.Engine.State.SelectionStart;

        /// <summary>How much is selected; nought when nothing is.</summary>
        public int SelectionLength => surface.Engine.State.SelectionLength;

        /// <summary>The selected text, or empty.</summary>
        public string SelectedText => surface.Engine.State.SelectedText;

        /// <summary>Every stretch picked out.</summary>
        public IReadOnlyList<(int Start, int Length)> Selection => [.. surface.Engine.State.Selection.Select(range => (range.Start, range.Length))];

        /// <summary>The stretch shown as the characters written rather than set, or null when all of it is read.</summary>
        public (int Start, int Length)? ShownAsWritten => surface.Engine.State.Raw is { Length: > 0 } zone ? (zone.Start, zone.Length) : null;

        /// <summary>Whether the caret belongs in this content at all.</summary>
        public bool AcceptsCaret => surface.Engine.AcceptsCaret;

        /// <summary>Where what is being carried would go into is outlined, where its language outlines that.</summary>
        public LayoutRect? Marking => surface.Engine.Marking;

        /// <summary>Whether what is being carried is shown as the content would read once let go.</summary>
        public bool ShowsCarriedResult => surface.Engine.Preview is not null;

        /// <summary>Gives the content the caret at <paramref name="offset"/> — at one place there, or the innermost where <paramref name="at"/> is -1.</summary>
        public void TakeCaret(int offset, int at = -1) => surface.Engine.TakeCaret(offset, at);

        /// <summary>Moves the caret one stop. False when it ran off an end.</summary>
        public bool MoveCaret(bool forward, bool extend = false) => surface.Engine.MoveCaret(forward, extend);

        /// <summary>Moves the caret up or down.</summary>
        public bool MoveCaretVertically(bool up, bool extend = false) => surface.Engine.MoveCaretVertically(up, extend);

        /// <summary>Puts the caret at <paramref name="offset"/>, or stretches what is picked out to it.</summary>
        public void MoveCaretTo(int offset, bool extend = false) => surface.Engine.MoveCaretTo(offset, extend);

        /// <summary>Selects a stretch, snapped out to whole constructs.</summary>
        public void Select(int start, int length) => surface.Engine.Select(start, length);

        /// <summary>Picks nothing out.</summary>
        public void ClearSelection() => surface.Engine.ClearSelection();

        /// <summary>Selects the next place still waiting to be written in. False when there is none.</summary>
        public bool SelectNextPlaceholder(bool forward = true) => surface.Engine.SelectNextPlaceholder(forward);

        /// <summary>Brings a stretch into view and picks it out, and says whether the document had it to show.</summary>
        public bool Show((int Start, int Length) what, bool choose = true) => surface.Engine.ShowPlace(what, choose);

        /// <summary>Types one character at the caret, as the content makes of it.</summary>
        public void Type(char character) => surface.Engine.Write(character.ToString());

        /// <summary><paramref name="words"/> pasted at the caret as the language there writes them — and whether it said anything.</summary>
        public bool Paste(string words) => surface.Engine.Pasted(words);

        /// <summary>Backspace. False where there was nothing to delete.</summary>
        public bool Backspace() => surface.Engine.Backspace();

        /// <summary>Forward delete. False when the caret is already at the end.</summary>
        public bool Delete() => surface.Engine.Delete();

        /// <summary>Ends whatever is half-written — what Space and Enter mean.</summary>
        public void Settle(string separator) => surface.Engine.Settle(separator);
    }
}
