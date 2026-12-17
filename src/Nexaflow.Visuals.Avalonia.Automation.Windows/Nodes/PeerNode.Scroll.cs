using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Avp = Avalonia.Automation.Provider;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.IScrollProvider, Uia.IScrollItemProvider
{
    /// <summary>The view moved by the amounts asked — UI Automation's and Avalonia's scroll amounts are numbered alike.</summary>
    void Uia.IScrollProvider.Scroll(int horizontalAmount, int verticalAmount) =>
        UiDispatch.Run((Node: this, Across: (Avp.ScrollAmount)horizontalAmount, Down: (Avp.ScrollAmount)verticalAmount),
            static move => move.Node.Provider<Avp.IScrollProvider>().Scroll(move.Across, move.Down));

    void Uia.IScrollProvider.SetScrollPercent(double horizontalPercent, double verticalPercent) =>
        UiDispatch.Run((Node: this, Across: horizontalPercent, Down: verticalPercent),
            static move => move.Node.Provider<Avp.IScrollProvider>().SetScrollPercent(move.Across, move.Down));

    double Uia.IScrollProvider.GetHorizontalScrollPercent() => UiDispatch.Read(this, static node => node.Provider<Avp.IScrollProvider>().HorizontalScrollPercent);

    double Uia.IScrollProvider.GetVerticalScrollPercent() => UiDispatch.Read(this, static node => node.Provider<Avp.IScrollProvider>().VerticalScrollPercent);

    double Uia.IScrollProvider.GetHorizontalViewSize() => UiDispatch.Read(this, static node => node.Provider<Avp.IScrollProvider>().HorizontalViewSize);

    double Uia.IScrollProvider.GetVerticalViewSize() => UiDispatch.Read(this, static node => node.Provider<Avp.IScrollProvider>().VerticalViewSize);

    bool Uia.IScrollProvider.GetHorizontallyScrollable() => UiDispatch.Read(this, static node => node.Provider<Avp.IScrollProvider>().HorizontallyScrollable);

    bool Uia.IScrollProvider.GetVerticallyScrollable() => UiDispatch.Read(this, static node => node.Provider<Avp.IScrollProvider>().VerticallyScrollable);

    /// <summary>The element brought into view, as any Avalonia element can be.</summary>
    void Uia.IScrollItemProvider.ScrollIntoView() => UiDispatch.Run(this, static node => node.Peer.BringIntoView());
}
