using Avalonia;
using Avalonia.Automation.Peers;

namespace Nexaflow.Visuals.Avalonia.Automation.Text;

/// <summary>
/// A stretch of a control's text as UI Automation reads it: two places in the document, moved by units (<see cref="TextRangeUnit"/>),
/// read a slice at a time, asked what its text looks like (<see cref="TextRangeAttribute"/>), and bounded where it is laid.
/// Each member is UI Automation's <c>ITextRangeProvider</c> member of the same name, and means what that one means.
///
/// <para>
/// A range is a value the reader holds and moves: <see cref="Clone"/> gives an independent copy, and a range handed to another
/// range's member is always one this same provider made. Every member is called on Avalonia's UI thread; rectangles are in the
/// top level's client area, in device-independent pixels.
/// </para>
/// </summary>
public interface ITextPatternRange
{
    /// <summary>A new range over the same stretch, moved independently of this one.</summary>
    ITextPatternRange Clone();

    /// <summary>Whether <paramref name="range"/> covers the same stretch as this.</summary>
    bool Compare(ITextPatternRange range);

    /// <summary>
    /// Where this range's <paramref name="endpoint"/> stands against <paramref name="targetRange"/>'s <paramref name="targetEndpoint"/>:
    /// negative before it, zero at it, positive after it.
    /// </summary>
    int CompareEndpoints(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint);

    /// <summary>The range made the whole <paramref name="unit"/> its start stands in.</summary>
    void ExpandToEnclosingUnit(TextRangeUnit unit);

    /// <summary>
    /// The first stretch within this range, searching from the end when <paramref name="backward"/>, whose
    /// <paramref name="attribute"/> is <paramref name="value"/> — the value as <see cref="TextRangeAttribute"/> describes it —
    /// or null when none is.
    /// </summary>
    ITextPatternRange? FindAttribute(TextRangeAttribute attribute, object? value, bool backward);

    /// <summary>The first occurrence of <paramref name="text"/> within this range, or null when there is none.</summary>
    ITextPatternRange? FindText(string text, bool backward, bool ignoreCase);

    /// <summary>
    /// What <paramref name="attribute"/> is across this range, in the form <see cref="TextRangeAttribute"/> gives for it;
    /// <see cref="TextAttributeValue.Mixed"/> where it differs along the range, <see cref="TextAttributeValue.NotSupported"/>
    /// (or null) where the control does not say.
    /// </summary>
    object? GetAttributeValue(TextRangeAttribute attribute);

    /// <summary>
    /// Where the range is laid, one rectangle a line, in the top level's client DIPs; an empty range is its caret's rectangle.
    /// Lines off the screen may be left out.
    /// </summary>
    IReadOnlyList<Rect> GetBoundingRectangles();

    /// <summary>The innermost element holding the whole range — the control's peer, or a child of it.</summary>
    AutomationPeer GetEnclosingElement();

    /// <summary>The range's text, at most <paramref name="maxLength"/> characters of it; all of it when that is negative.</summary>
    string GetText(int maxLength);

    /// <summary>
    /// The range moved by <paramref name="count"/> <paramref name="unit"/>s, as UI Automation moves a range: made one unit
    /// wide, then moved. Answers how many units it actually moved.
    /// </summary>
    int Move(TextRangeUnit unit, int count);

    /// <summary>
    /// One end moved by <paramref name="count"/> units, the other end with it where it would otherwise be passed. Answers how
    /// many it actually moved.
    /// </summary>
    int MoveEndpointByUnit(TextRangeEndpoint endpoint, TextRangeUnit unit, int count);

    /// <summary>One end moved to where <paramref name="targetRange"/>'s <paramref name="targetEndpoint"/> stands.</summary>
    void MoveEndpointByRange(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint);

    /// <summary>The range picked out in the control, in place of whatever was.</summary>
    void Select();

    /// <summary>The range picked out beside what already is; refused by a control that picks out one stretch at a time.</summary>
    void AddToSelection();

    /// <summary>The range no longer picked out; refused by a control that picks out one stretch at a time.</summary>
    void RemoveFromSelection();

    /// <summary>The control scrolled until the range is on the screen, at its top when <paramref name="alignToTop"/>.</summary>
    void ScrollIntoView(bool alignToTop);

    /// <summary>The peer's children wholly or partly within the range — the links among it — in document order.</summary>
    IReadOnlyList<AutomationPeer> GetChildren();
}
