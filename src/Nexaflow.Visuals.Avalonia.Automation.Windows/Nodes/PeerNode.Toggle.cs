using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Avp = Avalonia.Automation.Provider;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.IToggleProvider
{
    void Uia.IToggleProvider.Toggle() => UiDispatch.Run(this, static node => node.Provider<Avp.IToggleProvider>().Toggle());

    /// <summary>On, off or neither — UI Automation's and Avalonia's toggle states are numbered alike.</summary>
    int Uia.IToggleProvider.GetToggleState() => UiDispatch.Read(this, static node => (int)node.Provider<Avp.IToggleProvider>().ToggleState);
}
