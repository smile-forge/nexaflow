using Avalonia.Controls;
using Nexaflow.Features.Compressed.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Compressed.Views;

/// <summary>
/// Draws a <see cref="CompressedViewModel"/>: the archive inspector. Everything on it binds — a row is opened by the grid's own
/// activation (a double-click or Enter), the password is typed into a bound box, and files dropped on the page reach the page's
/// view-model through the window's drop router — so nothing is held here.
/// </summary>
[ViewFor(typeof(CompressedViewModel))]
public partial class CompressedView : UserControl
{
    public CompressedView() => InitializeComponent();

    public CompressedView(CompressedViewModel model) : this() => DataContext = model;
}
