using Avalonia.Controls;
using Nexaflow.Features.SystemInfo.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.SystemInfo.Views;

/// <summary>Draws a <see cref="ServicesViewModel"/>: the Windows Services page.</summary>
[ViewFor(typeof(ServicesViewModel))]
public partial class ServicesView : UserControl
{
    public ServicesView() => InitializeComponent();

    public ServicesView(ServicesViewModel model) : this() => DataContext = model;
}
