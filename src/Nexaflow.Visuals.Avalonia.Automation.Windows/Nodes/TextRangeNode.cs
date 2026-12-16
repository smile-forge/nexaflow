using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>
/// A range of an element's text as UI Automation holds it: the element's own <see cref="ITextPatternRange"/>, asked on the UI
/// thread, its places and rectangles turned between the top level's DIPs and the screen's pixels, its peers into elements, and
/// its attribute values into UI Automation's forms (<see cref="TextAttributeConversions"/>). A range handed back to it is one of
/// these, or refused. Once its element is gone it answers nothing.
/// </summary>
[GeneratedComClass]
internal sealed partial class TextRangeNode(PeerNode owner, ITextPatternRange given) : ITextRangeProvider
{
    /// <summary>The element whose text this is.</summary>
    public PeerNode Owner { get; } = owner;

    /// <summary>The range as its element gave it; refused once the element is gone.</summary>
    public ITextPatternRange Range => Owner.IsReleased ? throw UiaErrors.ElementGone() : given;

    public ITextRangeProvider Clone() => UiDispatch.Read(this, static node => new TextRangeNode(node.Owner, node.Range.Clone()));

    public bool Compare(ITextRangeProvider range) =>
        UiDispatch.Read((Node: this, Other: range), static ask => ask.Node.Range.Compare(Same(ask.Other)));

    public int CompareEndpoints(int endpoint, ITextRangeProvider targetRange, int targetEndpoint) =>
        UiDispatch.Read((Node: this, End: (TextRangeEndpoint)endpoint, Target: targetRange, TargetEnd: (TextRangeEndpoint)targetEndpoint),
            static ask => ask.Node.Range.CompareEndpoints(ask.End, Same(ask.Target), ask.TargetEnd));

    public void ExpandToEnclosingUnit(int unit) =>
        UiDispatch.Run((Node: this, Unit: (TextRangeUnit)unit), static ask => ask.Node.Range.ExpandToEnclosingUnit(ask.Unit));

    public ITextRangeProvider? FindAttribute(int attribute, object? value, bool backward) =>
        UiDispatch.Read((Node: this, Attribute: (TextRangeAttribute)attribute, Value: value, Backward: backward), static ask =>
            ask.Node.Range.FindAttribute(ask.Attribute, TextAttributeConversions.FromUia(ask.Attribute, ask.Value), ask.Backward) is { } found
                ? new TextRangeNode(ask.Node.Owner, found)
                : null);

    public ITextRangeProvider? FindText(string text, bool backward, bool ignoreCase) =>
        UiDispatch.Read((Node: this, Text: text, Backward: backward, IgnoreCase: ignoreCase), static ask =>
            ask.Node.Range.FindText(ask.Text, ask.Backward, ask.IgnoreCase) is { } found ? new TextRangeNode(ask.Node.Owner, found) : null);

    public object? GetAttributeValue(int attribute) =>
        UiDispatch.Read((Node: this, Attribute: (TextRangeAttribute)attribute), static ask =>
            TextAttributeConversions.ToUia(ask.Node.Owner, ask.Node.Range.GetAttributeValue(ask.Attribute)));

    /// <summary>The range's rectangles on the screen, four numbers a rectangle — left, top, width, height — in physical pixels.</summary>
    public double[] GetBoundingRectangles() => UiDispatch.Read(this, static node =>
    {
        var rectangles = node.Range.GetBoundingRectangles();
        var bounds = new double[rectangles.Count * 4];
        for (var i = 0; i < rectangles.Count; i++)
        {
            var screen = node.Owner.Window.ToScreen(rectangles[i]);
            (bounds[4 * i], bounds[4 * i + 1], bounds[4 * i + 2], bounds[4 * i + 3]) = (screen.X, screen.Y, screen.Width, screen.Height);
        }

        return bounds;
    });

    public IRawElementProviderSimple GetEnclosingElement() =>
        UiDispatch.Read(this, static node => node.Owner.Window.NodeFor(node.Range.GetEnclosingElement()));

    public string GetText(int maxLength) =>
        UiDispatch.Read((Node: this, Most: maxLength), static ask => ask.Node.Range.GetText(ask.Most));

    public int Move(int unit, int count) =>
        UiDispatch.Read((Node: this, Unit: (TextRangeUnit)unit, Count: count), static ask => ask.Node.Range.Move(ask.Unit, ask.Count));

    public int MoveEndpointByUnit(int endpoint, int unit, int count) =>
        UiDispatch.Read((Node: this, End: (TextRangeEndpoint)endpoint, Unit: (TextRangeUnit)unit, Count: count),
            static ask => ask.Node.Range.MoveEndpointByUnit(ask.End, ask.Unit, ask.Count));

    public void MoveEndpointByRange(int endpoint, ITextRangeProvider targetRange, int targetEndpoint) =>
        UiDispatch.Run((Node: this, End: (TextRangeEndpoint)endpoint, Target: targetRange, TargetEnd: (TextRangeEndpoint)targetEndpoint),
            static ask => ask.Node.Range.MoveEndpointByRange(ask.End, Same(ask.Target), ask.TargetEnd));

    public void Select() => UiDispatch.Run(this, static node => node.Range.Select());

    public void AddToSelection() => UiDispatch.Run(this, static node => node.Range.AddToSelection());

    public void RemoveFromSelection() => UiDispatch.Run(this, static node => node.Range.RemoveFromSelection());

    public void ScrollIntoView(bool alignToTop) =>
        UiDispatch.Run((Node: this, Top: alignToTop), static ask => ask.Node.Range.ScrollIntoView(ask.Top));

    public IRawElementProviderSimple[] GetChildren() => UiDispatch.Read(this, static node => node.Owner.Nodes(node.Range.GetChildren()));

    /// <summary>The range behind <paramref name="other"/>, which must be one of the bridge's — UI Automation only hands back what it was given.</summary>
    private static ITextPatternRange Same(ITextRangeProvider other) =>
        other is TextRangeNode node ? node.Range : throw new ArgumentException("The range is not one this element gave out.", nameof(other));
}
