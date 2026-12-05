using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Common;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The AI ability grid: which provider's models each ability uses, in order. Draws the grid the workspace panel shares with its
/// local-model pages, or — on its own — the grid of an <see cref="AiConfig"/>. Its edits are the view-model's until applied.
/// </summary>
[ViewFor(typeof(AiAbilityGridViewModel))]
[ViewFor(typeof(AiConfig))]
public partial class AiAbilityGridControl : UserControl, ICustomConfigApply, IConfigChangeTracker
{
    private AiAbilityGridViewModel? _viewModel;

    public AiAbilityGridControl() => InitializeComponent();

    /// <summary>The ability grid of <paramref name="grid"/>, shared with the pages beside it.</summary>
    public AiAbilityGridControl(AiAbilityGridViewModel grid) : this() => DataContext = grid;

    /// <summary>The ability grid of <paramref name="config"/>, on its own.</summary>
    public AiAbilityGridControl(AiConfig config) : this() => DataContext = config;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // The workspace panel hands over the grid it shares with the local-model pages; on its own, the grid is the config's.
        var next = DataContext switch
        {
            AiAbilityGridViewModel shared => shared,
            AiConfig config               => new AiAbilityGridViewModel(config),
            _                             => null,
        };
        if (ReferenceEquals(next, _viewModel)) return;

        if (_viewModel is not null) _viewModel.PropertyChanged -= OnGridChanged;
        _viewModel = next;
        if (_viewModel is not null) _viewModel.PropertyChanged += OnGridChanged;
        if (DataContext is AiConfig) DataContext = _viewModel;
        HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Shown again, the page starts with its add panel closed.
        if (change.Property == IsVisibleProperty && IsVisible) _viewModel?.ResetAddPanel();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _viewModel?.ResetAddPanel();
    }

    private void OnGridChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AiAbilityGridViewModel.HasChanges)) HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Apply() => _viewModel?.Apply();

    public bool HasChanges => _viewModel?.HasChanges ?? false;

    public event EventHandler? HasChangesChanged;
}
