using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// The companion files every feature has declared (<see cref="IFileCompanionProvider"/>), and what the file browser
/// does with them: hides a companion beside its primary, badges the primary, and makes every operation on the
/// primary take its companions along.
/// </summary>
/// <remarks>
/// One per workspace runtime (<see cref="FeatureServiceAttribute"/>), taken by constructor by the browser, the operation
/// queue and the actions that copy, cut and rename. A companion is the primary's whole name plus a suffix, so everything
/// here is arithmetic on names; whether a file is one is decided against its folder, never assumed from the name.
/// </remarks>
[FeatureService]
public sealed class FileCompanions
{
    public static FileCompanions None { get; } = new(() => []);

    private readonly Lazy<IReadOnlyList<FileCompanionKind>> _kinds;
    private readonly Lazy<IReadOnlyList<string>> _suffixes;

    /// <summary>The companions every feature of <paramref name="shell"/>'s runtime declares — found the first time they are asked
    /// for, which loads the features declaring them: a disk folder's first listing, not the page that holds it.</summary>
    public FileCompanions(IShellServices shell) : this(() => Discover(shell)) { }

    private FileCompanions(Func<IReadOnlyList<FileCompanionKind>> kinds)
    {
        _kinds    = new(kinds, LazyThreadSafetyMode.ExecutionAndPublication);
        _suffixes = new(() => [.. Kinds.Select(k => k.Suffix).Distinct(StringComparer.OrdinalIgnoreCase)],
                        LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public IReadOnlyList<FileCompanionKind> Kinds => _kinds.Value;

    public IReadOnlyList<string> Suffixes => _suffixes.Value;

    /// <summary>Why the companions of files handed to Windows are looked for on the disk directly: what goes to the
    /// clipboard, a drag-out or the Recycle Bin is a real path, which only ever names a file on this machine.</summary>
    private const string ToWindows = "files handed to Windows — the clipboard, a drag-out, the Recycle Bin — which are on this disk";

    /// <summary>A browser with these kinds of companion — for a test, or a caller that declares its own.</summary>
    public static FileCompanions Of(IReadOnlyList<FileCompanionKind> kinds) => new(() => kinds);

    private static List<FileCompanionKind> Discover(IShellServices shell)
    {
        var kinds = new List<FileCompanionKind>();
        foreach (var type in shell.DiscoverImplementations<IFileCompanionProvider>())
        {
            if (type.GetConstructor(Type.EmptyTypes) is null) continue;
            if (Activator.CreateInstance(type) is IFileCompanionProvider provider) kinds.AddRange(provider.Companions);
        }
        return kinds;
    }

    // ── Names ───────────────────────────────────────────────────────────────

    /// <summary>The kind <paramref name="name"/> would be a companion of, and its primary's name; null if no suffix fits.</summary>
    public (FileCompanionKind Kind, string PrimaryName)? Parse(string name)
    {
        foreach (var kind in Kinds)
            if (name.Length > kind.Suffix.Length && name.EndsWith(kind.Suffix, StringComparison.OrdinalIgnoreCase))
                return (kind, name[..^kind.Suffix.Length]);
        return null;
    }

    /// <summary>The companions of the file at <paramref name="primaryPath"/> that exist.</summary>
    [LocalDiskOnly(ToWindows)]
    public IEnumerable<string> ExistingCompanionsOf(string primaryPath) =>
        Suffixes.Select(s => primaryPath + s).Where(File.Exists);

    /// <summary>
    /// <paramref name="paths"/> with every existing companion of each file after it — what a clipboard or a drag out
    /// to another program should carry, since it knows nothing of companions.
    /// </summary>
    [LocalDiskOnly(ToWindows)]
    public IReadOnlyList<string> WithCompanions(IEnumerable<string> paths)
    {
        var all = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (seen.Add(path)) all.Add(path);
            if (Suffixes.Count == 0 || !File.Exists(path)) continue;
            foreach (var companion in ExistingCompanionsOf(path))
                if (seen.Add(companion)) all.Add(companion);
        }
        return all;
    }

    /// <summary>
    /// Transfer items for <paramref name="items"/> that carry their companions, without the companions themselves
    /// when they came along as sources too (as they do from a clipboard or another program's drag) — the engine
    /// moves them with their primary, under the primary's resolved name.
    /// </summary>
    public IReadOnlyList<TransferItem> Attach(IReadOnlyList<TransferItem> items)
    {
        if (Suffixes.Count == 0) return items;
        var sources = new HashSet<string>(items.Select(i => i.Source), StringComparer.OrdinalIgnoreCase);
        return
        [
            .. items
                .Where(i => Parse(Path.GetFileName(i.Source)) is not { } c
                         || !sources.Contains(Path.Combine(Path.GetDirectoryName(i.Source) ?? string.Empty, c.PrimaryName)))
                .Select(i => i with { CompanionSuffixes = Suffixes }),
        ];
    }

    /// <summary>As <see cref="Follow"/>, through <paramref name="vfs"/> (<see cref="CompanionFiles.FollowAsync"/>), for a file
    /// that may be on a mount or a connected location.</summary>
    public async Task<IReadOnlyList<(string Path, Exception Error)>> FollowAsync(IVirtualFileSystem vfs, string from, string to,
                                                                                bool move, CancellationToken ct = default) =>
        Suffixes.Count == 0 || await vfs.IsDirectoryAsync(to, ct)
            ? []
            : await CompanionFiles.FollowAsync(vfs, from, to, Suffixes, move, ct);

    // ── Listing ─────────────────────────────────────────────────────────────

    /// <summary>
    /// One folder's listing, as it is enumerated: companions are held back until the folder has been read — a
    /// companion may come before its primary — then dropped where their primary is listed, which is badged.
    /// </summary>
    public CompanionListing Listing() => new(this);
}

/// <summary>Sorts one folder's companions from its files while it is listed. See <see cref="FileCompanions.Listing"/>.</summary>
public sealed class CompanionListing
{
    private readonly FileCompanions _companions;
    private readonly Dictionary<string, FilePaneItem> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(FilePaneItem Entry, FileCompanionKind Kind, string PrimaryName)> _held = [];

    internal CompanionListing(FileCompanions companions) => _companions = companions;

    /// <summary>
    /// Takes one entry. True when it is held back — a possible companion, decided by <see cref="Finish"/>; false when
    /// the caller lists it now.
    /// </summary>
    public bool Hold(FilePaneItem entry)
    {
        if (entry.IsFolder) return false;
        if (_companions.Parse(entry.Name) is { } parsed)
        {
            _held.Add((entry, parsed.Kind, parsed.PrimaryName));
            return true;
        }
        _files[entry.Name] = entry;
        return false;
    }

    /// <summary>
    /// The folder has been read. Each held companion whose primary was listed is dropped, and the mark its primary wears is
    /// returned with it, for the caller to set on the thread that shows the row; the rest — orphans — are returned, to be listed
    /// as ordinary files.
    /// </summary>
    public CompanionsFound Finish()
    {
        var orphans = new List<FilePaneItem>();
        var badges  = new List<(FilePaneItem Row, FilePaneMark Mark)>();
        foreach (var (entry, kind, primaryName) in _held)
        {
            if (_files.TryGetValue(primaryName, out var primary))
            {
                if (kind.Badge is { } badge) badges.Add((primary, new FilePaneMark(badge, kind.BadgeTooltip)));
            }
            else orphans.Add(entry);
        }
        return new CompanionsFound(orphans, badges);
    }
            }

            /// <summary>What a folder's companions came to once it was read: those listed as the ordinary files they are, and the marks their
            /// files wear.</summary>
            public sealed record CompanionsFound(IReadOnlyList<FilePaneItem> Orphans, IReadOnlyList<(FilePaneItem Row, FilePaneMark Mark)> Badges);
