using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Text;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.ITextProvider
{
    Uia.ITextRangeProvider[] Uia.ITextProvider.GetSelection() =>
        UiDispatch.Read(this, static node => node.RangeNodes(node.Provider<ITextPatternProvider>().GetSelection()));

    Uia.ITextRangeProvider[] Uia.ITextProvider.GetVisibleRanges() =>
        UiDispatch.Read(this, static node => node.RangeNodes(node.Provider<ITextPatternProvider>().GetVisibleRanges()));

    /// <summary>The range a child covers — a child of this element, one of the bridge's own; any other is refused.</summary>
    Uia.ITextRangeProvider Uia.ITextProvider.RangeFromChild(IRawElementProviderSimple childElement) =>
        UiDispatch.Read((Node: this, Child: childElement), static ask => ask.Child is ElementNode child
            ? new TextRangeNode(ask.Node, ask.Node.Provider<ITextPatternProvider>().RangeFromChild(child.Peer))
            : throw new ArgumentException("The child is not an element of this window.", nameof(childElement)));

    /// <summary>The empty range nearest a point on the screen, asked of the peer in its top level's DIPs.</summary>
    Uia.ITextRangeProvider Uia.ITextProvider.RangeFromPoint(UiaPoint point) =>
        UiDispatch.Read((Node: this, Point: point), static ask =>
            new TextRangeNode(ask.Node, ask.Node.Provider<ITextPatternProvider>().RangeFromPoint(ask.Node.Window.ToClient(ask.Point.X, ask.Point.Y))));

    Uia.ITextRangeProvider Uia.ITextProvider.GetDocumentRange() =>
        UiDispatch.Read(this, static node => new TextRangeNode(node, node.Provider<ITextPatternProvider>().DocumentRange));

    int Uia.ITextProvider.GetSupportedTextSelection() =>
        UiDispatch.Read(this, static node => (int)node.Provider<ITextPatternProvider>().SupportedTextSelection);

    /// <summary>A range node for each of <paramref name="ranges"/>, as UI Automation takes an array of them.</summary>
    private Uia.ITextRangeProvider[] RangeNodes(IReadOnlyList<ITextPatternRange> ranges)
    {
        var nodes = new Uia.ITextRangeProvider[ranges.Count];
        for (var i = 0; i < nodes.Length; i++) nodes[i] = new TextRangeNode(this, ranges[i]);

        return nodes;
    }
}
