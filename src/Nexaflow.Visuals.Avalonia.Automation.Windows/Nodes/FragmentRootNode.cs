using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>
/// A window's own element, the root of its tree: hosted in the window (so UI Automation joins it to the desktop's tree, and adds
/// what it knows of the window itself — its title bar, its Window pattern), answering what is at a point and what has focus as
/// the window's peer (<see cref="WindowBaseAutomationPeer"/>) does, telling UI Automation when focus moves, and answering for a
/// native window a <see cref="NativeControlHost"/> holds inside it. Avalonia's own route to those, <c>IRootProvider</c>, is
/// private to Avalonia; the window peer's members of the same names are public.
/// </summary>
[GeneratedComClass]
internal sealed partial class FragmentRootNode : PeerNode, IRawElementProviderFragmentRoot, IRawElementProviderHwndOverride
{
    private readonly WindowBaseAutomationPeer _root;

    public FragmentRootNode(BridgedWindow window, WindowBaseAutomationPeer root)
        : base(window, root)
    {
        _root = root;
        _root.FocusChanged += OnFocusChanged;
    }

    /// <summary>The window UI Automation hosts the tree in, whose own provider it merges with this one.</summary>
    public override IRawElementProviderSimple? GetHostRawElementProvider()
    {
        if (Window.Hwnd == 0) return null;

        Marshal.ThrowExceptionForHR(UiaCore.UiaHostProviderFromHwnd(Window.Hwnd, out var host));
        return host;
    }

    /// <summary>None: a root hosted in a window takes the window's identity, which UI Automation gives it.</summary>
    public override int[]? GetRuntimeId() => null;

    /// <summary>The root is its own.</summary>
    public override IRawElementProviderFragmentRoot GetFragmentRoot() => this;

    /// <summary>The element at a point on the screen, in physical pixels: the deepest one there, or the root itself.</summary>
    public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y) =>
        UiDispatch.Read((Node: this, X: x, Y: y), static ask => ask.Node.Window.NodeFor(ask.Node._root.GetPeerFromPoint(ask.Node.Window.ToClient(ask.X, ask.Y))));

    /// <summary>
    /// The element with the keyboard focus, when it is in this window — or in a menu, flyout or drop-down this window opened. Such a
    /// popup is a window of its own that never takes the focus from its owner, so UI Automation, asking the window that has the
    /// focus, asks this one; and its peers stand in this window's tree, under the control that opened it.
    /// </summary>
    public IRawElementProviderFragment? GetFocus() => UiDispatch.Read(this, static node => node.Window.NodeFor(node._root.GetFocus() ?? node.FocusInAPopupOfThis()));

    /// <summary>
    /// The element standing for the native window <paramref name="hwnd"/>, when a <see cref="NativeControlHost"/> in this window
    /// holds it — so UI Automation, walking the windows, finds it where the peers put it.
    /// </summary>
    public IRawElementProviderSimple? GetOverrideProviderForHwnd(nint hwnd) =>
        UiDispatch.Read((Node: this, Hwnd: hwnd), static ask => ask.Node.HostedElement(ask.Hwnd));

    /// <summary>The root let go of, and no longer following the focus.</summary>
    public override void Release()
    {
        if (IsReleased) return;

        _root.FocusChanged -= OnFocusChanged;
        base.Release();
    }

    private ElementNode? HostedElement(nint hwnd)
    {
        foreach (var host in Window.TopLevel.GetVisualDescendants().OfType<NativeControlHost>())
        {
            foreach (var child in ControlAutomationPeer.CreatePeerForElement(host).GetChildren())
            {
                if (HostedWindowPeers.NativeControlOf(child) is var native and not 0 && HostedWindowNode.HolderOf(native) == hwnd)
                    return Window.NodeFor(child);
            }
        }

        return null;
    }

    /// <summary>The peer of the control with the focus when it is in a popup this window opened, however deep; otherwise null.</summary>
    private AutomationPeer? FocusInAPopupOfThis()
    {
        if (Window.TopLevel.FocusManager?.GetFocusedElement() is not Control focused) return null;

        for (var root = TopLevel.GetTopLevel(focused) as PopupRoot; root is not null; root = root.ParentTopLevel as PopupRoot)
        {
            if (ReferenceEquals(root.ParentTopLevel, Window.TopLevel)) return ControlAutomationPeer.CreatePeerForElement(focused);
        }

        return null;
    }

    private void OnFocusChanged(object? sender, EventArgs e)
    {
        if (!IsReleased && Window.Events.IsListening && Window.NodeFor(_root.GetFocus()) is { } focused)
            Window.Events.RaiseAutomationEvent(focused, UiaEvent.AutomationFocusChanged);
    }
}
