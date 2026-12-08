using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.VirtualDisk.Models;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.VirtualDisk.ViewModels;

/// <summary>
/// One row of the disk's lazily-expanded contents tree, shown in a flat row list: an entry of the image, where it hangs in the
/// tree, and what the page has done with it — opened, read, found by a search. A folder's children are read from the image only
/// on first opening, so a huge volume is never enumerated up front — the same "one directory at a time" rule the whole feature
/// follows.
/// </summary>
public sealed partial class DiskNode(DiskEntry entry, DiskNode? parent) : ObservableObject
{
    /// <summary>The image's facts about the entry.</summary>
    public DiskEntry Entry { get; } = entry;

    /// <summary>The folder row the entry is listed under, or null for one at the image root.</summary>
    public DiskNode? Parent { get; } = parent;

    public string Name => Entry.Name;

    /// <summary>Path inside the image, forward-slash separated, relative to the image root (e.g. <c>"Volume 1/Windows"</c>).</summary>
    public string InnerPath => Entry.InnerPath;

    public bool IsFolder => Entry.IsFolder;

    /// <summary>How far the row is indented: the number of folders above it.</summary>
    public int Depth => Entry.Depth;

    /// <summary>The folder's entries, once read — in the order the page lists them.</summary>
    public List<DiskNode> Children { get; } = [];

    /// <summary>True once this folder's children have been read from the image.</summary>
    public bool Loaded { get; set; }

    [ObservableProperty] private bool _isExpanded;

    /// <summary>True when a "?" page search matched this entry. Distinguishes a hit from a folder that is
    /// only on screen because it is on the way to one, so the wash marks what was asked for.</summary>
    [ObservableProperty] private bool _isSearchHit;

    public string SizeText => IsFolder || Entry.Size < 0 ? string.Empty : SizeFormatter.FormatBytes(Entry.Size);

    public string ModifiedText => Entry.Modified == default ? string.Empty : Entry.Modified.ToString("yyyy-MM-dd HH:mm");
}
