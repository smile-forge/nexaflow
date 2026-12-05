using Avalonia;
using Avalonia.Automation.Peers;

namespace Nexaflow.Visuals.Avalonia.Automation.Text;

/// <summary>
/// A control's text as UI Automation reads it: a document a range at a time — the whole of it, what is picked out, what is on
/// the screen, a range at a point or around a child — which a screen reader walks by characters, words and lines rather than
/// reading as one string. Avalonia has no text pattern of its own; a peer gives one by implementing this (or by answering it
/// from <c>GetProviderCore</c>), and a window under <see cref="AutomationBridge"/> reads it from the peer with
/// <see cref="AutomationPeer.GetProvider{T}"/>.
///
/// <para>
/// <strong>On the UI thread, in the window's space.</strong> Every member is called on Avalonia's UI thread. Points and
/// rectangles are in the top level's client area, in device-independent pixels — the space
/// <see cref="AutomationPeer.GetBoundingRectangle"/> answers in; the bridge turns them into screen pixels and back. Elements
/// are peers; the bridge turns them into UI Automation elements.
/// </para>
/// </summary>
public interface ITextPatternProvider
{
    /// <summary>A range over the whole document.</summary>
    ITextPatternRange DocumentRange { get; }

    /// <summary>Whether the text can be picked out at all, and in one stretch or several.</summary>
    TextSelectionSupport SupportedTextSelection { get; }

    /// <summary>
    /// What is picked out, a range a stretch; where nothing is, one empty range at the caret. Empty only when the control picks
    /// nothing out at all.
    /// </summary>
    IReadOnlyList<ITextPatternRange> GetSelection();

    /// <summary>The stretches of the document that are on the screen, in document order.</summary>
    IReadOnlyList<ITextPatternRange> GetVisibleRanges();

    /// <summary>The range <paramref name="child"/> — one of the peer's children, a link among the text — covers.</summary>
    ITextPatternRange RangeFromChild(AutomationPeer child);

    /// <summary>The empty range at the place in the text nearest <paramref name="point"/>, in the top level's client DIPs.</summary>
    ITextPatternRange RangeFromPoint(Point point);

    /// <summary>Raised when what is picked out, or where the caret stands, changes.</summary>
    event EventHandler? TextSelectionChanged;

    /// <summary>Raised when the text changes.</summary>
    event EventHandler? TextChanged;
}
