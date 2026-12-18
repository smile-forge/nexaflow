using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

/// <summary>The History page's filter bar and the entry shown's actions: bound to a <see cref="GenerationHistoryBrowser"/>.</summary>
[ViewFor(typeof(GenerationHistoryBrowser))]
public partial class GenerationHistoryView : UserControl
{
    public GenerationHistoryView() => InitializeComponent();
}
