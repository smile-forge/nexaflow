using System.ComponentModel;
using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.OneDrive.Services;
using Nexaflow.Features.OneDrive.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.OneDrive.Views;

/// <summary>
/// Options → OneDrive, drawn over a <see cref="OneDriveOptionsViewModel"/>, which is handed the shell for its folder picker.
/// </summary>
/// <remarks>
/// The Options panel makes this from the <i>live</i> config, so the editing happens on the view-model and reaches the config only
/// on Save.
/// </remarks>
[ViewFor(typeof(OneDriveConfig))]
public partial class OneDriveOptionsView : UserControl, ICustomConfigApply, IConfigChangeTracker, IShellAware
{
    private readonly OneDriveOptionsViewModel? _model;

    public OneDriveOptionsView() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>, listing what this machine has.</summary>
    public OneDriveOptionsView(OneDriveConfig config)
        : this(new OneDriveOptionsViewModel(config, new OneDriveDetector(new HkcuRegistryView()))) { }

    /// <summary>The page over <paramref name="model"/>.</summary>
    internal OneDriveOptionsView(OneDriveOptionsViewModel model) : this()
    {
        _model = model;
        _model.PropertyChanged += OnModelChanged;
        DataContext = _model;
    }

    public void AttachShell(IShellServices shell) => _model?.AttachShell(shell);

    public bool HasChanges => _model?.HasChanges ?? false;

    public event EventHandler? HasChangesChanged;

    public void Apply() => _model?.Apply();

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OneDriveOptionsViewModel.HasChanges)) HasChangesChanged?.Invoke(this, EventArgs.Empty);
    }
}
