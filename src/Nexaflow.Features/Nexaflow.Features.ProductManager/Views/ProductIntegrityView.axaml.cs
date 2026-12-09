using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>
/// Draws a <see cref="ProductIntegrityViewModel"/>: the Integrity page. Everything it shows is bound; what is here is the
/// pickers' lists — one per page, over the page's model, closed once something is picked in them. Kept until the page closes,
/// when it lets go of the view-model.
/// </summary>
[ViewFor(typeof(ProductIntegrityViewModel))]
public partial class ProductIntegrityView : UserControl, IDisposable
{
    private ProductIntegrityViewModel? _model;

    public ProductIntegrityView() => InitializeComponent();

    public ProductIntegrityView(ProductIntegrityViewModel model) : this() => DataContext = model;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _model = DataContext as ProductIntegrityViewModel;
        foreach (var key in new[] { "TargetPicker", "MovedFilePicker" })
            if (Resources[key] is Flyout { Content: Control list }) list.DataContext = _model;
    }

    /// <summary>A target picked: its binding already filled the row's fields; the list's work is done.</summary>
    private void Picked(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0) Close(sender);
    }

    /// <summary>A moved file picked: the row is pointed at it, and its targets come with it.</summary>
    private void MovedFile_Picked(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0 || e.AddedItems[0] is not string relative) return;
        _model?.UseSuggestionCommand.Execute(relative);
        if (sender is ListBox list) list.SelectedItem = null;   // the same file can be picked again for another row
        Close(sender);
    }

    private void Close(object? sender)
    {
        foreach (var key in new[] { "TargetPicker", "MovedFilePicker" })
            if (Resources[key] is Flyout { Content: var content } flyout && ReferenceEquals(content, sender)) flyout.Hide();
    }

    /// <summary>The page closed: the view-model lets go of its watch and its share of the product.</summary>
    public void Dispose()
    {
        _model?.Dispose();
        _model = null;
    }
}
