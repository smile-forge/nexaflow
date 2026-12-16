using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Themes.Simple;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;
using Avalonia.Headless;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// A shown window, bridged as <c>AutomationBridge.Install</c> bridges one but with no window procedure to hook — the headless
/// platform has none — and telling a <see cref="RecordedEvents"/> rather than UIAutomationCore. On the UI thread.
/// </summary>
internal sealed class Bridged : IDisposable
{
    private Bridged(Window window)
    {
        Window = window;
        Events = new RecordedEvents();
        window.Show();
        Settle();
        Bridge = new BridgedWindow(window, Events, 0);
    }

    public Window Window { get; }

    public RecordedEvents Events { get; }

    public BridgedWindow Bridge { get; }

    /// <summary>A plain window showing <paramref name="content"/>.</summary>
    public static Bridged Showing(Control content, double width = 400, double height = 300) =>
        new(new Window { Width = width, Height = height, Content = content });

    /// <summary>A window showing <paramref name="content"/> with a real theme, for controls that need their templates.</summary>
    public static Bridged Themed(Control content, double width = 400, double height = 300)
    {
        var window = new Window { Width = width, Height = height };
        window.Styles.Add(new SimpleTheme());
        window.Content = content;
        return new Bridged(window);
    }

    /// <summary>The element standing for <paramref name="control"/>.</summary>
    public ElementNode NodeOf(Control control) => Bridge.NodeFor(ControlAutomationPeer.CreatePeerForElement(control));

    /// <summary>The element standing for <paramref name="control"/>, as an ordinary peer's.</summary>
    public PeerNode PeerNodeOf(Control control) => (PeerNode)NodeOf(control);

    /// <summary>
    /// Lays the window out, runs what that queued, and renders a frame — what is at a point is asked of what was last drawn.
    /// </summary>
    public void Settle()
    {
        Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Window.CaptureRenderedFrame()?.Dispose();
    }

    public void Dispose()
    {
        Bridge.Release();
        Window.Close();
    }
}
