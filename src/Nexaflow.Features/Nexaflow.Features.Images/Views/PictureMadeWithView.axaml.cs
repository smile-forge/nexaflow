using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

[ViewFor(typeof(PictureMadeWith))]
public partial class PictureMadeWithView : UserControl
{
    public PictureMadeWithView() => InitializeComponent();
}
