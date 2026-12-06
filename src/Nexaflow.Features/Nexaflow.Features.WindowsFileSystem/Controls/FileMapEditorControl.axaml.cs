using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>Options → File Type Actions, drawn over a <see cref="FileMapEditorViewModel"/>; the Options panel's Save and
/// its change and validity tracking are the view-model's.</summary>
[ViewFor(typeof(FileMapConfig))]
public partial class FileMapEditorControl : UserControl, ICustomConfigApply, IConfigChangeTracker, IConfigValidation
{
    private readonly FileMapEditorViewModel? _model;

    public FileMapEditorControl() => InitializeComponent();

    /// <summary>The Options page editing the file map.</summary>
    public FileMapEditorControl(FileMapConfig config) : this()
    {
        _model = new FileMapEditorViewModel(FileMapManager.Instance);
        _model.Changed += (_, _) =>
        {
            HasChangesChanged?.Invoke(this, EventArgs.Empty);
            IsValidChanged?.Invoke(this, EventArgs.Empty);
        };
        _model.Load();
        DataContext = _model;
    }

    public bool HasChanges => _model?.HasChanges ?? false;
    public bool IsValid => _model?.IsValid ?? true;

    public event EventHandler? HasChangesChanged;
    public event EventHandler? IsValidChanged;

    public void Apply() => _model?.Apply();
}
