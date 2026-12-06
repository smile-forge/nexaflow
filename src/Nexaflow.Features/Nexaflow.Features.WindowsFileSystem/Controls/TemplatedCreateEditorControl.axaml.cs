using System.ComponentModel;
using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>Options → Templates, drawn over a <see cref="TemplatedCreateEditorViewModel"/>, which is handed the shell for
/// its file picker.</summary>
[ViewFor(typeof(TemplatedCreateConfig))]
public partial class TemplatedCreateEditorControl : UserControl, ICustomConfigApply, IConfigChangeTracker, IShellAware
{
    private readonly TemplatedCreateEditorViewModel? _model;

    public TemplatedCreateEditorControl() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>.</summary>
    public TemplatedCreateEditorControl(TemplatedCreateConfig config) : this()
    {
        _model = new TemplatedCreateEditorViewModel(config);
        _model.PropertyChanged += OnModelChanged;
        DataContext = _model;
    }

    public void AttachShell(IShellServices shell) => _model?.AttachShell(shell);

    public bool HasChanges => _model?.HasChanges ?? false;

    public event EventHandler? HasChangesChanged;

    public void Apply() => _model?.Apply();

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TemplatedCreateEditorViewModel.HasChanges))
            HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }
}
