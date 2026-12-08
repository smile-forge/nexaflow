using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsSearch.Models;

/// <summary>
/// Where a search tab looks: one folder, or — with no folder — every drive of This PC. What the scope decides is said once,
/// here: whether there is anywhere to search at all, whether the index is asked across drives, what a folder scan walks,
/// what the assistant is granted, and how the scope is named in the tab's trail and to the assistant.
/// </summary>
/// <param name="Root">The folder searched, everything under it included; empty for This PC.</param>
/// <param name="Drives">The drives a This-PC search covers; empty for a folder search.</param>
public sealed record SearchScope(string Root, IReadOnlyList<string> Drives)
{
    /// <summary>The drives a tab's <c>drives</c> parameter names, separated by semicolons.</summary>
    public static IReadOnlyList<string> DrivesFrom(string? drives) =>
        string.IsNullOrEmpty(drives) ? [] : drives.Split(';', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The drives as a tab's <c>drives</c> parameter carries them.</summary>
    public string DrivesParameter => string.Join(";", Drives);

    public bool HasRoot => !string.IsNullOrEmpty(Root);

    /// <summary>True when there is somewhere to search — a root, or the This-PC drive set, which leaves the root empty.</summary>
    public bool CanSearch => HasRoot || Drives.Count > 0;

    /// <summary>True for a This-PC search: the index is asked drive by drive, and no single folder answers for the whole.</summary>
    public bool IsAcrossDrives => !HasRoot && Drives.Count > 0;

    /// <summary>Somewhere real to walk. This PC qualifies: the scan is only ever the user's own informed choice, so a
    /// whole-drive walk can never start on its own.</summary>
    [LocalDiskOnly("Windows Search scans a folder on the drives of this computer")]
    public bool CanScan => (HasRoot && Directory.Exists(Root)) || Drives.Count > 0;

    /// <summary>Every root a scan covers — the folder, or each drive for This PC.</summary>
    public IReadOnlyList<string> ScanRoots => HasRoot ? [Root] : Drives;

    /// <summary>The scope as a security context, so two pinned Search tabs on different roots stay distinguishable.</summary>
    public string SecurityContext => HasRoot ? Root : "search:this-pc";

    /// <summary>The folder searched, with everything under it; searching This PC, every drive.</summary>
    public ContextGrant Grant =>
        HasRoot ? ContextGrant.OfFolder(Root) : ContextGrant.OfFolders(DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName));

    /// <summary>
    /// The scope as the first crumb of the tab's trail. A folder's crumb leads back to it — a search under C:\temp offers the
    /// way to C:\temp — and <see cref="FileBreadcrumbs"/> owns what a directory crumb points at, so this matches every other
    /// feature's trail.
    /// </summary>
    public BreadcrumbSegment Crumb => HasRoot ? FileBreadcrumbs.ForDirectory(Root) : new BreadcrumbSegment { Label = Label };

    /// <summary>The scope as the page's header names it: the folder's path, or This PC.</summary>
    public string Label => HasRoot
        ? Root
        : Str.Get(Drives.Count > 0 ? "WindowsSearch.Breadcrumb.ThisPc" : "WindowsSearch.Breadcrumb.Search");

    /// <summary>The scope as the assistant is told it.</summary>
    public string Description => HasRoot ? $"'{Root}'" : Drives.Count > 0 ? "This PC (all drives)" : "no scope set";
}
