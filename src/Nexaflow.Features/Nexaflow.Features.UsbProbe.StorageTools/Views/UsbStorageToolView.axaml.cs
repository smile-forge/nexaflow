using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.StorageTools.Views;

/// <summary>Draws a <see cref="UsbStorageTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(UsbStorageTool))]
public partial class UsbStorageToolView : UserControl
{
    public UsbStorageToolView() => InitializeComponent();

    public UsbStorageToolView(UsbStorageTool tool) : this() => DataContext = tool;
}
