namespace Nexaflow.IO.Common.Locations;

/// <summary>The room on the volume a location's path is on, as its host says: the kind of file system, and how much of it is taken.</summary>
/// <param name="FileSystem">The file system's name as the host gives it — <c>ext4</c>, <c>btrfs</c> — or empty where it names none.</param>
/// <param name="TotalBytes">The volume's size.</param>
/// <param name="FreeBytes">What no file takes, the room kept for the administrator included, as a Windows volume's free space counts it.</param>
public sealed record LocationSpace(string FileSystem, long TotalBytes, long FreeBytes)
{
    /// <summary>What the volume's files take.</summary>
    public long UsedBytes => TotalBytes - FreeBytes;
}

/// <summary>Where a mounted location's room is asked, never starting the location.</summary>
public interface ILocationSpaceSource
{
    /// <summary>The room on the volume the location's root is on, asked off the UI thread, or null where it cannot be told without
    /// starting the location, or the location does not say.</summary>
    ValueTask<LocationSpace?> GetSpaceAsync(CancellationToken ct);
}
