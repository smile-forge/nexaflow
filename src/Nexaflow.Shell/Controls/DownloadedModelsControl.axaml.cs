using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Common;
using Nexaflow.Shell.ViewModels;

namespace Nexaflow.Shell.Controls;

/// <summary>The page of models on this machine's disk: deleting acts at once, so there is never anything to apply. Each time it is
/// shown it reads the disk again.</summary>
public partial class DownloadedModelsControl : UserControl, IConfigChangeTracker
{
    private readonly DownloadedModelsViewModel _viewModel;

    /// <summary>For the XAML previewer, which constructs a page without a session.</summary>
    public DownloadedModelsControl() : this(null!) { }

    public DownloadedModelsControl(DownloadedModelsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _viewModel?.Refresh();
    }

    public bool HasChanges => false;

    public event EventHandler? HasChangesChanged { add { } remove { } }
}
