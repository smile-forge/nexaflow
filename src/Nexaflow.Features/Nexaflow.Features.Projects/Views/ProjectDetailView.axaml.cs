using Avalonia;
using Avalonia.Controls;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Projects.Views;

/// <summary>Draws a <see cref="ProjectDetailViewModel"/>: a project's tab. Everything it shows and edits is bound; what is
/// here is the copy and the paste its text editors ask the page for, as IO.Documents writes a copy and reads a paste.</summary>
[ViewFor(typeof(ProjectDetailViewModel))]
public partial class ProjectDetailView : UserControl
{
    public ProjectDetailView() => InitializeComponent();

    public ProjectDetailView(ProjectDetailViewModel viewModel) : this()
    {
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        NexaTextSurface.AddPastingHandler(this, (_, e) => e.Pasted = ContentClipboard.ReadAsync(ClipboardRouter.ClipboardFor(this)));
        DataContext = viewModel;
    }

    /// <summary>On screen: the person is at the project, as they are not at one a conversation only has pinned.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as ProjectDetailViewModel)?.Arrive();
    }
}
