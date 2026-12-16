using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Avp = Avalonia.Automation.Provider;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.IExpandCollapseProvider
{
    void Uia.IExpandCollapseProvider.Expand() => UiDispatch.Run(this, static node => node.Provider<Avp.IExpandCollapseProvider>().Expand());

    void Uia.IExpandCollapseProvider.Collapse() => UiDispatch.Run(this, static node => node.Provider<Avp.IExpandCollapseProvider>().Collapse());

    int Uia.IExpandCollapseProvider.GetExpandCollapseState() =>
        UiDispatch.Read(this, static node => UiaTranslation.ExpandCollapseState(node.Provider<Avp.IExpandCollapseProvider>().ExpandCollapseState));
}
