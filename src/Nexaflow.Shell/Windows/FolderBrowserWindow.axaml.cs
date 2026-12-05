using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Themes;
using Nexaflow.Visuals.Avalonia.Common.Layout;

namespace Nexaflow.Shell.Windows;

/// <summary>The shell's themed folder picker: This PC's places as a tree, read as each folder is opened.</summary>
public partial class FolderBrowserWindow : Window
{
    private readonly FolderBrowserViewModel _viewModel;

    /// <summary>The folder chosen; null until one is.</summary>
    public string? SelectedPath { get; private set; }

    public FolderBrowserWindow() : this(null) { }

    public FolderBrowserWindow(WorkspaceRuntime? workspace)
    {
        InitializeComponent();
        ShellTextOptions.ApplyTo(this);
        DataContext = _viewModel = new FolderBrowserViewModel(workspace);
    }

    /// <summary>Asks for a folder over <paramref name="owner"/>; the folder chosen, or null when cancelled.</summary>
    /// <param name="initialPath">Where the tree opens; a file opens on its folder.</param>
    /// <param name="workspace">The runtime whose providers list the places; none lists nothing.</param>
    public static async Task<string?> PickAsync(Window owner, string? initialPath = null, WorkspaceRuntime? workspace = null)
    {
        var picker = new FolderBrowserWindow(workspace);
        // The dialog draws first and opens onto the folder after: reading the way there can take a moment.
        picker.Opened += async (_, _) => await picker.NavigateToAsync(initialPath);
        return await picker.ShowDialog<bool>(owner) ? picker.SelectedPath : null;
    }

    /// <summary>Opens the tree down to <paramref name="initialPath"/>, selects it and scrolls it into view.</summary>
    private async Task NavigateToAsync(string? initialPath)
    {
        if (string.IsNullOrEmpty(initialPath)) return;
        try
        {
            if (File.Exists(initialPath)) initialPath = Path.GetDirectoryName(initialPath);
            if (string.IsNullOrEmpty(initialPath)) return;
            initialPath = Path.GetFullPath(initialPath);
        }
        catch { return; }

        var root = Path.GetPathRoot(initialPath)?.TrimEnd('\\');
        var node = _viewModel.Roots.FirstOrDefault(r => string.Equals(r.FullPath.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase));
        if (node is null) return;

        await node.LoadAsync();
        node.IsExpanded = true;
        var trail = new List<object> { node };

        var relative = Path.GetRelativePath(node.FullPath, initialPath);
        if (relative is not "." and not "")
        {
            foreach (var segment in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                var child = node.Children.FirstOrDefault(c => string.Equals(c.DisplayName, segment, StringComparison.OrdinalIgnoreCase));
                if (child is null) break;
                await child.LoadAsync();
                child.IsExpanded = true;
                node = child;
                trail.Add(child);
            }
        }

        // The reader may have closed the dialog while the way was being read.
        if (!IsVisible) return;

        node.IsSelected = true;
        VirtualTreeScroll.BringIntoView(FolderTree, trail);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        SelectedPath          = FolderTree.SelectedItem is FolderNodeViewModel { FullPath.Length: > 0 } node ? node.FullPath : null;
        SelectedPathText.Text = SelectedPath ?? string.Empty;
        OkButton.IsEnabled    = SelectedPath is not null;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
