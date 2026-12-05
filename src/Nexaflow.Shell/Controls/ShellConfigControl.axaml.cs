using System.ComponentModel;

using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The Shell section of Options and the setup wizard, drawing a <see cref="ShellConfigViewModel"/>. The panel asks the page whether it
/// has changes and to apply them; both are the view-model's.
/// </summary>
[ViewFor(typeof(ShellConfigViewModel))]
public partial class ShellConfigControl : UserControl, ICustomConfigApply, IConfigChangeTracker
{
    private ShellConfigViewModel? _vm;

    public ShellConfigControl() => InitializeComponent();

    /// <summary>The page drawing <paramref name="model"/>, as the view registry makes it.</summary>
    internal ShellConfigControl(ShellConfigViewModel model) : this() => DataContext = model;

    public bool HasChanges => _vm?.HasChanges ?? false;

    public event EventHandler? HasChangesChanged;

    public void Apply() => _vm?.Apply();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnChoicesChanged;
        _vm = DataContext as ShellConfigViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnChoicesChanged;
        HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnChoicesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellConfigViewModel.HasChanges)) HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }
}
