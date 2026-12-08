using Avalonia;
using Avalonia.Controls;
using Nexaflow.Features.Dotnet.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Dotnet.Views;

/// <summary>
/// Draws a <see cref="DotnetViewletViewModel"/>: the .NET folder viewlet's bar. Everything it shows and does is bound — the pickers
/// are menus over the view-model's choices, the counting dots a keyframe animation; what is here is the one thing only the view
/// knows, that the bar has left the window, which is the folder being left: a NuGet check not yet started is let go of then.
/// </summary>
[ViewFor(typeof(DotnetViewletViewModel))]
public partial class DotnetViewletView : UserControl
{
    private readonly DotnetViewletViewModel? _model;

    public DotnetViewletView() => InitializeComponent();

    internal DotnetViewletView(DotnetViewletViewModel model) : this()
    {
        _model      = model;
        DataContext = model;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _model?.CancelPending();
    }
}
