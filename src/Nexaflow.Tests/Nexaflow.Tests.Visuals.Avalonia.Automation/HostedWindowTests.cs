using System.Runtime.InteropServices;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Platform;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// A native window a <see cref="NativeControlHost"/> holds, as the bridge stands it in the tree: Avalonia's peer for it — an
/// internal type, built here as Avalonia builds it — becomes an element that answers nothing of its own and hands UI Automation
/// the window holding the native control. The headless platform hosts no native controls, so the peer is made directly.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public partial class HostedWindowTests
{
    private const int ChildStyle = 0x40000000;

    [TestMethod]
    public void AvaloniasPeerForANativeControl_IsKnownForTheControlItStandsFor() => AvaloniaSession.Run(() =>
    {
        var holder = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 100, 100, 0, 0, 0, 0);
        var native = CreateWindowExW(0, "STATIC", null, ChildStyle, 0, 0, 50, 50, holder, 0, 0, 0);
        try
        {
            var peer = InteropPeer(native);

            Assert.AreEqual(native, HostedWindowPeers.NativeControlOf(peer), "Avalonia's peer for a native control is still where the bridge looks");
            Assert.AreEqual(0, HostedWindowPeers.NativeControlOf(ControlAutomationPeer.CreatePeerForElement(new Button())));
            Assert.AreEqual(holder, HostedWindowNode.HolderOf(native));
        }
        finally
        {
            DestroyWindow(holder);
        }
    });

    [TestMethod]
    public void TheNativeControlsElement_HandsUiAutomationItsHoldingWindow_AndAnswersNothingItself() => AvaloniaSession.Run(() =>
    {
        var holder = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 100, 100, 0, 0, 0, 0);
        var native = CreateWindowExW(0, "STATIC", null, ChildStyle, 0, 0, 50, 50, holder, 0, 0, 0);
        using var bridged = Bridged.Showing(new Border());
        try
        {
            var node = bridged.Bridge.NodeFor(InteropPeer(native));
            var element = Com.Through<IRawElementProviderSimple>(node);
            var fragment = Com.Through<IRawElementProviderFragment>(node);

            Assert.IsInstanceOfType<HostedWindowNode>(node);
            Assert.AreEqual(ProviderOptions.ServerSideProvider | ProviderOptions.OverrideProvider, element.GetProviderOptions());
            Assert.IsNotNull(element.GetHostRawElementProvider());
            Assert.IsNull(element.GetPropertyValue((int)UiaProperty.Name));
            Assert.IsNull(element.GetPatternProvider((int)UiaPattern.Invoke));
            Assert.IsNull(fragment.Navigate(NavigateDirection.FirstChild));
            Assert.IsNull(fragment.GetFragmentRoot());
        }
        finally
        {
            DestroyWindow(holder);
        }
    });

    /// <summary>The peer Avalonia's <see cref="NativeControlHost"/> gives the native control it holds.</summary>
    private static AutomationPeer InteropPeer(nint nativeControl)
    {
        var type = typeof(NativeControlHost).Assembly.GetType("Avalonia.Controls.Automation.Peers.InteropAutomationPeer", throwOnError: true)!;
        return (AutomationPeer)Activator.CreateInstance(type, new PlatformHandle(nativeControl, "HWND"))!;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(int extendedStyle, string className, string? windowName, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);
}
