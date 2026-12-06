using Avalonia.Controls;
using Nexaflow.Features.SystemInfo.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.SystemInfo.Views;

/// <summary>Draws a <see cref="EnvironmentVariablesViewModel"/>: the Environment Variables page.</summary>
[ViewFor(typeof(EnvironmentVariablesViewModel))]
public partial class EnvironmentVariablesView : UserControl
{
    public EnvironmentVariablesView() => InitializeComponent();

    public EnvironmentVariablesView(EnvironmentVariablesViewModel model) : this() => DataContext = model;
}
