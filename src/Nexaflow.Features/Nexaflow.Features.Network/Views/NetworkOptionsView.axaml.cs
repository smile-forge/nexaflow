using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Network.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Network.Views;

/// <summary>
/// Options → Network: the guard's kill switch, which adapters are used, which networks an address sweep may run on, and one
/// run's ceilings.
/// </summary>
/// <remarks>
/// The Options panel makes this from the <i>live</i> config, so the editing happens on a <see cref="NetworkOptionsModel"/>
/// of its own — the view's DataContext — and reaches the config only on Save.
/// </remarks>
[ViewFor(typeof(NetworkConfig))]
public partial class NetworkOptionsView : UserControl, ICustomConfigApply, IConfigChangeTracker, IConfigValidation
{
    private readonly NetworkOptionsModel? _model;

    public NetworkOptionsView() => InitializeComponent();

    /// <summary>The Options page editing <paramref name="config"/>.</summary>
    public NetworkOptionsView(NetworkConfig config) : this()
    {
        _model = NetworkOptionsModel.OnThisMachine(config);
        _model.Changed += (_, _) =>
        {
            HasChangesChanged?.Invoke(this, EventArgs.Empty);
            IsValidChanged?.Invoke(this, EventArgs.Empty);
        };
        DataContext = _model;
    }

    public bool HasChanges => _model?.HasChanges ?? false;
    public bool IsValid => _model?.IsValid ?? true;

    public event EventHandler? HasChangesChanged;
    public event EventHandler? IsValidChanged;

    public void Apply() => _model?.Apply();
}
