using System.Text;
using Nexaflow.IO.Common;
using Nexaflow.Search;

namespace Nexaflow.Features.Compressed.Model;

/// <summary>
/// What an archive holds, as it was read once: its format, what its handler can do to it, its totals, its comment, and its entries
/// as a directory tree (<see cref="Root"/>) whose folders carry the sizes of what is beneath them. Nothing here is the page's — no
/// view, no shell, no thread; an archive that is rewritten is read again into a new one.
/// </summary>
public sealed class ArchiveContents
{
    private readonly ArchiveSummary _summary;

    private ArchiveContents(ArchiveSummary summary, ArchiveEntryNode root)
    {
        _summary = summary;
        Root = root;

        foreach (var entry in summary.Entries)
        {
            if (entry.IsDirectory) continue;
            FileCount++;
            TotalSize += entry.Size;
            CompressedSize += Math.Max(0, entry.CompressedSize);
        }
    }

    /// <summary>The contents <paramref name="summary"/> describes, its flat entry list built into a tree.</summary>
    public static ArchiveContents Of(ArchiveSummary summary) => new(summary, BuildTree(summary.Entries));

    /// <summary>The handler's name for the format — "Zip", "7z", "Tar".</summary>
    public string Format => _summary.Format;

    /// <summary>Whether entries can be added to it in place.</summary>
    public bool CanModify => _summary.Capabilities.HasFlag(ArchiveCapabilities.Modify);

    public bool CanEncrypt => _summary.Capabilities.HasFlag(ArchiveCapabilities.Encrypt);

    public bool IsEncrypted => _summary.IsEncrypted;

    /// <summary>The archive's own comment, when it carries one that is more than white space.</summary>
    public string? Comment => string.IsNullOrWhiteSpace(_summary.Comment) ? null : _summary.Comment;

    /// <summary>Files, not counting folders.</summary>
    public int FileCount { get; }

    /// <summary>The files' uncompressed bytes.</summary>
    public long TotalSize { get; }

    /// <summary>The files' stored bytes, an entry that does not say counting as none.</summary>
    public long CompressedSize { get; }

    /// <summary>How much smaller the files are stored than they read, as a percentage — null for an archive of nothing.</summary>
    public double? SavedPercent => TotalSize > 0 ? 100.0 * (1.0 - (double)CompressedSize / TotalSize) : null;

    /// <summary>The folder the archive's top-level entries are in; its own name is empty.</summary>
    public ArchiveEntryNode Root { get; }

    /// <summary>
    /// The entries matching <paramref name="request"/>, in the order the tree draws them. An entry matches on its name or on its path
    /// inside the archive — so naming a folder brings what is in it — and a name-scoped term (a glob) is judged on the name alone.
    /// Every entry is searched, whatever is open on screen.
    /// </summary>
    public IReadOnlyList<ArchiveEntryNode> Find(SearchRequest request) =>
        Root.Descendants().Where(node => request.MatchesFile(node.Name, node.ArchivePath)).ToList();

    /// <summary>The entries whose path is one of <paramref name="archivePaths"/>, ignoring case, in the order the tree draws them.</summary>
    public IReadOnlyList<ArchiveEntryNode> At(IEnumerable<string> archivePaths)
    {
        var wanted = archivePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return wanted.Count == 0 ? [] : Root.Descendants().Where(node => wanted.Contains(node.ArchivePath)).ToList();
    }

    /// <summary>
    /// The archive's entries as its handler lists them — folders it records included — under <paramref name="prefix"/> when one is
    /// given, ordered by path.
    /// </summary>
    public IReadOnlyList<VirtualEntry> Listing(string? prefix)
    {
        var under = prefix?.Replace('\\', '/').TrimStart('/');
        return _summary.Entries
            .Where(e => string.IsNullOrEmpty(under) || e.Name.Replace('\\', '/').StartsWith(under, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The file entry at <paramref name="archivePath"/> (either slash, ignoring case), or null when there is none.</summary>
    public VirtualEntry? FileAt(string archivePath)
    {
        var path = Normalise(archivePath);
        return _summary.Entries.FirstOrDefault(e => !e.IsDirectory && Normalise(e.Name).Equals(path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The top-level entries a line each, folders first, with their sizes — no more than <paramref name="cap"/>, the rest
    /// counted.</summary>
    public string Outline(int cap)
    {
        var top = Root.Children;
        if (top.Count == 0) return string.Empty;

        var text = new StringBuilder();
        foreach (var node in top.Take(cap))
        {
            text.Append(node.IsFolder
                ? $"  {node.Name}/  ({ArchiveEntryNode.SizeText(node.Size)})\n"
                : $"  {node.Name}  {ArchiveEntryNode.SizeText(node.Size)}\n");
        }
        if (top.Count > cap) text.Append($"  … ({top.Count - cap} more)\n");
        return text.ToString().TrimEnd('\n');
    }

    /// <summary>An entry name as a path inside the archive: forward slashes, none at either end.</summary>
    internal static string Normalise(string name) => name.Replace('\\', '/').Trim('/');

    /// <summary>Builds the directory tree from the flat entry list: folders made for every path an entry is under, whether or not
    /// the archive records them, then summed and sorted.</summary>
    private static ArchiveEntryNode BuildTree(IReadOnlyList<VirtualEntry> entries)
    {
        var root = new ArchiveEntryNode(string.Empty, string.Empty, isFolder: true, depth: -1);
        var folders = new Dictionary<string, ArchiveEntryNode>(StringComparer.OrdinalIgnoreCase) { [string.Empty] = root };

        ArchiveEntryNode FolderAt(string path)
        {
            if (folders.TryGetValue(path, out var known)) return known;
            var (parentPath, name) = Split(path);
            var parent = FolderAt(parentPath);
            var folder = new ArchiveEntryNode(name, path, isFolder: true, parent.Depth + 1);
            parent.Add(folder);
            folders[path] = folder;
            return folder;
        }

        foreach (var entry in entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            var path = Normalise(entry.Name);
            if (path.Length == 0) continue;

            if (entry.IsDirectory)
            {
                FolderAt(path);
                continue;
            }

            var (parentPath, name) = Split(path);
            var parent = FolderAt(parentPath);
            parent.Add(new ArchiveEntryNode(name, path, isFolder: false, parent.Depth + 1)
            {
                Size = entry.Size,
                CompressedSize = entry.CompressedSize,
                Modified = entry.Modified,
            });
        }

        root.SumTree();
        root.SortTree();
        return root;
    }

    private static (string Parent, string Name) Split(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? (string.Empty, path) : (path[..slash], path[(slash + 1)..]);
    }
}
