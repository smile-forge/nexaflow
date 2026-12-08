using Avalonia.Controls;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Projects.Views;

/// <summary>Draws a <see cref="BacklogStatusViewletViewModel"/>: the backlog bar over a project folder. Everything it shows is bound.</summary>
[ViewFor(typeof(BacklogStatusViewletViewModel))]
public partial class BacklogStatusViewletView : UserControl
{
    public BacklogStatusViewletView() => InitializeComponent();

    public BacklogStatusViewletView(BacklogStatusViewletViewModel model) : this() => DataContext = model;
}
