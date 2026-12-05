using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Views;

/// <summary>Draws a <see cref="PlaceholderViewModel"/>: a tab that only says why it is empty.</summary>
[ViewFor(typeof(PlaceholderViewModel))]
public partial class PlaceholderPage : UserControl
{
    public PlaceholderPage() => InitializeComponent();

    public PlaceholderPage(PlaceholderViewModel model) : this()
    {
        HeadlineText.Text = model.Headline;
        if (string.IsNullOrWhiteSpace(model.Detail)) return;
        DetailText.Text      = model.Detail;
        DetailText.IsVisible = true;
    }
}
