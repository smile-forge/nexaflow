using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Interaction;
using Nexaflow.IO.Terminal;

namespace Nexaflow.Features.Wsl.ViewModels;

// ── Moving files between this PC and the distro ───────────────────────────────
//
// What a Windows person does with files, done here as they would expect: files dropped on the Files panel, pasted into it, or picked
// from this PC are copied into the shell's folder; a file of the panel is copied out to a folder of this PC, or onto the clipboard for
// Explorer to paste. Each copy is the workspace's job (DistroCopy), so it carries on while the person goes elsewhere.
public sealed partial class WslShellViewModel
{
    /// <summary>Whether <paramref name="payload"/> carries files to copy into the shell's folder.</summary>
    public bool CanCopyIn(IDragPayload payload) => payload.FilesOnDisk().Count > 0;

    /// <summary>The files <paramref name="payload"/> carries, copied into the shell's folder.</summary>
    public void CopyIn(IDragPayload payload) => CopyIn(payload.FilesOnDisk());

    /// <summary><paramref name="sources"/> — files and folders of this PC, or anywhere the file system reaches — copied into the shell's
    /// folder; the Files panel lists them once they are there.</summary>
    public void CopyIn(IReadOnlyList<string> sources)
    {
        if (sources.Count == 0) return;
        _shell.StartWorkspaceJob(new DistroCopy(_shell, _session.Route.Files, sources, CurrentPath, ShownPath, Tab,
                                                landed: () => _ = _shell.RunOnUiAsync(RefreshFiles)));
    }

    /// <summary>Files picked from this PC, copied into the shell's folder.</summary>
    [RelayCommand]
    private async Task CopyFromWindows()
    {
        if (await _shell.PickOpenFilesAsync() is { Count: > 0 } picked) CopyIn(picked);
    }

    /// <summary>Whether the clipboard holds files — copied in Explorer, say — to paste into the shell's folder.</summary>
    public bool ClipboardHasFiles => _shell.Clipboard.Kinds.Contains(DragKinds.Files) == true;

    private void OnClipboardKindsChanged(object? sender, EventArgs e) => _ = _shell.RunOnUiAsync(() =>
    {
        if (!_disposed) OnPropertyChanged(nameof(ClipboardHasFiles));
    });

    /// <summary>The files on the clipboard, copied into the shell's folder.</summary>
    [RelayCommand]
    private async Task PasteFiles()
    {
        var payload = await _shell.Clipboard.ReadAsync([DragKinds.Files]);
        CopyIn(payload);
    }

    /// <summary>An entry of the Files panel, opened: a folder is changed into; a file opens in Nexaflow's viewer for it.</summary>
    [RelayCommand]
    private void OpenEntry(TerminalFsEntry? entry)
    {
        if (entry is null) return;
        if (entry.IsDirectory) NavigateInto(entry);
        else _shell.HandleObject(new FileViewRequest(entry.FullPath));
    }

    /// <summary>An entry of the Files panel, copied to a folder of this PC the person picks.</summary>
    [RelayCommand]
    private async Task CopyToWindows(TerminalFsEntry? entry)
    {
        if (entry is null || await _shell.PickFolderAsync() is not { Length: > 0 } folder) return;
        _shell.StartWorkspaceJob(new DistroCopy(_shell, _session.Route.Files, [entry.FullPath], folder, folder, Tab));
    }

    /// <summary>An entry of the Files panel put on the clipboard as a file — by its <c>\\wsl.localhost</c> path — for Explorer, or any
    /// program, to paste.</summary>
    [RelayCommand]
    private async Task CopyEntry(TerminalFsEntry? entry)
    {
        if (entry is null) return;
        await _shell.Clipboard.WriteAsync(ComposedPayload.OfFiles([WindowsPathOf(entry)], cut: false));
    }

    /// <summary>The shell's folder, opened in the file browser — the distro's folder, browsed as any other.</summary>
    [RelayCommand]
    private void OpenFolderInBrowser() => _shell.HandleObject(CurrentPath);
}
