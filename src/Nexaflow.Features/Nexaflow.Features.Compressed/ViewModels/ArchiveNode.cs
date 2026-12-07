using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Compressed.Model;

namespace Nexaflow.Features.Compressed.ViewModels;

/// <summary>
/// One row of the archive's tree as the page shows it: an entry (<see cref="Entry"/>), whether its folder is open, and whether a
/// "?" search matched it. The page lists the rows open folders reveal as one flat list, each indented by its <see cref="Depth"/>,
/// so the columns stay aligned while the hierarchy indents.
/// </summary>
public sealed partial class ArchiveNode : ObservableObject
{
    public ArchiveNode(ArchiveEntryNode entry, IReadOnlyList<ArchiveNode> children)
    {
        Entry = entry;
        Children = children;
    }

    /// <summary>The entry this row shows.</summary>
    public ArchiveEntryNode Entry { get; }

    /// <summary>The rows of what it holds, in the order the tree draws them.</summary>
    public IReadOnlyList<ArchiveNode> Children { get; }

    /// <summary>Open: its children are listed beneath it.</summary>
    [ObservableProperty] private bool _isExpanded;

    /// <summary>True when a "?" search matched this entry. Distinguishes a hit from a folder that is only on screen because it is on
    /// the way to one, so the wash marks what was asked for.</summary>
    [ObservableProperty] private bool _isSearchHit;

    public string Name => Entry.Name;

    public string ArchivePath => Entry.ArchivePath;

    public bool IsFolder => Entry.IsFolder;

    public int Depth => Entry.Depth;

    /// <summary>A folder with something in it, which is what can be opened.</summary>
    public bool HasChildren => Children.Count > 0;

    // A folder shows the totals of what it holds, in the same columns as a file.
    public string SizeText => ArchiveEntryNode.SizeText(Entry.Size);

    public string CompressedText => ArchiveEntryNode.SizeText(Entry.CompressedSize);

    public string RatioText => Entry.SavedPercent switch
    {
        null => string.Empty,
        <= 0 => "—",
        { } saved => saved.ToString("0", CultureInfo.CurrentCulture) + "%",
    };

    public string ModifiedText =>
        Entry.Modified == default ? string.Empty : Entry.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);

    /// <summary>The row of <paramref name="entry"/> and of everything beneath it, each also entered in <paramref name="rows"/> by its
    /// entry, so a search's entries find their rows.</summary>
    internal static ArchiveNode Mirror(ArchiveEntryNode entry, Dictionary<ArchiveEntryNode, ArchiveNode> rows)
    {
        var children = entry.Children.Count == 0 ? [] : entry.Children.Select(child => Mirror(child, rows)).ToArray();
        var row = new ArchiveNode(entry, children);
        rows[entry] = row;
        return row;
    }
}
