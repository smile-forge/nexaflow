using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// How whatever shows content shows it, said whole to the engine every time any of it changes (<see cref="ContentEngine.Show"/>) — which
/// works out from what differs what that comes to: read again, laid again, or nothing more than what is held open.
/// </summary>
/// <param name="Style">The look the content is drawn in: its colours, its text size, the screen's pixels.</param>
public sealed record ShownAs(LayoutStyle Style)
{
    /// <summary>The language the content is written in, where it is one language rather than a markdown document; null for a document.</summary>
    public string? Language { get; init; }

    /// <summary>Whether nobody may write in it. What is read can still be picked out, searched and copied from.</summary>
    public bool IsReadOnly { get; init; }

    /// <summary>Whether a line too long for the room carries on in rows beneath — for content shown as typed — rather than laid as its language lays it.</summary>
    public bool WrapsLines { get; init; }

    /// <summary>Whether the whole of it is shown as the characters written rather than what they draw — for when the drawing itself is the trouble.</summary>
    public bool AsWritten { get; init; }

    /// <summary>What answers the verbs the content raises and does not answer itself — saving a picture, and anything a language offers.</summary>
    public ILayoutActions? Actions { get; init; }

    /// <summary>What the host says about what the content holds: where its pictures come from, how its links look, what its bindings read.</summary>
    public ContentInputs Inputs { get; init; } = ContentInputs.None;
}
