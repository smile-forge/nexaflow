using System.Reflection;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>
/// Which peers stand for a native window a <see cref="NativeControlHost"/> holds, and which window. Avalonia puts such a peer in
/// its public tree — the host's one child — but its type, <c>InteropAutomationPeer</c>, is internal: its public
/// <c>NativeControlHandle</c> is the one member of the tree the bridge cannot reach by name, so it is reached by reflection,
/// once, here. Where a later Avalonia renames either, no peer is taken for a native window and the host reads as an empty
/// element — the bridge does not guess at a window it was not told of.
/// </summary>
internal static class HostedWindowPeers
{
    private static readonly Type? InteropPeer = typeof(NativeControlHost).Assembly.GetType("Avalonia.Controls.Automation.Peers.InteropAutomationPeer");

    private static readonly PropertyInfo? NativeControlHandle = InteropPeer?.GetProperty("NativeControlHandle", BindingFlags.Public | BindingFlags.Instance);

    /// <summary>The native control <paramref name="peer"/> stands for, or zero for a peer of Avalonia's own.</summary>
    public static nint NativeControlOf(AutomationPeer peer) =>
        peer.GetType() == InteropPeer && NativeControlHandle?.GetValue(peer) is IPlatformHandle handle ? handle.Handle : 0;
}
