using Avalonia.Controls;

namespace Nexaflow.Features.WindowsFileSystem.Views;

/// <summary>
/// The operations panel that grows above the folder tree while a copy, move or delete is running. Purely a surface: the
/// debounce, the rows and the commands are <see cref="ViewModels.FileOperationsPanelViewModel"/>'s, which the browser
/// attaches while it is shown.
/// </summary>
public partial class FileOperationsPanel : UserControl
{
    public FileOperationsPanel() => InitializeComponent();
}
