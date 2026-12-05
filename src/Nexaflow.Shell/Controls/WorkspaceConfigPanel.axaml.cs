using Avalonia.Controls;

namespace Nexaflow.Shell.Controls;

/// <summary>A workspace's Configure panel: its sections down the left, the selected one's editor beside them, applied a section at a
/// time. Everything it does is <see cref="ViewModels.WorkspaceConfigViewModel"/>'s.</summary>
public partial class WorkspaceConfigPanel : UserControl
{
    public WorkspaceConfigPanel() => InitializeComponent();
}
