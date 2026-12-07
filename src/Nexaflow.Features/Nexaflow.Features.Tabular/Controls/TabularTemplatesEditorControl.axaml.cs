using System.ComponentModel;
using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Tabular.Templates;
using Nexaflow.Features.Tabular.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Tabular.Controls;

/// <summary>
/// Options → Tabular Templates, drawn over a <see cref="TabularTemplatesEditorViewModel"/>: the saved templates renamed in place or removed,
/// written into <see cref="TabularTemplatesConfig"/> on <see cref="Apply"/> (Options' Save).
/// </summary>
[ViewFor(typeof(TabularTemplatesConfig))]
public partial class TabularTemplatesEditorControl : UserControl, ICustomConfigApply, IConfigChangeTracker
{
    private readonly TabularTemplatesEditorViewModel? _model;

    public TabularTemplatesEditorControl() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>.</summary>
    public TabularTemplatesEditorControl(TabularTemplatesConfig config) : this()
    {
        _model = new TabularTemplatesEditorViewModel(config);
        _model.PropertyChanged += OnModelChanged;
        DataContext = _model;
    }

    public bool HasChanges => _model?.HasChanges ?? false;

    public event EventHandler? HasChangesChanged;

    public void Apply() => _model?.Apply();

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabularTemplatesEditorViewModel.HasChanges)) HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }
}
