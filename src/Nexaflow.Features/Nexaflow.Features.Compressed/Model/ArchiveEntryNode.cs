using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.Compressed.Model;

/// <summary>
/// One entry of an archive's directory tree: a file, or a folder holding the entries beneath it. A folder carries the totals of
/// everything under it, so its sizes read as the files' do. Built once, by <see cref="ArchiveContents"/>, and not changed after.
/// </summary>
public sealed class ArchiveEntryNode
{
    private readonly List<ArchiveEntryNode> _children = [];

    internal ArchiveEntryNode(string name, string archivePath, bool isFolder, int depth)
    {
        Name = name;
        ArchivePath = archivePath;
        IsFolder = isFolder;
        Depth = depth;
    }

    /// <summary>The last segment of its path.</summary>
    public string Name { get; }

    /// <summary>Its full path inside the archive, forward-slash separated — the id a search hit and <c>read_entry</c> speak.</summary>
    public string ArchivePath { get; }

    public bool IsFolder { get; }

    /// <summary>How many folders it sits in: 0 at the archive's top, -1 for the root that holds the top.</summary>
    public int Depth { get; }

    /// <summary>Uncompressed bytes — a folder's summed from everything beneath it; negative when the archive does not say.</summary>
    public long Size { get; internal set; }

    /// <summary>Stored bytes — a folder's summed from everything beneath it; negative when the archive does not say.</summary>
    public long CompressedSize { get; internal set; }

    /// <summary>When it was last written, or <see langword="default"/> when the archive does not say.</summary>
    public DateTime Modified { get; internal init; }

    /// <summary>What it holds, folders first and then by name.</summary>
    public IReadOnlyList<ArchiveEntryNode> Children => _children;

    /// <summary>How much smaller it is stored than it reads, as a whole percentage — null when either size is unknown.</summary>
    public double? SavedPercent =>
        Size <= 0 || CompressedSize < 0 ? null : 100.0 * (1.0 - (double)CompressedSize / Size);

    /// <summary>Every entry beneath it, depth first, in the order the tree is drawn.</summary>
    public IEnumerable<ArchiveEntryNode> Descendants()
    {
        foreach (var child in _children)
        {
            yield return child;
            foreach (var grand in child.Descendants()) yield return grand;
        }
    }

    /// <summary>A size as the page shows it — empty when it is not known, rather than "0 B".</summary>
    public static string SizeText(long bytes) => bytes < 0 ? string.Empty : SizeFormatter.FormatBytes(bytes);

    internal void Add(ArchiveEntryNode child) => _children.Add(child);

    internal void SortTree()
    {
        _children.Sort(static (a, b) =>
            a.IsFolder != b.IsFolder ? (a.IsFolder ? -1 : 1)
            : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var child in _children) child.SortTree();
    }

    /// <summary>Gives every folder beneath the totals of what it holds; returns this entry's own.</summary>
    internal (long Size, long Compressed) SumTree()
    {
        if (!IsFolder) return (Size, Math.Max(0, CompressedSize));
        long size = 0, compressed = 0;
        foreach (var child in _children)
        {
            var (s, c) = child.SumTree();
            size += s;
            compressed += c;
        }
        Size = size;
        CompressedSize = compressed;
        return (size, compressed);
    }
}
