using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Console.Controls;

/// <summary>Configure → Console, drawn over a <see cref="ConsoleEnvironmentsEditorViewModel"/>; the panel's Save and its change and
/// validity tracking are the view-model's, and the window's shell is handed on to it for its file picker.</summary>
[ViewFor(typeof(ConsoleConfig))]
public partial class ConsoleEnvironmentsEditorControl : UserControl, ICustomConfigApply, IConfigChangeTracker, IConfigValidation, IShellAware
{
    private readonly ConsoleEnvironmentsEditorViewModel? _model;

    public ConsoleEnvironmentsEditorControl() => InitializeComponent();

    /// <summary>The panel editing <paramref name="config"/>.</summary>
    public ConsoleEnvironmentsEditorControl(ConsoleConfig config) : this()
    {
        _model = new ConsoleEnvironmentsEditorViewModel(config);
        _model.Changed += (_, _) =>
        {
            HasChangesChanged?.Invoke(this, EventArgs.Empty);
            IsValidChanged?.Invoke(this, EventArgs.Empty);
        };
        DataContext = _model;
    }

    public void AttachShell(IShellServices shell) => _model?.AttachShell(shell);

    public bool HasChanges => _model?.HasChanges ?? false;

    public bool IsValid => _model?.IsValid ?? true;

    public event EventHandler? HasChangesChanged;

    public event EventHandler? IsValidChanged;

    public void Apply() => _model?.Apply();
}
