using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Avp = Avalonia.Automation.Provider;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.IValueProvider
{
    void Uia.IValueProvider.SetValue(string? value) =>
        UiDispatch.Run((Node: this, Value: value), static set => set.Node.Provider<Avp.IValueProvider>().SetValue(set.Value));

    string? Uia.IValueProvider.GetValue() => UiDispatch.Read(this, static node => node.Provider<Avp.IValueProvider>().Value);

    bool Uia.IValueProvider.GetIsReadOnly() => UiDispatch.Read(this, static node => node.Provider<Avp.IValueProvider>().IsReadOnly);
}
