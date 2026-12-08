using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Shell.Lifetime;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Shell.Windows;

namespace Nexaflow.Shell.Services;

/// <summary><see cref="IFilePickers"/> drawn by Avalonia: the shell's themed picker windows, modal over the asking window — or, asked
/// with none, over the window in front — so each answers when it closes.</summary>
internal sealed class AvaloniaFilePickers(ShellLifetime lifetime) : IFilePickers
{
    public Task<string?> PickOpenFileAsync(IWindowHost? owner, WorkspaceRuntime workspace, IReadOnlyList<string>? extensions, string? initialPath,
                                           FileReach reach)
        => FileBrowserWindow.PickAsync(OwnerOf(owner), workspace.ShellServices.FileSystems, initialPath, extensions, reach);

    public Task<IReadOnlyList<string>> PickOpenFilesAsync(IWindowHost? owner, WorkspaceRuntime workspace, IReadOnlyList<string>? extensions,
                                                          string? initialPath, FileReach reach)
        => FileBrowserWindow.PickManyAsync(OwnerOf(owner), workspace.ShellServices.FileSystems, initialPath, extensions, reach);

    public Task<string?> PickFolderAsync(IWindowHost? owner, WorkspaceRuntime workspace, string? initialPath, FileReach reach)
        => FolderBrowserWindow.PickAsync(OwnerOf(owner), workspace.ShellServices.FileSystems, initialPath, reach);

    public Task<string?> PickSaveFileAsync(IWindowHost? owner, WorkspaceRuntime workspace, string defaultFileName, IReadOnlyList<SaveFileType> types,
                                           string? initialPath, long bytes, FileReach reach)
        => FileBrowserWindow.PickSaveAsync(OwnerOf(owner), workspace.ShellServices.FileSystems, defaultFileName, types, initialPath, bytes, reach);

    /// <summary>The window a picker is modal over: the asking shell window's, or the one in front.</summary>
    private Window OwnerOf(IWindowHost? owner)
        => (owner as NexaWindowViewModel)?.Window ?? lifetime.DialogOwner;
}
