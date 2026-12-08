using Nexaflow.Features.VirtualDisk.Models;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;

namespace Nexaflow.Features.VirtualDisk.ViewModels;

/// <summary>A volume row in the inspector's metadata pane — the display-formatted view of a
/// <see cref="DiskVolumeInfo"/>, in the person's language, with how full it is as a share for its bar. The AI tools read the
/// <see cref="DiskVolumeInfo"/> itself, never these labels.</summary>
/// <param name="UsedShare">The used share of the volume, 0 to 1, or null where the filesystem reports no size.</param>
public sealed record DiskVolumeRow(string Title, string Detail, string Usage, double? UsedShare)
{
    /// <summary>Whether the volume reports how full it is.</summary>
    public bool HasUsage => UsedShare is not null;

    public static DiskVolumeRow From(DiskVolumeInfo v)
    {
        var fileSystem = v.FileSystem == DiskVolumeInfo.UnknownFileSystem
            ? Str.Get("VirtualDisk.Volume.UnknownFileSystem")
            : v.FileSystem;
        var detail = v.Label is null ? fileSystem : $"{fileSystem} · {v.Label}";
        var usage = v.Capacity > 0
            ? Str.Format("VirtualDisk.Volume.UsageFormat",
                SizeFormatter.FormatBytes(v.Used), SizeFormatter.FormatBytes(v.Capacity))
            : string.Empty;
        double? share = v.Capacity > 0 ? System.Math.Clamp((double)v.Used / v.Capacity, 0, 1) : null;
        return new DiskVolumeRow(Str.Format("VirtualDisk.Volume.TitleFormat", v.Index), detail, usage, share);
    }
}
