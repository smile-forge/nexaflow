using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;

namespace Nexaflow.Features.Images.Views;

/// <summary>Print, as the viewer and Artist both offer it: a toggle opening the print options, and from them the printer chosen and the pages drawn from the picture at full size. Bound to the page's <see cref="PicturePrinting"/>.</summary>
public partial class PicturePrintView : UserControl
{
    public PicturePrintView() => InitializeComponent();
}
