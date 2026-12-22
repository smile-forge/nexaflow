using Avalonia.Controls;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Projects.Controls;

/// <summary>Draws a <see cref="TaskRemote"/> in the window's status area.</summary>
[ViewFor(typeof(TaskRemote))]
public partial class TaskRemoteControl : UserControl
{
    public TaskRemoteControl() => InitializeComponent();

    public TaskRemoteControl(TaskRemote remote) : this() => DataContext = remote;
}
