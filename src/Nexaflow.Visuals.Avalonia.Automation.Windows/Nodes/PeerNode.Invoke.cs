using Avalonia.Automation;
using Avalonia.Threading;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Avp = Avalonia.Automation.Provider;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.IInvokeProvider
{
    /// <summary>
    /// Presses the element — later, not now. UI Automation requires Invoke to return at once, since what it starts may be a
    /// modal dialog its caller would otherwise wait out; so whether it can be pressed is answered now, and the press itself is
    /// queued on the UI thread with input's priority. An element disabled by the time the press is made is not pressed.
    /// </summary>
    void Uia.IInvokeProvider.Invoke()
    {
        var press = UiDispatch.Read(this, static node =>
        {
            var provider = node.Provider<Avp.IInvokeProvider>();
            return node.Peer.IsEnabled() ? provider : throw UiaErrors.NotEnabled("A disabled element cannot be pressed.");
        });

        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                press.Invoke();
            }
            catch (ElementNotEnabledException)
            {
            }
        }, DispatcherPriority.Input);
    }
}
