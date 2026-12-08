using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Themes;

namespace Nexaflow.Shell.Windows;

/// <summary>
/// The shell's folder picker, over the shared file pane: This PC's places, the folder tree and the folders each holds, as far as the
/// caller's <see cref="FileReach"/> goes. The folder chosen is the one selected, or else the one the pane stands in.
/// </summary>
public partial class FolderBrowserWindow : Window
{
    private readonly PickerPane? _picker;

    /// <summary>The folder chosen, as the runtime names it; null until there is one.</summary>
    private string? _chosen;

    /// <summary>What the caller is answered with, once OK has been pressed.</summary>
    private string? _answer;

    public FolderBrowserWindow() => InitializeComponent();

    private FolderBrowserWindow(IFileSystems fileSystems, FileReach reach) : this()
    {
        ShellTextOptions.ApplyTo(this);
        _picker = new PickerPane(fileSystems, reach, PickerPane.NoFiles, _ => false);
        PaneView.DataContext = _picker.Pane;
        _picker.Pane.PropertyChanged          += OnPaneChanged;
        _picker.Pane.Location.PropertyChanged += OnPaneChanged;
    }

    /// <summary>Asks for a folder over <paramref name="owner"/>; the folder chosen, or null when cancelled.</summary>
    /// <param name="fileSystems">The runtime's file systems, which the picker browses.</param>
    /// <param name="initialPath">Where the pane opens; a file opens on its folder.</param>
    public static async Task<string?> PickAsync(Window owner, IFileSystems fileSystems, string? initialPath = null,
                                                FileReach reach = FileReach.Anywhere)
    {
        var picker = new FolderBrowserWindow(fileSystems, reach);
        // The dialog draws first and opens onto the folder after: reading the way there can take a moment.
        picker.Opened += async (_, _) =>
        {
            if (picker._picker is { } pane) await pane.StartAsync(initialPath);
        };
        return await picker.ShowDialog<bool>(owner) ? picker._answer : null;
    }

    /// <summary>The selection moved, or the pane went somewhere: a folder or a place selected is the choice, or else the folder the
    /// pane stands in — never home, which is no folder.</summary>
    private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_picker is null || e.PropertyName is not (nameof(FilePaneModel.Selection) or nameof(FilePaneLocation.Folder))) return;
        var pane = _picker.Pane;

        _chosen = pane.Selection is [{ } one] && (one.IsFolder || one.Place is not null) ? one.Path
                : pane.Selection.Count == 0 && !pane.IsHome                                ? pane.CurrentPath
                : null;

        SelectedPathText.Text = _chosen is { } chosen ? _picker.Shown(chosen) : string.Empty;
        OkButton.IsEnabled    = _chosen is not null;
    }

    private async void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (_picker is null || _chosen is not { } chosen) return;
        _answer = await _picker.AnswerAsync(chosen);
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
