using Avalonia.Automation.Peers;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Avp = Avalonia.Automation.Provider;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.ISelectionProvider, Uia.ISelectionItemProvider
{
    IRawElementProviderSimple[] Uia.ISelectionProvider.GetSelection() =>
        UiDispatch.Read(this, static node => node.Nodes(node.Provider<Avp.ISelectionProvider>().GetSelection()));

    bool Uia.ISelectionProvider.GetCanSelectMultiple() => UiDispatch.Read(this, static node => node.Provider<Avp.ISelectionProvider>().CanSelectMultiple);

    bool Uia.ISelectionProvider.GetIsSelectionRequired() => UiDispatch.Read(this, static node => node.Provider<Avp.ISelectionProvider>().IsSelectionRequired);

    void Uia.ISelectionItemProvider.Select() => UiDispatch.Run(this, static node => node.Provider<Avp.ISelectionItemProvider>().Select());

    void Uia.ISelectionItemProvider.AddToSelection() => UiDispatch.Run(this, static node => node.Provider<Avp.ISelectionItemProvider>().AddToSelection());

    void Uia.ISelectionItemProvider.RemoveFromSelection() => UiDispatch.Run(this, static node => node.Provider<Avp.ISelectionItemProvider>().RemoveFromSelection());

    bool Uia.ISelectionItemProvider.GetIsSelected() => UiDispatch.Read(this, static node => node.Provider<Avp.ISelectionItemProvider>().IsSelected);

    /// <summary>The element of the container the item is picked out of — a container is a peer, as every selection provider is.</summary>
    IRawElementProviderSimple? Uia.ISelectionItemProvider.GetSelectionContainer() =>
        UiDispatch.Read(this, static node => node.Window.NodeFor(node.Provider<Avp.ISelectionItemProvider>().SelectionContainer as AutomationPeer));
}
