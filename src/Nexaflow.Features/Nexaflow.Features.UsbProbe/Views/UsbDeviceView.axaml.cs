using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.UsbProbe.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.Views;

/// <summary>
/// Draws a <see cref="UsbDeviceViewModel"/>: one device's page. What it holds here is only when the page is on screen — tools
/// run only where they can be seen — and that the device is read the first time it is.
/// <para>
/// Made once for its page and kept until the page closes, when the view-model — and every tool open on it — is let go.
/// </para>
/// </summary>
[ViewFor(typeof(UsbDeviceViewModel))]
public partial class UsbDeviceView : UserControl, IDisposable
{
    readonly UsbDeviceViewModel? _model;

    public UsbDeviceView() => InitializeComponent();

    public UsbDeviceView(UsbDeviceViewModel model) : this()
    {
        _model = model;
        DataContext = model;
    }

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is null) return;
        _model.SetPageShown(true);
        await _model.StartAsync();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _model?.SetPageShown(false);
    }

    /// <summary>The page closed: its tools stop and the view-model lets go of the inventory.</summary>
    public void Dispose()
    {
        _model?.Dispose();
        GC.SuppressFinalize(this);
    }
}
