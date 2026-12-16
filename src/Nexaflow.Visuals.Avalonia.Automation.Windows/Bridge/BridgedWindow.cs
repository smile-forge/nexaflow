using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;

/// <summary>
/// One top level as UI Automation sees it through the bridge: its root element, and an element for every peer read from it —
/// made the first time the peer is reached, kept for as long as the peer lives and no longer (a peer's element lives beside it in
/// a weak table, so a control that goes takes its element with it). Closing lets every element go at once.
/// </summary>
internal sealed class BridgedWindow
{
    private readonly ConditionalWeakTable<AutomationPeer, ElementNode> _nodes = new();
    private readonly ConditionalWeakTable<AutomationPeer, ElementNode>.CreateValueCallback _make;
    private readonly WindowBaseAutomationPeer _rootPeer;

    /// <summary>Bridges <paramref name="topLevel"/>, telling <paramref name="events"/> what changes; on the UI thread.</summary>
    /// <param name="hwnd">The window UI Automation hosts the root in, or zero for a top level that has none.</param>
    public BridgedWindow(TopLevel topLevel, IUiaEventSink events, nint hwnd)
    {
        Dispatcher.UIThread.VerifyAccess();

        TopLevel = topLevel;
        Events = events;
        Hwnd = hwnd;

        _rootPeer = ControlAutomationPeer.CreatePeerForElement(topLevel) as WindowBaseAutomationPeer
                    ?? throw new InvalidOperationException("Only a window's automation tree — a window's or a popup's — has a root to bridge.");
        _make = Make;
        Root = (FragmentRootNode)NodeFor(_rootPeer);
    }

    /// <summary>The top level bridged.</summary>
    public TopLevel TopLevel { get; }

    /// <summary>Where the window's elements tell UI Automation what changed.</summary>
    public IUiaEventSink Events { get; }

    /// <summary>The window UI Automation hosts the root in; zero where there is none.</summary>
    public nint Hwnd { get; }

    /// <summary>The window's own element, the root of its tree.</summary>
    public FragmentRootNode Root { get; }

    /// <summary>Whether the window has closed, and its elements gone with it.</summary>
    public bool IsReleased { get; private set; }

    /// <summary>The element standing for <paramref name="peer"/>, made the first time it is asked for; on the UI thread.</summary>
    [return: NotNullIfNotNull(nameof(peer))]
    public ElementNode? NodeFor(AutomationPeer? peer) => peer is null ? null : _nodes.GetValue(peer, _make);

    /// <summary>A point on the screen, in physical pixels, as a point in the top level's client area, in DIPs.</summary>
    public Point ToClient(double screenX, double screenY) =>
        TopLevel.PointToClient(new PixelPoint((int)Math.Floor(screenX), (int)Math.Floor(screenY)));

    /// <summary>A rectangle in the top level's client area, in DIPs, as one on the screen, in physical pixels.</summary>
    public PixelRect ToScreen(Rect client) =>
        new(TopLevel.PointToScreen(client.TopLeft), TopLevel.PointToScreen(client.BottomRight));

    /// <summary>
    /// Every element let go: each stops answering, stops listening to its peer, and is disconnected from any client still
    /// holding it. On the UI thread; once.
    /// </summary>
    public void Release()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (IsReleased) return;

        IsReleased = true;
        var released = _nodes.Select(pair => pair.Value).ToList();
        _nodes.Clear();
        foreach (var node in released) node.Release();

        // UI Automation is told they are gone once the call that closed the window has returned, not inside it: a window can close inside
        // a call another process is waiting on — the hint a drop dragged in from another application shows — and telling UI Automation
        // reaches back into its clients, that other process among them, which then wait on each other. Until then, each answers as gone.
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var node in released) Events.Disconnect(node);
        }, DispatcherPriority.Background);
    }

    private ElementNode Make(AutomationPeer peer)
    {
        if (HostedWindowPeers.NativeControlOf(peer) is var native and not 0) return new HostedWindowNode(this, peer, native);

        return ReferenceEquals(peer, _rootPeer) ? new FragmentRootNode(this, _rootPeer) : new PeerNode(this, peer);
    }
}
