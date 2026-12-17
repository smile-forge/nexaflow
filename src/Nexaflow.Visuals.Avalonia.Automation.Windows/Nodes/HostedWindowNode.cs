using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>
/// The element for a native window a <see cref="NativeControlHost"/> holds: not an Avalonia element at all, so it answers
/// nothing of its own. It stands in the tree where the host's peer puts it and hands UI Automation the window holding the native
/// control, whose own provider — Win32's, or whatever framework drew it — answers for everything inside.
/// </summary>
[GeneratedComClass]
internal sealed partial class HostedWindowNode : ElementNode, IRawElementProviderFragmentRoot
{
    private readonly nint _nativeControl;

    public HostedWindowNode(BridgedWindow window, AutomationPeer peer, nint nativeControl)
        : base(window, peer)
    {
        _nativeControl = nativeControl;
    }

    /// <summary>The window Avalonia parents a hosted native control in — the window UI Automation is handed.</summary>
    public static nint HolderOf(nint nativeControl) => WindowApi.GetAncestor(nativeControl, WindowApi.ParentAncestor);

    /// <summary>Answered here, and overriding the hosted window's place among the window's children.</summary>
    public override ProviderOptions GetProviderOptions() => ProviderOptions.ServerSideProvider | ProviderOptions.OverrideProvider;

    /// <summary>None: the hosted window's own provider has its patterns.</summary>
    public override object? GetPatternProvider(int patternId) => null;

    /// <summary>None: the hosted window's own provider has its properties.</summary>
    public override object? GetPropertyValue(int propertyId) => null;

    /// <summary>The window holding the native control, as UI Automation provides for any window.</summary>
    public override IRawElementProviderSimple? GetHostRawElementProvider()
    {
        Marshal.ThrowExceptionForHR(UiaCore.UiaHostProviderFromHwnd(HolderOf(_nativeControl), out var host));
        return host;
    }

    /// <summary>Only its parent: what is inside belongs to the hosted window's own tree.</summary>
    public override IRawElementProviderFragment? Navigate(NavigateDirection direction) =>
        direction == NavigateDirection.Parent ? UiDispatch.Read(this, static node => node.Window.NodeFor(node.Peer.GetParent())) : null;

    /// <summary>Empty: the hosted window's own provider says where it is.</summary>
    public override UiaRect GetBoundingRectangle() => default;

    /// <summary>The keyboard focus given to the native control itself.</summary>
    public override void SetFocus() => UiDispatch.Run(this, static node => WindowApi.SetFocus(node._nativeControl));

    /// <summary>None: the hosted window roots a tree of its own.</summary>
    public override IRawElementProviderFragmentRoot? GetFragmentRoot() => null;

    /// <summary>None: points inside are the hosted window's to answer.</summary>
    public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y) => null;

    /// <summary>None: focus inside is the hosted window's to answer.</summary>
    public IRawElementProviderFragment? GetFocus() => null;
}
