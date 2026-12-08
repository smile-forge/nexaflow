using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Projects.Controls;

/// <summary>
/// Options → Projects, drawn over a <see cref="ProjectsConfigEditorViewModel"/> (marked as drawing <see cref="ProjectsConfig"/>,
/// so it replaces the default property grid). The Options panel's Save, its change and validity tracking, and the shell its
/// folder pickers open through are all the view-model's.
/// </summary>
[ViewFor(typeof(ProjectsConfig))]
public partial class ProjectsConfigEditorControl
    : UserControl, ICustomConfigApply, IConfigChangeTracker, IConfigValidation, IShellAware
{
    private readonly ProjectsConfigEditorViewModel? _model;

    public ProjectsConfigEditorControl() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>.</summary>
    public ProjectsConfigEditorControl(ProjectsConfig config) : this()
    {
        _model = new ProjectsConfigEditorViewModel(config);
        _model.Changed += (_, _) =>
        {
            HasChangesChanged?.Invoke(this, EventArgs.Empty);
            IsValidChanged?.Invoke(this, EventArgs.Empty);
        };
        DataContext = _model;
    }

    /// <summary>The Options and setup hosts hand over the shell, so the Browse buttons open its themed folder picker.</summary>
    public void AttachShell(IShellServices shell) => _model?.AttachShell(shell);

    public bool HasChanges => _model?.HasChanges ?? false;
    public bool IsValid => _model?.IsValid ?? true;

    public event EventHandler? HasChangesChanged;
    public event EventHandler? IsValidChanged;

    public void Apply() => _model?.Apply();
}
