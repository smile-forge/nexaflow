using Avalonia.Controls;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Wsl.Controls;

/// <summary>
/// The WSL shell's remote in the shell chrome while its tab is out of sight (<see cref="WslShellRemote"/>): bound to the page's own
/// view-model, so it shows what the page knows and drives the same commands.
/// </summary>
[ViewFor(typeof(WslShellRemote))]
public partial class WslShellRemoteControl : UserControl
{
    public WslShellRemoteControl() => InitializeComponent();

    public WslShellRemoteControl(WslShellRemote remote) : this() => DataContext = remote.Shell;
}
