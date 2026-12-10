using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.UsbProbe.ViewModels;
using Nexaflow.IO.Usb.Naming;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.Views;

/// <summary>Options → USB: keeping device names current.</summary>
/// <remarks>
/// The Options panel makes this from the <i>live</i> config, so the editing happens on a <see cref="UsbProbeOptionsModel"/>
/// of its own — the view's DataContext — and reaches the config only on Save.
/// </remarks>
[ViewFor(typeof(UsbProbeConfig))]
public partial class UsbProbeOptionsView : UserControl, ICustomConfigApply, IConfigChangeTracker
{
    private readonly UsbProbeOptionsModel? _model;

    public UsbProbeOptionsView() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>.</summary>
    public UsbProbeOptionsView(UsbProbeConfig config) : this()
    {
        _model = new UsbProbeOptionsModel(config, UsbIdsStore.ForUser);
        _model.Changed += (_, _) => HasChangesChanged?.Invoke(this, EventArgs.Empty);
        DataContext = _model;
    }

    public bool HasChanges => _model?.HasChanges ?? false;

    public event EventHandler? HasChangesChanged;

    public void Apply() => _model?.Apply();
}
