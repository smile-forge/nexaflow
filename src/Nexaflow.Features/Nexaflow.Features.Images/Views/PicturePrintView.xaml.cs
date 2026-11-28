using Nexaflow.Features.Images.ViewModels;
using System.Windows.Controls;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// Print, as the viewer and Artist both offer it: a toggle opening the print options, and from them the printer chosen and the
/// pages drawn from the picture at full size. Its DataContext is the page's <see cref="PicturePrinting"/>.
/// </summary>
public partial class PicturePrintView : UserControl
{
    public PicturePrintView() => InitializeComponent();
}
