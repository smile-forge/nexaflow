using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// UI Automation's calls arrive on threads of its own; a peer is read only on Avalonia's UI thread. A call from elsewhere waits
/// for the UI thread to answer it, and a call already on the UI thread is answered where it stands, waiting on nothing.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public class ThreadingTests
{
    [TestMethod]
    public void ACallFromAnotherThread_IsAnsweredOnTheUiThread() => AvaloniaSession.RunPumping(async () =>
    {
        var witness = new Witness();
        using var bridged = Bridged.Showing(witness);
        var element = Com.Through<IRawElementProviderSimple>(bridged.NodeOf(witness));

        var (name, wasUiThread) = await Task.Run(() => (element.GetPropertyValue((int)UiaProperty.Name), Dispatcher.UIThread.CheckAccess()));

        Assert.AreEqual("witnessed", name);
        Assert.IsFalse(wasUiThread, "the call was made off the UI thread");
        Assert.AreEqual(true, witness.Peer.AskedOnUiThread);
    });

    [TestMethod]
    public void ACallOnTheUiThread_IsAnsweredInPlace() => AvaloniaSession.Run(() =>
    {
        var witness = new Witness();
        using var bridged = Bridged.Showing(witness);

        Assert.AreEqual("witnessed", Com.Through<IRawElementProviderSimple>(bridged.NodeOf(witness)).GetPropertyValue((int)UiaProperty.Name));
        Assert.AreEqual(true, witness.Peer.AskedOnUiThread);
    });

    [TestMethod]
    public void ARefusalFromAnotherThread_ArrivesAsUiAutomationsOwn() => AvaloniaSession.RunPumping(async () =>
    {
        var disabled = new Button { IsEnabled = false };
        using var bridged = Bridged.Showing(disabled);
        var invoke = Com.Through<IInvokeProvider>(bridged.NodeOf(disabled));

        var failure = await Task.Run(() => Com.FailureOf(invoke.Invoke));

        Assert.AreEqual(UiaErrors.ElementNotEnabled, failure);
    });

    /// <summary>A control whose peer notes which thread its name was asked on.</summary>
    private sealed class Witness : Control
    {
        public WitnessPeer Peer => (WitnessPeer)ControlAutomationPeer.CreatePeerForElement(this);

        protected override AutomationPeer OnCreateAutomationPeer() => new WitnessPeer(this);
    }

    private sealed class WitnessPeer(Control owner) : ControlAutomationPeer(owner)
    {
        public bool? AskedOnUiThread { get; private set; }

        protected override string GetNameCore()
        {
            AskedOnUiThread = Dispatcher.UIThread.CheckAccess();
            return "witnessed";
        }
    }
}
