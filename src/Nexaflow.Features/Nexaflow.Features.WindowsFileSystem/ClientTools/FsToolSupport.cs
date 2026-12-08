using System;
using System.Collections.Generic;
using System.IO;

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.WindowsFileSystem.ClientTools;

/// <summary>
/// Shared helpers for the file-system client tools: tolerant argument reading and current-folder
/// path resolution with traversal guarding.
/// </summary>
internal static class FsTool
{
    /// <summary>Cheap heuristic: a NUL byte in the first 8 KB means the file is binary, not text.</summary>
    public static async Task<bool> LooksBinaryAsync(FileSystemModel model, string path, CancellationToken ct)
    {
        try
        {
            await using var stream = await model.Vfs.OpenReadAsync(path, ReadIntent.Sequential, ct);
            var buf  = new byte[8192];
            int read = 0, n;
            while (read < buf.Length && (n = await stream.ReadAsync(buf.AsMemory(read), ct)) > 0) read += n;
            return Array.IndexOf(buf, (byte)0, 0, read) >= 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The folders and files directly inside <paramref name="folder"/>, by name — its companions left out, as the
    /// browser leaves them out: they go wherever their file goes.</summary>
    public static async Task<(IReadOnlyList<string> Folders, IReadOnlyList<string> Files)> ListAsync(
        FileSystemModel model, string folder, CancellationToken ct)
    {
        var folders    = new List<string>();
        var files      = new List<FilePaneItem>();
        var companions = model.Companions.Listing();
        await foreach (var entry in model.Vfs.EnumerateAsync(folder, ct))
        {
            if (entry.IsDirectory) { folders.Add(entry.Name); continue; }
            var row = new FilePaneItem { Name = entry.Name, Path = Path.Combine(folder, entry.Name) };
            if (!companions.Hold(row)) files.Add(row);
        }
        files.AddRange(companions.Finish().Orphans);
        return (folders, [.. files.Select(f => f.Name)]);
    }

    /// <summary>
    /// Paths under <paramref name="basePath"/> whose name matches <paramref name="glob"/> (Windows wildcards, any case) —
    /// in that folder, or in every folder below it when <paramref name="recursive"/> — companions left out, stopping once
    /// <paramref name="max"/> are found. A subfolder that cannot be read is passed over; the folder searched must be readable.
    /// </summary>
    public static async Task<List<string>> FindAsync(FileSystemModel model, string basePath, string glob, bool recursive,
                                                     int max, CancellationToken ct)
    {
        var found   = new List<string>();
        var pending = new Queue<string>([basePath]);
        while (pending.Count > 0 && found.Count < max)
        {
            var folder     = pending.Dequeue();
            var companions = model.Companions.Listing();
            var rows       = new List<FilePaneItem>();
            try
            {
                await foreach (var entry in model.Vfs.EnumerateAsync(folder, ct))
                {
                    var row = new FilePaneItem { Name = entry.Name, Path = Path.Combine(folder, entry.Name), IsFolder = entry.IsDirectory };
                    if (entry.IsDirectory && recursive) pending.Enqueue(row.Path);
                    if (!companions.Hold(row)) rows.Add(row);
                }
            }
            catch (Exception ex) when (folder != basePath && ex is IOException or UnauthorizedAccessException) { continue; }
            rows.AddRange(companions.Finish().Orphans);
            found.AddRange(rows.Where(r => System.IO.Enumeration.FileSystemName.MatchesWin32Expression(glob, r.Name, ignoreCase: true)).Select(r => r.Path));
        }
        return found.Count > max ? found.GetRange(0, max) : found;
    }

    /// <summary>Formats a byte count as a human-readable size (e.g. 1.4 MB).</summary>
    public static string FormatSize(long bytes) => SizeFormatter.FormatBytes(bytes);

    /// <summary>
    /// Resolves <paramref name="nameOrPath"/> within what the tab shows — its security context, the page's
    /// <see cref="FolderAssistance.GetContextGrant"/>. A folder tab holds its folder and everything under it, never
    /// above or beside it; "This PC" holds every drive it shows. A relative name is taken from the folder the tab is in;
    /// every resolved path, absolute or relative, must fall inside the context, and anything that escapes it — an
    /// absolute path elsewhere, a <c>..\</c> climbing out, a device or stream — is rejected.
    /// </summary>
    public static bool TryResolve(FileSystemModel model, string? nameOrPath, out string full, out string error)
    {
        full  = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(nameOrPath))
        {
            error = "No name or path was provided.";
            return false;
        }

        // A location's names are its own — 'notes.' is not 'notes', 'A.txt' is not 'a.txt' — so a path there is worked out
        // as the location's, never as the Windows folder that may show it.
        if (!string.IsNullOrEmpty(model.Location.CurrentPath) && model.Vfs.IsOnLocation(model.Location.CurrentPath))
            return TryResolveOnLocation(model, nameOrPath.Trim('\r', '\n', '\t'), out full, out error);

        var grant = model.Assistance.GetContextGrant();
        var scope = new PathScope(grant.Files, grant.Folders);
        if (scope.IsEmpty)
        {
            error = "This tab's location isn't backed by the file system, so it can't be used here.";
            return false;
        }

        // A caller may name a mounted path directly; map it before deciding if it's absolute. Under a mount
        // CurrentPath is "::id\…", so relative names are taken from the real folder the bytes are in.
        var mapped = model.Vfs.TryResolveReal(nameOrPath) ?? nameOrPath;
        string candidate;
        if (Path.IsPathFullyQualified(mapped))
        {
            candidate = mapped;
        }
        else if (!string.IsNullOrEmpty(model.Location.CurrentPath) && model.Vfs.TryResolveReal(model.Location.CurrentPath) is { } here)
        {
            candidate = Path.Combine(here, mapped);
        }
        else
        {
            error = "No folder is open to resolve a relative name against.";
            return false;
        }

        if (PathScope.Full(candidate) is null)
        {
            error = $"'{nameOrPath}' is not a valid path.";
            return false;
        }
        if (scope.Resolve(candidate) is not { } inside)
        {
            error = "That path is outside this tab's folder (its security context).";
            return false;
        }

        full = inside;
        return true;
    }

    /// <summary>
    /// <see cref="TryResolve"/> for a tab on a location: the folder it shows and what is under it, compared as the location
    /// compares names. A name is taken as a listing gives it (<c>notes%2E</c>) or as it is (<c>notes.</c>); a path as the
    /// file system, the address bar, the location itself (<c>/home/adam</c>) or its Windows folder writes it.
    /// </summary>
    private static bool TryResolveOnLocation(FileSystemModel model, string asked, out string full, out string error)
    {
        full  = string.Empty;
        error = string.Empty;

        var vfs  = model.Vfs;
        var here = vfs.TryToVirtual(model.Location.CurrentPath) ?? model.Location.CurrentPath;
        string candidate;
        if (asked.StartsWith(VirtualMount.Prefix, StringComparison.Ordinal)) candidate = asked;
        else if (vfs.TryParseDisplayPath(asked) is { Length: > 0 } byAddress) candidate = byAddress;
        else if (vfs.IsOnLocation(asked) && vfs.TryToVirtual(asked) is { Length: > 0 } byFolder) candidate = byFolder;
        else if (asked.StartsWith('/')) candidate = Under(vfs.GetBreadcrumbs(here)[0].Path, asked);
        else if (Path.IsPathFullyQualified(asked))
        {
            error = "That path is outside this tab's folder (its security context).";
            return false;
        }
        else candidate = Under(here, asked);

        if (new PathScope([], [here], vfs.GetNameComparison).Resolve(candidate) is not { } inside)
        {
            error = "That path is outside this tab's folder (its security context).";
            return false;
        }
        full = inside;
        return true;

        static string Under(string folder, string relative)
            => string.Join('\\', relative.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(Segment).Prepend(folder));

        // A segment a listing gave is kept; any other name is encoded as a listing would give it.
        static string Segment(string name)
            => name is "." or ".." || LocationPath.EncodeSegment(LocationPath.DecodeSegment(name)) == name
                ? name
                : LocationPath.EncodeSegment(name);
    }

    /// <summary>Path display relative to the current folder, falling back to the file name.</summary>
    public static string Display(FileSystemModel model, string full)
    {
        if (!string.IsNullOrEmpty(model.Location.CurrentPath))
        {
            try { return Path.GetRelativePath(model.Location.CurrentPath, full); }
            catch { /* different volume — fall through */ }
        }
        return Path.GetFileName(full);
    }

    /// <summary>Copies a directory tree, through the file system, wherever its two ends are.</summary>
    public static async Task CopyDirectoryAsync(IVirtualFileSystem vfs, string sourceDir, string destDir, bool overwrite,
                                                CancellationToken ct)
    {
        await vfs.CreateDirectoryAsync(destDir, ct);
        var children = new List<LocationEntry>();
        await foreach (var entry in vfs.EnumerateAsync(sourceDir, ct)) children.Add(entry);

        foreach (var child in children)
        {
            var from = Path.Combine(sourceDir, child.Name);
            var to   = Path.Combine(destDir, child.Name);
            if (child.IsDirectory) await CopyDirectoryAsync(vfs, from, to, overwrite, ct);
            else await vfs.CopyFileAsync(from, to, replace: overwrite, ct);
        }
    }
}
