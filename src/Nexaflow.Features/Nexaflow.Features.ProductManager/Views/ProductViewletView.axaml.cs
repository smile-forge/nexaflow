using Avalonia.Controls;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>Draws a <see cref="ProductViewletViewModel"/>, reading the product again each time it is shown.</summary>
[ViewFor(typeof(ProductViewletViewModel))]
public partial class ProductViewletView : UserControl
{
    public ProductViewletView() => InitializeComponent();

    public ProductViewletView(ProductViewletViewModel model) : this()
    {
        DataContext = model;
        Loaded += (_, _) => model.Refresh();
    }
}
