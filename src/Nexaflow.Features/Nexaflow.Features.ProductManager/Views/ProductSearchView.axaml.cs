using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>Draws a <see cref="ProductSearchViewModel"/>: the graph search results page. Everything it shows is bound; it runs
/// the query the page was opened with once the page is first shown.</summary>
[ViewFor(typeof(ProductSearchViewModel))]
public partial class ProductSearchView : UserControl
{
    public ProductSearchView() => InitializeComponent();

    public ProductSearchView(ProductSearchViewModel model) : this()
    {
        DataContext = model;
        Loaded += OnFirstLoaded;
    }

    private async void OnFirstLoaded(object? sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        if (DataContext is ProductSearchViewModel model) await model.SearchOnFirstShowAsync();
    }
}
