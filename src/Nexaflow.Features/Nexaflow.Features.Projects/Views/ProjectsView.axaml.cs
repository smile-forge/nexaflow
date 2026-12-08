using Avalonia.Controls;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Projects.Views;

/// <summary>Draws a <see cref="ProjectsViewModel"/>: the Projects page. Everything it shows is bound; what is here is the
/// copy its summary pane asks the page for, placed as IO.Documents writes a copy.</summary>
[ViewFor(typeof(ProjectsViewModel))]
public partial class ProjectsView : UserControl
{
    public ProjectsView() => InitializeComponent();

    public ProjectsView(ProjectsViewModel viewModel) : this()
    {
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        DataContext = viewModel;
    }
}
