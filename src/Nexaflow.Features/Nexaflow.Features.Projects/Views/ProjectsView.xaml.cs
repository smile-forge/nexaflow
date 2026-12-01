using System.Windows.Controls;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Visuals.Common.Viewing;
using Nexaflow.Visuals.Text.Surface;

namespace Nexaflow.Features.Projects.Views;

[ViewFor(typeof(ProjectsViewModel))]
public partial class ProjectsView : UserControl
{
    public ProjectsView(ProjectsViewModel viewModel)
    {
        InitializeComponent();

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        DataContext = viewModel;
    }
}
