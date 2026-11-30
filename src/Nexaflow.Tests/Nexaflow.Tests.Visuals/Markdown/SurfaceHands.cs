using System.Collections.Generic;
using System.Linq;

using System.Windows.Input;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Surface;

namespace Nexaflow.Tests.Visuals;

/// <summary>
/// A test's reading of what a surface shows — the document as it is being written, the caret, what is picked out — through what the surface
/// shows any page (<see cref="NexaTextSurface.Editor"/>, <see cref="NexaTextSurface.Document"/>). What only the engine knows is a test of the
/// engine, made on an engine of its own (<see cref="ShownEngine"/>).
/// </summary>
internal static class SurfaceHands
{
    extension(NexaTextSurface surface)
    {
        /// <summary>The document as it is being written: its source, the caret, what is picked out, and what is shown as typed.</summary>
        public EditState Current => surface.Editor.State;

        /// <summary>Puts the document back as <paramref name="state"/> had it.</summary>
        public void Restore(EditState state) => surface.Editor.Restore(state);

        /// <summary>The text shown, as it stands.</summary>
        public string Markdown => surface.Document.Current.ToString();

        /// <summary>Where the caret sits.</summary>
        public int Caret => surface.Editor.Caret;

        /// <summary>The start of the selected stretch.</summary>
        public int SelectionStart => surface.Editor.State.SelectionStart;

        /// <summary>How much is selected; nought when nothing is.</summary>
        public int SelectionLength => surface.Editor.State.SelectionLength;

        /// <summary>The selected text, or empty.</summary>
        public string SelectedText => surface.Editor.State.SelectedText;

        /// <summary>Every stretch picked out.</summary>
        public IReadOnlyList<(int Start, int Length)> Selection => [.. surface.Editor.Selection.Select(range => (range.Start, range.Length))];

        /// <summary>The stretch shown as the characters written rather than set, or null when all of it is read.</summary>
        public (int Start, int Length)? ShownAsWritten => surface.Editor.State.Raw is { Length: > 0 } zone ? (zone.Start, zone.Length) : null;

        /// <summary>Puts the caret at <paramref name="offset"/>, or stretches what is picked out to it.</summary>
        public void MoveCaretTo(int offset, bool extend = false) => surface.Editor.MoveCaretTo(offset, extend);

        /// <summary>Selects a stretch.</summary>
        public void Select(int start, int length) => surface.Editor.Select(start, length);

        /// <summary>Gives the content the caret at <paramref name="offset"/>.</summary>
        public void TakeCaret(int offset) => surface.Editor.TakeCaret(offset);

        /// <summary><paramref name="text"/> typed a character at a time, as the window's text input reaches the surface.</summary>
        public void Typed(string text)
        {
            foreach (var character in text)
            {
                var composition = new TextComposition(InputManager.Current, surface, character.ToString());
                surface.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, composition)
                {
                    RoutedEvent = TextCompositionManager.TextInputEvent,
                });
            }
        }
    }
}
