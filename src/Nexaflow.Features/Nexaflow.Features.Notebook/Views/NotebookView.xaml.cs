using System.Windows;
using System.Windows.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Notebook.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Visuals.Common.Viewing;
using Nexaflow.Visuals.Text.Surface;

namespace Nexaflow.Features.Notebook.Views;

/// <summary>The Notebook page: a vertical list of cells (markdown rendered, code syntax-highlighted) with a
/// code-structure outline on the right. Loads the notebook when shown.</summary>
[ViewFor(typeof(NotebookViewModel))]
public partial class NotebookView : UserControl
{
    private readonly NotebookViewModel _vm;

    public NotebookView(NotebookViewModel vm)
    {
        InitializeComponent();

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        _vm = vm;
        DataContext = vm;
        Loaded += OnLoaded;
        _vm.PropertyChanged += OnVmPropertyChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (!_vm.IsLoaded) await _vm.LoadAsync();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NotebookViewModel.ScrollToCellIndex)) ScrollToSearchHit();
    }

    /// <summary>Brings the search's current cell into view. The cell list isn't virtualized, so a container
    /// exists for every cell — but it is generated on layout, hence the Loaded-priority post rather than
    /// reading it straight away.</summary>
    private void ScrollToSearchHit()
    {
        var index = _vm.ScrollToCellIndex;
        if (index < 0) return;

        Dispatcher.InvokeAsync(() =>
        {
            if (CellList.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)
                container.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
