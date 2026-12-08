using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.VirtualDisk.Services;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.VirtualDisk.Models;

/// <summary>
/// One disk image and what is inside it, read through the file system the image is reached by — the way everything in this
/// feature reads an image: the inspector's metadata and contents tree, its extract, its search and the AI tools. A folder is
/// read only when asked for, so a whole filesystem is never walked up front, and no handle is held between calls: each read
/// opens what it needs and lets it go, so a tab switched away from holds nothing open.
/// </summary>
public sealed class DiskImageContents(IVirtualFileSystem vfs, string imagePath)
{
    /// <summary>The image file's path, or "" for a page opened with none.</summary>
    public string ImagePath { get; } = imagePath ?? string.Empty;

    /// <summary>Whether the page names an image at all.</summary>
    public bool HasImage => ImagePath.Length > 0;

    /// <summary>The image's name as the file system shows it.</summary>
    public string DisplayName => vfs.GetDisplayName(ImagePath);

    /// <summary>True when the image is a file the file system can read — a folder, or nothing there at all, is not.</summary>
    public async Task<bool> IsImageFileAsync()
    {
        if (!HasImage) return false;
        try { return await vfs.GetEntryAsync(ImagePath) is { IsDirectory: false }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return false; }
    }

    /// <summary>The image's container, partition table and volumes, from its headers and superblocks alone.</summary>
    public async Task<DiskInfo> DescribeAsync()
    {
        using var reader = new DiskImageReader(await vfs.OpenReadAsync(ImagePath, ReadIntent.Random), Path.GetFileName(ImagePath));
        return reader.Describe();
    }

    /// <summary>The entries directly inside the in-image folder at <paramref name="folderPath"/> ("" for the image root), in
    /// <paramref name="order"/>.</summary>
    public async Task<IReadOnlyList<DiskEntry>> ListAsync(string folderPath, IComparer<DiskEntry> order, CancellationToken ct = default)
    {
        var entries = new List<DiskEntry>();
        await foreach (var entry in vfs.EnumerateAsync(PathOf(folderPath), ct))
            entries.Add(new DiskEntry(DiskEntry.PathOf(folderPath, entry.Name), entry.IsDirectory, entry.IsDirectory ? 0 : entry.Size, entry.Modified));
        entries.Sort(order);
        return entries;
    }

    /// <summary>The entry at <paramref name="innerPath"/>, or null where the image holds nothing there.</summary>
    public async Task<DiskEntry?> FindAsync(string innerPath)
    {
        var full = PathOf(innerPath);
        if (!await vfs.ExistsAsync(full)) return null;
        if (await vfs.IsDirectoryAsync(full)) return new DiskEntry(innerPath, IsFolder: true, 0, default);

        var entry = await vfs.GetEntryAsync(full);
        return new DiskEntry(innerPath, IsFolder: false, entry?.Size ?? 0, entry?.Modified ?? default);
    }

    /// <summary>The bytes of the file at <paramref name="innerPath"/>, read through the image — never extracted to disk.</summary>
    public async Task<byte[]> ReadAllBytesAsync(string innerPath) => await vfs.ReadAllBytesAsync(PathOf(innerPath));

    /// <summary>Writes everything in the image out under <paramref name="destination"/>.</summary>
    public async Task ExtractAllAsync(string destination) => await vfs.ExtractAllAsync(ImagePath, destination);

    /// <summary>The file-system path of an in-image path: the image's own path with the in-image one under it.</summary>
    public string PathOf(string innerPath) =>
        innerPath.Length == 0 ? ImagePath : Path.Combine(ImagePath, innerPath.Replace(DiskEntry.Separator, Path.DirectorySeparatorChar));
}
