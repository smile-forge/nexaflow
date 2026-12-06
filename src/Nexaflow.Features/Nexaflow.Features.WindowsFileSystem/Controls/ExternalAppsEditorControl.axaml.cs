using System.ComponentModel;
using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>Options → External Apps, drawn over an <see cref="ExternalAppsEditorViewModel"/>, which is handed the shell for
/// its pickers and its confirmation.</summary>
[ViewFor(typeof(ExternalAppsConfig))]
public partial class ExternalAppsEditorControl : UserControl, ICustomConfigApply, IConfigChangeTracker, IConfigValidation, IShellAware
{
    private readonly ExternalAppsEditorViewModel? _model;

    public ExternalAppsEditorControl() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>.</summary>
    public ExternalAppsEditorControl(ExternalAppsConfig config) : this()
    {
        _model = new ExternalAppsEditorViewModel(config);
        _model.PropertyChanged += OnModelChanged;
        _model.ValidityChanged += (_, _) => IsValidChanged?.Invoke(this, EventArgs.Empty);
        DataContext = _model;
    }

    public void AttachShell(IShellServices shell) => _model?.AttachShell(shell);

    public bool HasChanges => _model?.HasChanges ?? false;
    public bool IsValid => _model?.IsValid ?? true;

    public event EventHandler? HasChangesChanged;
    public event EventHandler? IsValidChanged;

    public void Apply() => _model?.Apply();

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ExternalAppsEditorViewModel.HasChanges):
                HasChangesChanged?.Invoke(this, EventArgs.Empty);
                break;
            case nameof(ExternalAppsEditorViewModel.IsImporting):
                Classes.Set("importing", _model?.IsImporting == true);
                break;
        }
    }
}
