using Avalonia.Controls;
using Nexaflow.Features.SystemInfo.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.SystemInfo.Views;

/// <summary>Draws a <see cref="SystemInfoViewModel"/>: the device dashboard.</summary>
[ViewFor(typeof(SystemInfoViewModel))]
public partial class SystemInfoView : UserControl
{
    public SystemInfoView() => InitializeComponent();

    public SystemInfoView(SystemInfoViewModel model) : this() => DataContext = model;
}
