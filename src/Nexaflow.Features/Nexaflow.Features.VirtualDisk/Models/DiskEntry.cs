using System;
using System.Linq;

namespace Nexaflow.Features.VirtualDisk.Models;

/// <summary>
/// One file or folder inside a disk image, as the image's listing gives it: where it sits in the image and what the listing
/// says of it. The image's own facts — the contents tree draws them, the search reports them, the AI tools read them.
/// </summary>
/// <param name="InnerPath">Path inside the image, forward-slash separated, relative to its root (<c>"Volume 1/Windows"</c>).</param>
/// <param name="IsFolder">True for a directory.</param>
/// <param name="Size">Length in bytes; 0 for a folder.</param>
/// <param name="Modified">Last write time, or <c>default</c> where the filesystem keeps none.</param>
public sealed record DiskEntry(string InnerPath, bool IsFolder, long Size, DateTime Modified)
{
    /// <summary>What separates the names of an in-image path.</summary>
    public const char Separator = '/';

    /// <summary>The entry's own name — the last segment of <see cref="InnerPath"/>.</summary>
    public string Name { get; } = InnerPath[(InnerPath.LastIndexOf(Separator) + 1)..];

    /// <summary>How many folders down from the image root the entry sits: 0 for one at the root.</summary>
    public int Depth { get; } = InnerPath.Count(c => c == Separator);

    /// <summary>The path of the folder holding the entry, or null for one at the image root.</summary>
    public string? FolderPath => InnerPath.LastIndexOf(Separator) is var slash and >= 0 ? InnerPath[..slash] : null;

    /// <summary>The in-image path of <paramref name="name"/> inside the folder at <paramref name="folderPath"/> ("" for the root).</summary>
    public static string PathOf(string folderPath, string name) => folderPath.Length == 0 ? name : folderPath + Separator + name;

    /// <summary>An in-image path as a person or the model may write it — backslashes, a leading or trailing slash — in the form
    /// the image is read by.</summary>
    public static string Normalise(string? path) => (path ?? string.Empty).Replace('\\', Separator).Trim(Separator);
}
