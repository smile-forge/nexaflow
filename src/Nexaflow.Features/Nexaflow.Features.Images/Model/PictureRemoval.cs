using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Services;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Images.Model;

/// <summary>
/// A picture taken off the disk, its edits with it. On this disk it goes to the Recycle Bin; on a location — a WSL distro,
/// though Windows shows it as a folder — there is none, so the file system deletes it there for good.
/// </summary>
internal static class PictureRemoval
{
    /// <summary>Whether the picture at <paramref name="path"/> can only be deleted for good: it lies where no Recycle Bin is.</summary>
    public static bool IsForGood(IVirtualFileSystem files, string path) => files.IsOnLocation(path);

    /// <summary>The picture and its recipe sidecar removed — recycled or deleted for good, as <see cref="IsForGood"/> says; false where it could not be.</summary>
    public static async Task<bool> RemoveAsync(IVirtualFileSystem files, string path) =>
        IsForGood(files, path) ? await DeleteForGoodAsync(files, path) : Recycle(path);

    /// <summary>The picture and its edits to the Recycle Bin, which only a file on this disk goes to.</summary>
    [LocalDiskOnly("the Recycle Bin takes only a file on this disk, with the recipe sidecar beside it")]
    private static bool Recycle(string path)
    {
        if (!RecycleBin.TryRecycle(path)) return false;
        var sidecar = ImageRecipeStore.SidecarPath(path);
        if (File.Exists(sidecar)) RecycleBin.TryRecycle(sidecar);
        return true;
    }

    /// <summary>The picture and its edits deleted where they are, through the file system.</summary>
    private static async Task<bool> DeleteForGoodAsync(IVirtualFileSystem files, string path)
    {
        try
        {
            await files.DeleteAsync(path, recursive: false);
            var sidecar = ImageRecipeStore.SidecarPath(path);
            if (await files.ExistsAsync(sidecar)) await files.DeleteAsync(sidecar, recursive: false);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or LocationException)
        {
            return false;
        }
    }
}
