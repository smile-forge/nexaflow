using System.Runtime.InteropServices;
using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// A bridge's beginning and end: installed only where there is a window procedure to answer from, answering UI Automation's
/// request for the root from inside that procedure, and coming apart when the window goes — its hook off, every element let go
/// and disconnected, and any element still held saying it is gone.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public partial class LifetimeTests
{
    [TestMethod]
    public void Installing_NeedsAWin32Window() => AvaloniaSession.Run(() =>
    {
        var window = new Window();
        window.Show();
        try
        {
            Assert.ThrowsExactly<PlatformNotSupportedException>(() => AutomationBridge.Install(window));
            Assert.IsFalse(AutomationBridge.IsInstalled(window));
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    public void Releasing_LetsEveryElementGo_AndDisconnectsIt_OnceTheClosingCallHasReturned() => AvaloniaSession.Run(() =>
    {
        var button = new Button();
        var bridged = Bridged.Showing(button);
        var element = Com.Through<IRawElementProviderSimple>(bridged.NodeOf(button));
        var root = bridged.Bridge.Root;

        bridged.Dispose();

        // Gone at once to whoever asks — but UI Automation is told only once the call that closed the window has returned: a window can
        // close inside a call another process waits on, a drop dragged in from it, and telling UI Automation reaches back to that process.
        Assert.IsTrue(bridged.Bridge.IsReleased);
        Assert.IsTrue(root.IsReleased);
        Assert.AreEqual(UiaErrors.ElementNotAvailable, Com.FailureOf(() => element.GetPropertyValue((int)UiaProperty.Name)));
        Assert.IsFalse(bridged.Events.Heard.Any(heard => heard.Kind == "disconnect"), "not inside the call that closed it");

        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var disconnected = bridged.Events.Heard.Where(heard => heard.Kind == "disconnect").Select(heard => heard.Node).ToList();
        CollectionAssert.Contains(disconnected, bridged.Bridge.Root, "and then every element is disconnected");
    });

    [TestMethod]
    public void TheHook_AnswersForTheRoot_AndComesOffWhenTheWindowIsDestroyed() => AvaloniaSession.Run(() =>
    {
        using var bridged = Bridged.Showing(new Button());
        var hwnd = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 10, 10, 0, 0, 0, 0);
        Assert.AreNotEqual(0, hwnd, "a native window to hook");

        var destroyed = 0;
        var hook = WindowHook.Attach(hwnd, bridged.Bridge, () => destroyed++);

        Assert.AreNotEqual(0, SendMessageW(hwnd, WindowApi.GetObjectMessage, 0, UiaCore.RootObjectId), "UI Automation was handed the root");
        Assert.AreEqual(0, SendMessageW(hwnd, WindowApi.GetObjectMessage, 0, -4), "MSAA's client object is the window's own business");
        Assert.IsTrue(hook.IsAttached);

        Assert.IsTrue(DestroyWindow(hwnd));

        Assert.IsFalse(hook.IsAttached);
        Assert.AreEqual(1, destroyed);
    });

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(int extendedStyle, string className, string? windowName, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);
}
