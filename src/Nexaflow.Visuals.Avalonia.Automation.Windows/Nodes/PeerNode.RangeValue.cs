using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Uia = Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Avp = Avalonia.Automation.Provider;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode : Uia.IRangeValueProvider
{
    void Uia.IRangeValueProvider.SetValue(double value) =>
        UiDispatch.Run((Node: this, Value: value), static set => set.Node.Provider<Avp.IRangeValueProvider>().SetValue(set.Value));

    double Uia.IRangeValueProvider.GetValue() => UiDispatch.Read(this, static node => node.Provider<Avp.IRangeValueProvider>().Value);

    bool Uia.IRangeValueProvider.GetIsReadOnly() => UiDispatch.Read(this, static node => node.Provider<Avp.IRangeValueProvider>().IsReadOnly);

    double Uia.IRangeValueProvider.GetMaximum() => UiDispatch.Read(this, static node => node.Provider<Avp.IRangeValueProvider>().Maximum);

    double Uia.IRangeValueProvider.GetMinimum() => UiDispatch.Read(this, static node => node.Provider<Avp.IRangeValueProvider>().Minimum);

    /// <summary>The step the peer itself pages by.</summary>
    double Uia.IRangeValueProvider.GetLargeChange() => UiDispatch.Read(this, static node => node.Provider<Avp.IRangeValueProvider>().LargeChange);

    /// <summary>The step the peer itself nudges by.</summary>
    double Uia.IRangeValueProvider.GetSmallChange() => UiDispatch.Read(this, static node => node.Provider<Avp.IRangeValueProvider>().SmallChange);
}
