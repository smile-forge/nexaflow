using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Shell.Lifetime;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Shell.Windows;

namespace Nexaflow.Shell.Services;

/// <summary><see cref="IFilePickers"/> drawn by Avalonia: the shell's themed picker windows, modal over the asking window — or, asked
/// with none, over the window in front — so each answers when it closes.</summary>
internal sealed class AvaloniaFilePickers(ShellLifetime lifetime) : IFilePickers
{
    public Task<string?> PickOpenFileAsync(IWindowHost? owner, WorkspaceRuntime workspace, IReadOnlyList<string>? extensions, string? initialPath)
        => FileBrowserWindow.PickAsync(OwnerOf(owner), initialPath, extensions, workspace);

    public Task<IReadOnlyList<string>> PickOpenFilesAsync(IWindowHost? owner, WorkspaceRuntime workspace, IReadOnlyList<string>? extensions, string? initialPath)
        => FileBrowserWindow.PickManyAsync(OwnerOf(owner), initialPath, extensions, workspace);

    public Task<string?> PickFolderAsync(IWindowHost? owner, WorkspaceRuntime workspace, string? initialPath)
        => FolderBrowserWindow.PickAsync(OwnerOf(owner), initialPath, workspace);

    public Task<string?> PickSaveFileAsync(IWindowHost? owner, WorkspaceRuntime workspace, string defaultFileName, IReadOnlyList<SaveFileType> types,
                                           string? initialPath, long bytes)
        => FileBrowserWindow.PickSaveAsync(OwnerOf(owner), defaultFileName, types, initialPath, bytes, workspace);

    /// <summary>The window a picker is modal over: the asking shell window's, or the one in front.</summary>
    private Window OwnerOf(IWindowHost? owner)
        => (owner as NexaWindowViewModel)?.Window ?? lifetime.DialogOwner;
}
