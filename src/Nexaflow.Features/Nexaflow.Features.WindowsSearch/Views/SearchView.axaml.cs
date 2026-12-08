using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.WindowsSearch.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.WindowsSearch.Views;

/// <summary>Draws a <see cref="SearchViewModel"/>: the Windows Search results page.</summary>
[ViewFor(typeof(SearchViewModel))]
public partial class SearchView : UserControl
{
    private readonly SearchViewModel? _model;

    public SearchView() => InitializeComponent();

    public SearchView(SearchViewModel model) : this()
    {
        _model = model;
        DataContext = model;
    }

    /// <summary>Runs the tab's search once it is first shown. Shown again — a tab switched back to — it keeps what it found,
    /// which the model decides rather than this view.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _ = _model?.RunFirstSearchAsync();
    }
}
