using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// Gives a file or folder a new name, as its file system names things: the name it starts from is the file system's own
/// (<see cref="IVirtualFileSystem.GetDisplayName"/>), the one typed is checked (<see cref="IVirtualFileSystem.CanName"/>) and
/// joined (<see cref="IVirtualFileSystem.ChildPath"/>) by it — so on a WSL distro any name Linux takes is given as typed — and a
/// file's companions follow it. One rename, whichever way it was asked for: the Rename action's prompt, or the name typed over
/// in the list itself.
/// </summary>
internal sealed class EntryRenaming(IShellServices shell, IVirtualFileSystem vfs, FileCompanions companions)
{
    /// <summary>The name a rename of <paramref name="path"/> starts from: the file system's, not the segment standing for it.</summary>
    public string NameOf(string path) => vfs.GetDisplayName(Real(path));

    /// <summary>Why <paramref name="path"/> cannot be named <paramref name="newName"/>, in the user's words; null when it can.</summary>
    public string? Refusal(string path, string newName)
    {
        path = Real(path);
        newName = newName.Trim();
        if (newName.Length == 0 || vfs.CanName(FolderOf(path), newName)) return null;
        return Str.Format("WindowsFileSystem.Rename.FailedFormat", vfs.GetDisplayName(path),
                          Str.Format("WindowsFileSystem.Rename.CannotNameFormat", newName));
    }

    /// <summary>
    /// Renames <paramref name="path"/> to <paramref name="newName"/>, its companions with it, and refreshes. An empty or unchanged
    /// name does nothing; a failure is shown rather than thrown, since nothing waits on a rename once it is asked for.
    /// </summary>
    public async Task RenameAsync(string path, string newName, CancellationToken ct = default)
    {
        path = Real(path);
        newName = newName.Trim();
        var oldName = vfs.GetDisplayName(path);
        if (string.IsNullOrEmpty(newName) || newName == oldName) return;

        if (Refusal(path, newName) is { } refused)
        {
            shell.ShowError(refused);
            return;
        }

        var folder = FolderOf(path);
        var dest = vfs.ChildPath(folder, newName);
        try
        {
            var isDir = await vfs.IsDirectoryAsync(path, ct);
            await vfs.MoveAsync(path, dest, replace: false);
            if (!isDir) await companions.FollowAsync(vfs, path, dest, move: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            shell.ShowError(Str.Format("WindowsFileSystem.Rename.FailedFormat", oldName, ex.Message));
        }
        shell.RequestRefresh();
    }

    private string Real(string path) => new ShellPath(vfs).RealForMutation(path);

    private string FolderOf(string path) => vfs.GetParentPath(path) ?? Path.GetDirectoryName(path)!;
}
