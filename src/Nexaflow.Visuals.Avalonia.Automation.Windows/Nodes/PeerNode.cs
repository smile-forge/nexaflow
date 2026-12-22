using System.Runtime.InteropServices.Marshalling;
using Avalonia.Automation.Peers;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Text;
using Avp = Avalonia.Automation.Provider;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>
/// The element of an ordinary peer: what Avalonia's own bridge answers for it — its properties (<c>PeerNode.Properties</c>), its
/// neighbours and bounds, its events (<c>PeerNode.Events</c>), and each pattern its peer provides, one file a pattern — and the
/// Text pattern for a peer that supplies an <see cref="ITextPatternProvider"/>. Every question is answered on the UI thread
/// (<see cref="UiDispatch"/>); a pattern is offered only while the peer provides it.
/// </summary>
[GeneratedComClass]
internal partial class PeerNode : ElementNode, IRawElementProviderSimple2
{
    public PeerNode(BridgedWindow window, AutomationPeer peer)
        : base(window, peer)
    {
        Listen(peer);
    }

    /// <summary>Answered in this process, by the bridge.</summary>
    public override ProviderOptions GetProviderOptions() => ProviderOptions.ServerSideProvider;

    /// <summary>Only a window's root is hosted in a window.</summary>
    public override IRawElementProviderSimple? GetHostRawElementProvider() => null;

    /// <summary>This element, as the pattern asked for, while its peer provides that pattern; nothing otherwise.</summary>
    public override object? GetPatternProvider(int patternId) =>
        UiDispatch.Read((Node: this, Pattern: (UiaPattern)patternId), static ask => ask.Node.Offers(ask.Pattern) ? ask.Node : null);

    /// <inheritdoc/>
    public override object? GetPropertyValue(int propertyId) =>
        UiDispatch.Read((Node: this, Property: (UiaProperty)propertyId), static ask => ask.Node.PropertyValue(ask.Property));

    /// <summary>The peer's parent, its siblings in the parent's children, or its first or last child.</summary>
    public override IRawElementProviderFragment? Navigate(NavigateDirection direction) =>
        UiDispatch.Read((Node: this, Direction: direction), static ask => ask.Node.Neighbour(ask.Direction));

    /// <summary>The peer's bounds on the screen, in physical pixels; empty when it is not on a screen.</summary>
    public override UiaRect GetBoundingRectangle() => UiDispatch.Read(this, static node => node.ScreenBounds());

    /// <inheritdoc/>
    public override void SetFocus() => UiDispatch.Run(this, static node => node.Peer.SetFocus());

    /// <summary>The window's root, which every element of the window is under.</summary>
    public override IRawElementProviderFragmentRoot? GetFragmentRoot() => Window.Root;

    /// <inheritdoc/>
    public void ShowContextMenu() => UiDispatch.Run(this, static node => node.Peer.ShowContextMenu());

    /// <summary>The peer's provider of <typeparamref name="TProvider"/>, which a pattern's every member needs; refused when it provides none.</summary>
    protected TProvider Provider<TProvider>() where TProvider : class =>
        Peer.GetProvider<TProvider>() ?? throw new NotSupportedException($"{Peer.GetType().Name} does not provide {typeof(TProvider).Name}.");

    private bool Offers(UiaPattern pattern)
    {
        var peer = Peer;

        return pattern switch
        {
            UiaPattern.Invoke => peer.GetProvider<Avp.IInvokeProvider>() is not null,
            UiaPattern.Selection => peer.GetProvider<Avp.ISelectionProvider>() is not null,
            UiaPattern.Value => peer.GetProvider<Avp.IValueProvider>() is not null,
            UiaPattern.RangeValue => peer.GetProvider<Avp.IRangeValueProvider>() is not null,
            UiaPattern.Scroll => peer.GetProvider<Avp.IScrollProvider>() is not null,
            UiaPattern.ExpandCollapse => peer.GetProvider<Avp.IExpandCollapseProvider>() is not null,
            UiaPattern.SelectionItem => peer.GetProvider<Avp.ISelectionItemProvider>() is not null,
            UiaPattern.Toggle => peer.GetProvider<Avp.IToggleProvider>() is not null,
            UiaPattern.Text => peer.GetProvider<ITextPatternProvider>() is not null,
            UiaPattern.ScrollItem => true,
            _ => false,
        };
    }

    private ElementNode? Neighbour(NavigateDirection direction)
    {
        var peer = Peer;

        return direction switch
        {
            NavigateDirection.Parent => Window.NodeFor(peer.GetParent()),
            NavigateDirection.NextSibling => Sibling(peer, 1),
            NavigateDirection.PreviousSibling => Sibling(peer, -1),
            NavigateDirection.FirstChild => peer.GetChildren() is { Count: > 0 } children ? Window.NodeFor(children[0]) : null,
            NavigateDirection.LastChild => peer.GetChildren() is { Count: > 0 } children ? Window.NodeFor(children[^1]) : null,
            _ => null,
        };
    }

    private ElementNode? Sibling(AutomationPeer peer, int step)
    {
        if (peer.GetParent()?.GetChildren() is not { } siblings) return null;

        for (var i = 0; i < siblings.Count; i++)
        {
            if (!ReferenceEquals(siblings[i], peer)) continue;

            var next = i + step;
            return next >= 0 && next < siblings.Count ? Window.NodeFor(siblings[next]) : null;
        }

        return null;
    }

    /// <summary>
    /// The peer's bounds on the screen, as Avalonia puts them there; empty when it is on none — as a control out of its window is, which
    /// Avalonia refuses to place: a closing window lets go of itself first, then of the controls in it one after another, and each still says what changed in it.
    /// </summary>
    internal UiaRect ScreenBounds()
    {
        var peer = Peer;
        if (peer is ControlAutomationPeer { Owner: var control } && control.GetPresentationSource()?.RootVisual?.IsAttachedToVisualTree() is not true) return default;

        return peer.ToScreen(peer.GetBoundingRectangle()) is { } screen ? new UiaRect(screen.X, screen.Y, screen.Width, screen.Height) : default;
    }
}
