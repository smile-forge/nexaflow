using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.VirtualDisk.Models;

/// <summary>
/// What the inspector's AI tools answer: the volume table, one folder's listing and one file's text, each read from the image
/// itself without extracting it. Built from the image's own facts rather than the page's labels — those are in the person's
/// language, and the model reads English whatever the UI is in.
/// </summary>
public static class DiskToolAnswers
{
    /// <summary>The most entries one folder's listing names; past it the listing says how many more there are.</summary>
    public const int MaxListedEntries = 1000;

    /// <summary>The largest file read inline; a bigger one is refused with its size, so the model can suggest extracting it.</summary>
    public const long MaxFileReadBytes = 256 * 1024;

    /// <summary>The partition scheme, filesystem, label and used-of-total size of every volume.</summary>
    public static ToolResult Volumes(DiskInfo info)
    {
        var count = $"{info.Volumes.Count} volume{(info.Volumes.Count == 1 ? "" : "s")}";
        var capacity = info.Capacity > 0 ? SizeFormatter.FormatBytes(info.Capacity) : "—";
        var sb = new StringBuilder();
        sb.Append($"{info.Format} image — {count}, {info.PartitionScheme} partition scheme, capacity {capacity}.\n");
        foreach (var v in info.Volumes)
        {
            var detail = v.Label is null ? v.FileSystem : $"{v.FileSystem} · {v.Label}";
            sb.Append($"  Volume {v.Index} — {detail}");
            if (v.Capacity > 0)
                sb.Append($" ({SizeFormatter.FormatBytes(v.Used)} used of {SizeFormatter.FormatBytes(v.Capacity)})");
            sb.Append('\n');
        }
        return ToolResult.Ok(count, sb.ToString().TrimEnd('\n'));
    }

    /// <summary>The entries directly under one in-image folder — name, type, size — or the root's for an empty path.</summary>
    public static async Task<ToolResult> FolderAsync(DiskImageContents contents, string? path)
    {
        var inner = DiskEntry.Normalise(path);
        try
        {
            if (inner.Length > 0)
            {
                switch (await contents.FindAsync(inner))
                {
                    case null:                return ToolResult.Error($"No folder '{path}' in the disk.");
                    case { IsFolder: false }: return ToolResult.Error($"'{inner}' is a file, not a folder — use read_file to read it.");
                }
            }

            var entries = await contents.ListAsync(inner, DiskEntryOrder.ByName);
            if (entries.Count == 0)
                return ToolResult.Ok("empty folder", inner.Length == 0 ? "The disk root is empty." : $"'{inner}' is empty.");

            var sb = new StringBuilder();
            sb.Append(inner.Length == 0 ? "Disk root" : $"'{inner}'");
            sb.Append(". name | type | size\n");
            foreach (var e in entries.Take(MaxListedEntries))
                sb.Append(e.IsFolder
                    ? $"  {e.Name}/  <dir>\n"
                    : $"  {e.Name}  file  {SizeFormatter.FormatBytes(e.Size)}\n");
            if (entries.Count > MaxListedEntries) sb.Append($"  … ({entries.Count - MaxListedEntries} more)\n");

            var listed = Math.Min(entries.Count, MaxListedEntries);
            return ToolResult.Ok($"{listed} entr{(listed == 1 ? "y" : "ies")} listed", sb.ToString().TrimEnd('\n'));
        }
        catch (Exception ex) { return ToolResult.Error(inner.Length == 0 ? $"The disk root could not be read: {ex.Message}" : $"Could not list '{inner}': {ex.Message}"); }
    }

    /// <summary>The text of one in-image file; a folder, a missing entry, an oversized or a binary file is refused, never thrown.</summary>
    public static async Task<ToolResult> FileTextAsync(DiskImageContents contents, string path)
    {
        var inner = DiskEntry.Normalise(path);
        try
        {
            switch (await contents.FindAsync(inner))
            {
                case null:               return ToolResult.Error($"No file '{path}' in the disk.");
                case { IsFolder: true }: return ToolResult.Error($"'{inner}' is a folder — use list_files to list it.");
                case { Size: > MaxFileReadBytes } big:
                    return ToolResult.Error(
                        $"'{inner}' is {SizeFormatter.FormatBytes(big.Size)} — too large to read inline "
                      + $"(limit {SizeFormatter.FormatBytes(MaxFileReadBytes)}). Extract it instead.");
            }

            var bytes = await contents.ReadAllBytesAsync(inner);
            if (LooksBinary(bytes))
                return ToolResult.Error($"'{inner}' looks binary ({SizeFormatter.FormatBytes(bytes.LongLength)}) — not shown as text.");

            var text = DecodeText(bytes);
            return ToolResult.Ok($"read {inner} ({SizeFormatter.FormatBytes(bytes.LongLength)})", text.Length == 0 ? "(empty file)" : text);
        }
        catch (Exception ex) { return ToolResult.Error($"Could not read '{inner}': {ex.Message}"); }
    }

    /// <summary>NUL-byte heuristic: a text file has none in its first several KB.</summary>
    private static bool LooksBinary(byte[] bytes)
    {
        var n = Math.Min(bytes.Length, 8000);
        for (var i = 0; i < n; i++) if (bytes[i] == 0) return true;
        return false;
    }

    /// <summary>UTF-8 decode, dropping a leading BOM so it doesn't surface as a stray character.</summary>
    private static string DecodeText(byte[] bytes)
    {
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
    }
}
