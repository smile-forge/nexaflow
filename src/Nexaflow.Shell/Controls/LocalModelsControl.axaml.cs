using System.ComponentModel;

using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Shell.ViewModels;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The Local page: a model chosen for each job the models on this machine do. A choice takes effect at once, written into the
/// ability grid this page shares with the AI page, whose other edits apply with either page.
/// </summary>
public partial class LocalModelsControl : UserControl, ICustomConfigApply, IConfigChangeTracker
{
    private readonly AiAbilityGridViewModel _grid;

    /// <summary>For the XAML previewer, which constructs a page without a session.</summary>
    public LocalModelsControl() : this(null!, null!) { }

    public LocalModelsControl(LocalModelsViewModel viewModel, AiAbilityGridViewModel grid)
    {
        InitializeComponent();
        DataContext = viewModel;
        _grid       = grid;
        if (grid is not null) grid.PropertyChanged += OnGridChanged;
    }

    private void OnGridChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AiAbilityGridViewModel.HasChanges)) HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Apply() => _grid.Apply();

    public bool HasChanges => _grid.HasChanges;

    public event EventHandler? HasChangesChanged;
}
