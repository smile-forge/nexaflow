using System;
using System.Collections.Generic;

namespace Nexaflow.Features.VirtualDisk.Models;

/// <summary>What a folder's entries can be ordered by.</summary>
public enum DiskEntryKey
{
    Name,
    Size,
    Modified,
}

/// <summary>
/// How the entries of one folder are listed: folders before files, as everywhere else in the app, then by <see cref="Key"/>
/// one way or the other, and entries the key cannot tell apart by name. Ordering a folder never moves an entry out of it, so the
/// contents tree stays a tree whichever column orders it.
/// </summary>
public sealed record DiskEntryOrder(DiskEntryKey Key, bool Ascending) : IComparer<DiskEntry>
{
    /// <summary>The order a folder is first listed in: folders, then files, each by name.</summary>
    public static DiskEntryOrder ByName { get; } = new(DiskEntryKey.Name, Ascending: true);

    /// <summary>The order a column's sort key names, the way asked; <see cref="ByName"/> for no key or one it does not know.</summary>
    public static DiskEntryOrder For(string? key, bool ascending) =>
        Enum.TryParse<DiskEntryKey>(key, ignoreCase: true, out var by) ? new DiskEntryOrder(by, ascending) : ByName;

    public int Compare(DiskEntry? x, DiskEntry? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        if (x.IsFolder != y.IsFolder) return x.IsFolder ? -1 : 1;

        var by = Key switch
        {
            DiskEntryKey.Size     => x.Size.CompareTo(y.Size),
            DiskEntryKey.Modified => x.Modified.CompareTo(y.Modified),
            _                     => Names(x, y),
        };
        if (!Ascending) by = -by;
        return by != 0 ? by : Names(x, y);
    }

    private static int Names(DiskEntry x, DiskEntry y) => StringComparer.OrdinalIgnoreCase.Compare(x.Name, y.Name);
}
