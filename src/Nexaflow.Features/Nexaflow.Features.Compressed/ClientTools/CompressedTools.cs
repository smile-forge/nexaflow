using System.Text;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Compressed.Model;

namespace Nexaflow.Features.Compressed.ClientTools;

/// <summary>
/// The archive page's tools for the assistant: the full manifest (<c>list_entries</c>), one entry's text (<c>read_entry</c>) and an
/// integrity check (<c>test_archive</c>). Each reads the archive afresh, so it answers about the archive as it is on disk now.
/// </summary>
internal static class CompressedTools
{
    private const int MaxListedEntries = 1000;
    private const long MaxEntryReadBytes = 256 * 1024;
    private const string NotLoaded = "No recognised archive is loaded.";

    /// <summary>The tools over <paramref name="archive"/>; each refuses while <paramref name="isRecognised"/> says no handler
    /// recognises it.</summary>
    public static IReadOnlyList<IClientTool> For(ArchiveFile archive, Func<bool> isRecognised) =>
    [
        new DelegateClientTool(
            "list_entries",
            "List the archive's entries — path, uncompressed size, compressed size — the full manifest the "
          + "one-line summary only counts. Directories are marked <dir>. Capped for very large archives.",
            [new ClientToolParameter("prefix", "Optional in-archive path prefix to filter by (e.g. \"docs/\").", Required: false)],
            ToolSafety.SafeOperation,
            async (args, _) => isRecognised()
                ? await ListAsync(archive, ToolArgs.Str(args, "prefix", "path", "filter"))
                : ToolResult.Error(NotLoaded)),

        new DelegateClientTool(
            "read_entry",
            "Read the text content of one file entry inside the archive by its path (e.g. \"docs/readme.md\"). "
          + "Reads through the archive without extracting to disk; binary, oversized, or encrypted entries are refused.",
            [new ClientToolParameter("path", "The entry's full path inside the archive, forward-slash separated.")],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                if (!isRecognised()) return ToolResult.Error(NotLoaded);
                var entryPath = ToolArgs.Str(args, "path", "entry", "name");
                return string.IsNullOrEmpty(entryPath)
                    ? ToolResult.Error("No 'path' provided.")
                    : await ReadAsync(archive, entryPath);
            }),

        new DelegateClientTool(
            "test_archive",
            "Verify the archive's integrity by reading every entry back — reports how many are readable and "
          + "how many failed. Read-only; nothing is written or extracted.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => isRecognised() ? await CheckAsync(archive) : ToolResult.Error(NotLoaded)),
    ];

    private static async Task<ToolResult> ListAsync(ArchiveFile archive, string? prefix)
    {
        var (contents, failure) = await ReadContentsAsync(archive);
        if (contents is null) return failure!;

        var entries = contents.Listing(prefix);
        if (entries.Count == 0)
            return ToolResult.Ok("no matching entries",
                string.IsNullOrEmpty(prefix) ? "The archive has no entries." : $"No entries under '{prefix}'.");

        var text = new StringBuilder();
        text.Append($"{contents.Format} archive — {contents.FileCount} file(s)");
        if (contents.IsEncrypted) text.Append(" (encrypted)");
        text.Append(". path | size | compressed\n");

        foreach (var entry in entries.Take(MaxListedEntries))
        {
            var path = entry.Name.Replace('\\', '/');
            text.Append(entry.IsDirectory
                ? $"  {path.TrimEnd('/')}/  <dir>\n"
                : $"  {path}  {ArchiveEntryNode.SizeText(entry.Size)}  {ArchiveEntryNode.SizeText(entry.CompressedSize)}\n");
        }
        if (entries.Count > MaxListedEntries) text.Append($"  … ({entries.Count - MaxListedEntries} more)\n");

        var listed = Math.Min(entries.Count, MaxListedEntries);
        return ToolResult.Ok($"{listed} entr{(listed == 1 ? "y" : "ies")} listed", text.ToString().TrimEnd('\n'));
    }

    private static async Task<ToolResult> ReadAsync(ArchiveFile archive, string entryPath)
    {
        var (contents, failure) = await ReadContentsAsync(archive);
        if (contents is null) return failure!;

        ArchiveEntryRead read;
        try { read = await archive.ReadTextAsync(contents, entryPath, MaxEntryReadBytes); }
        catch (Exception ex) { return ToolResult.Error($"Could not read '{ArchiveContents.Normalise(entryPath)}': {ex.Message}"); }

        var size = ArchiveEntryNode.SizeText(read.Size);
        return read.Kind switch
        {
            ArchiveEntryReadKind.Encrypted =>
                ToolResult.Error("The archive is encrypted — entries can't be read without decrypting it first."),
            ArchiveEntryReadKind.Missing => ToolResult.Error($"No file entry '{entryPath}' in the archive."),
            ArchiveEntryReadKind.TooLarge => ToolResult.Error(
                $"Entry '{read.Path}' is {size} — too large to read inline "
              + $"(limit {ArchiveEntryNode.SizeText(MaxEntryReadBytes)}). Extract it instead."),
            ArchiveEntryReadKind.Binary => ToolResult.Error($"Entry '{read.Path}' looks binary ({size}) — not shown as text."),
            _ => ToolResult.Ok($"read {read.Path} ({size})", string.IsNullOrEmpty(read.Text) ? "(empty entry)" : read.Text),
        };
    }

    private static async Task<ToolResult> CheckAsync(ArchiveFile archive)
    {
        var (contents, failure) = await ReadContentsAsync(archive);
        if (contents is null) return failure!;

        var (ok, bad) = await archive.CheckAsync(contents);
        var message = bad == 0
            ? $"OK — all {ok} entr{(ok == 1 ? "y" : "ies")} read back cleanly."
            : $"{bad} of {ok + bad} entries failed to read — the archive may be corrupt.";
        return ToolResult.Ok(bad == 0 ? $"{ok} entries verified" : $"{bad} failed", message);
    }

    /// <summary>The archive read afresh, or the error that says why it could not be.</summary>
    private static async Task<(ArchiveContents? Contents, ToolResult? Failure)> ReadContentsAsync(ArchiveFile archive)
    {
        try
        {
            return await archive.ReadAsync() is { } contents
                ? (contents, null)
                : (null, ToolResult.Error(NotLoaded));
        }
        catch (Exception ex) { return (null, ToolResult.Error($"Could not read archive: {ex.Message}")); }
    }
}
