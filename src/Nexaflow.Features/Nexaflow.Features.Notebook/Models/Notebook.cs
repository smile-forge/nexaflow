using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Notebook.Models;

/// <summary>What a notebook cell is. Code cells carry source in the kernel language; markdown cells carry
/// markdown; raw cells are verbatim text.</summary>
public enum NotebookCellKind { Code, Markdown, Raw }

/// <summary>What a stored code-cell output is: console <see cref="Stream"/> text, a <see cref="Text"/>
/// (execute-result / display-data text/plain) payload, an <see cref="Image"/>, or an <see cref="Error"/>
/// (exception + traceback).</summary>
public enum NotebookOutputKind { Stream, Text, Image, Error }

/// <summary>
/// One decoded code-cell output. <see cref="Text"/> is the human-readable payload, with the terminal's colour codes taken out; for an
/// <see cref="NotebookOutputKind.Image"/> output it is the image's MIME type.
/// </summary>
public sealed record NotebookOutput(NotebookOutputKind Kind, string Text)
{
    /// <summary>The stream a <see cref="NotebookOutputKind.Stream"/> output was written to — <c>stdout</c>, <c>stderr</c> — or null.</summary>
    public string? Stream { get; init; }

    /// <summary>An image output's bytes, where it is a picture the page can draw (PNG, JPEG, GIF, BMP, WebP); null for anything else.</summary>
    public byte[]? Picture { get; init; }

    /// <summary>
    /// Whether this is the plain text a picture in the same result stands in for — Jupyter's <c>&lt;Figure size 640x480&gt;</c>. Kept for a
    /// reader of text, which has no picture; not drawn beside the picture it describes.
    /// </summary>
    public bool StandsInForPicture { get; init; }

    /// <summary>The text as the page shows it: without the line break a printed line ends on, which would only leave a blank row under it.</summary>
    public string ShownText => Text.TrimEnd('\r', '\n');

    public bool HasPicture => Picture is not null;

    /// <summary>Text the kernel wrote — printed, a result, an error — rather than a picture.</summary>
    public bool IsPrinted => Kind != NotebookOutputKind.Image;

    /// <summary>A picture the page cannot draw — an SVG, say — which it can only name by its type.</summary>
    public bool IsPictureOnlyNamed => Kind == NotebookOutputKind.Image && Picture is null;

    public bool IsError => Kind == NotebookOutputKind.Error;

    /// <summary>Written to the error stream: warnings and progress, mostly — set apart from what the code printed.</summary>
    public bool IsStandardError => Kind == NotebookOutputKind.Stream && string.Equals(Stream, "stderr", StringComparison.Ordinal);
}

/// <summary>One parsed cell: its kind, its (decoded, joined) source, a code cell's execution count, and any
/// stored outputs (empty for markdown/raw cells and un-run code cells).</summary>
public sealed record NotebookCell(
    NotebookCellKind Kind, string Source, int? ExecutionCount, IReadOnlyList<NotebookOutput> Outputs)
{
    private static readonly IReadOnlyDictionary<string, byte[]> NoAttachments = new Dictionary<string, byte[]>();

    /// <summary>
    /// The pictures the cell carries inside the notebook (nbformat <c>attachments</c>), by the name its markdown gives them after
    /// <c>attachment:</c> — a picture pasted into a markdown cell lives here rather than beside the file.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]> Attachments { get; init; } = NoAttachments;
}

/// <summary>A parsed notebook: the kernel's tree-sitter grammar id (e.g. "python") and its cells in order.</summary>
public sealed partial record NotebookDocument(string GrammarId, IReadOnlyList<NotebookCell> Cells)
{
    public static readonly NotebookDocument Empty = new("python", []);

    /// <summary>Picture types an output can carry that the page draws.</summary>
    private static readonly HashSet<string> Drawn = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/gif", "image/bmp", "image/webp",
    };

    public int CodeCellCount => Cells.Count(cell => cell.Kind == NotebookCellKind.Code);

    public int MarkdownCellCount => Cells.Count(cell => cell.Kind == NotebookCellKind.Markdown);

    /// <summary>
    /// Reads the notebook at <paramref name="path"/> through the runtime's file system — on disk, in an archive or on a location — and parses
    /// it, both away from the thread that asked: a notebook of plots is megabytes of encoded pictures. Null where it cannot be read.
    /// </summary>
    public static async Task<NotebookDocument?> ReadAsync(IVirtualFileSystem files, string path, CancellationToken ct = default)
    {
        string json;
        try { json = await files.ReadAllTextAsync(path, ct: ct).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }

        return await Task.Run(() => Parse(json), ct).ConfigureAwait(false);
    }

    /// <summary>Parses an <c>.ipynb</c> (nbformat JSON). Cell <c>source</c> (a string or array of line-strings)
    /// is decoded — JSON escapes resolved, lines joined — so the real multi-line source is recovered. Never
    /// throws: a malformed notebook yields <see cref="Empty"/>.</summary>
    public static NotebookDocument Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Empty;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Empty;

            var grammar = Kernel(root) ?? "python";
            var cells = new List<NotebookCell>();
            if (root.TryGetProperty("cells", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var cell in arr.EnumerateArray())
                {
                    if (cell.ValueKind != JsonValueKind.Object) continue;
                    int? exec = cell.TryGetProperty("execution_count", out var ec) && ec.ValueKind == JsonValueKind.Number
                        ? ec.GetInt32() : null;
                    cells.Add(new NotebookCell(CellKind(cell), DecodeSource(cell), exec, DecodeOutputs(cell))
                    {
                        Attachments = DecodeAttachments(cell),
                    });
                }
            return new NotebookDocument(grammar, cells);
        }
        catch { return Empty; }
    }

    private static NotebookCellKind CellKind(JsonElement cell)
    {
        var t = cell.TryGetProperty("cell_type", out var ct) && ct.ValueKind == JsonValueKind.String ? ct.GetString() : "code";
        return t switch { "markdown" => NotebookCellKind.Markdown, "raw" => NotebookCellKind.Raw, _ => NotebookCellKind.Code };
    }

    /// <summary>Joins a cell's <c>source</c> (a string or array of line-strings), decoding JSON escapes.</summary>
    private static string DecodeSource(JsonElement cell)
        => cell.TryGetProperty("source", out var src) ? JoinStringOrArray(src) : "";

    /// <summary>Joins an nbformat value that may be a single string or an array of line-strings
    /// (<c>source</c>, stream <c>text</c>, a traceback…), decoding JSON escapes.</summary>
    private static string JoinStringOrArray(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String) return el.GetString() ?? "";
        if (el.ValueKind != JsonValueKind.Array) return "";
        var sb = new StringBuilder();
        foreach (var line in el.EnumerateArray())
            if (line.ValueKind == JsonValueKind.String) sb.Append(line.GetString());
        return sb.ToString();
    }

    /// <summary>What a kernel wrote, as text: joined, with the terminal colour codes a traceback is written in taken out.</summary>
    private static string Printed(JsonElement el) => TerminalColours().Replace(JoinStringOrArray(el), string.Empty);

    /// <summary>
    /// Decodes a code cell's <c>outputs</c> array (nbformat 4): stream text, execute-result / display-data text and pictures, and errors
    /// (ename/evalue + traceback). A result drawn as a picture keeps its text as the picture's stand-in, and the first picture the page can
    /// draw is decoded; any other picture is noted by its type. Non-code cells and un-run cells have no <c>outputs</c> and yield an empty list.
    /// </summary>
    private static IReadOnlyList<NotebookOutput> DecodeOutputs(JsonElement cell)
    {
        if (!cell.TryGetProperty("outputs", out var outs) || outs.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<NotebookOutput>();
        foreach (var o in outs.EnumerateArray())
        {
            if (o.ValueKind != JsonValueKind.Object) continue;
            var type = o.TryGetProperty("output_type", out var ot) && ot.ValueKind == JsonValueKind.String
                ? ot.GetString() : null;
            switch (type)
            {
                case "stream":
                {
                    var name = o.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                        ? n.GetString() : null;
                    var text = o.TryGetProperty("text", out var t) ? Printed(t) : "";
                    list.Add(new NotebookOutput(NotebookOutputKind.Stream, text) { Stream = string.IsNullOrEmpty(name) ? null : name });
                    break;
                }
                case "execute_result":
                case "display_data":
                    if (o.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                        DecodeData(data, list);
                    break;
                case "error":
                {
                    var ename  = o.TryGetProperty("ename",  out var en) && en.ValueKind == JsonValueKind.String ? en.GetString() : "";
                    var evalue = o.TryGetProperty("evalue", out var ev) && ev.ValueKind == JsonValueKind.String ? ev.GetString() : "";
                    var header = $"{ename}: {evalue}".Trim(':', ' ');
                    var trace  = o.TryGetProperty("traceback", out var tb) ? Printed(tb) : "";
                    list.Add(new NotebookOutput(NotebookOutputKind.Error,
                        string.IsNullOrEmpty(trace) ? header : $"{header}\n{trace}"));
                    break;
                }
            }
        }
        return list;
    }

    /// <summary>One result's representations: its text, then each picture — the first the page can draw decoded, the rest noted by type.</summary>
    private static void DecodeData(JsonElement data, List<NotebookOutput> list)
    {
        var pictures = new List<NotebookOutput>();
        byte[]? drawn = null;
        foreach (var prop in data.EnumerateObject())
        {
            if (!prop.Name.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) continue;

            var picture = drawn is null && Drawn.Contains(prop.Name) ? Decoded(prop.Value) : null;
            drawn ??= picture;
            pictures.Add(new NotebookOutput(NotebookOutputKind.Image, prop.Name) { Picture = picture });
        }

        if (data.TryGetProperty("text/plain", out var plain))
            list.Add(new NotebookOutput(NotebookOutputKind.Text, Printed(plain)) { StandsInForPicture = drawn is not null });
        list.AddRange(pictures);
    }

    /// <summary>Base64 an nbformat value carries — a string, or one split over lines — as bytes; null where it is not base64.</summary>
    private static byte[]? Decoded(JsonElement el)
    {
        var encoded = JoinStringOrArray(el);
        if (encoded.Length == 0) return null;
        try { return Convert.FromBase64String(encoded); }
        catch (FormatException) { return null; }
    }

    /// <summary>A markdown cell's <c>attachments</c>: each name, and the first picture under it the page can draw.</summary>
    private static IReadOnlyDictionary<string, byte[]> DecodeAttachments(JsonElement cell)
    {
        if (!cell.TryGetProperty("attachments", out var attachments) || attachments.ValueKind != JsonValueKind.Object)
            return new Dictionary<string, byte[]>();

        var named = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var attachment in attachments.EnumerateObject())
        {
            if (attachment.Value.ValueKind != JsonValueKind.Object) continue;
            foreach (var bundle in attachment.Value.EnumerateObject())
                if (Drawn.Contains(bundle.Name) && Decoded(bundle.Value) is { } bytes)
                {
                    named[attachment.Name] = bytes;
                    break;
                }
        }
        return named;
    }

    /// <summary>The kernel language (<c>metadata.kernelspec.language</c> / <c>language_info.name</c>) mapped to
    /// a tree-sitter grammar id, defaulting to python.</summary>
    private static string? Kernel(JsonElement root)
    {
        if (root.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            if (meta.TryGetProperty("kernelspec", out var ks) && ks.ValueKind == JsonValueKind.Object
                && ks.TryGetProperty("language", out var l) && l.ValueKind == JsonValueKind.String)
                return NormalizeKernel(l.GetString());
            if (meta.TryGetProperty("language_info", out var li) && li.ValueKind == JsonValueKind.Object
                && li.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                return NormalizeKernel(n.GetString());
        }
        return "python";
    }

    private static string NormalizeKernel(string? kernel)
    {
        if (string.IsNullOrWhiteSpace(kernel)) return "python";
        var k = kernel.ToLowerInvariant();
        if (k.Contains("python") || k == "ipython") return "python";
        return k switch
        {
            "ruby"                 => "ruby",
            "javascript" or "node" => "javascript",
            "typescript"           => "typescript",
            "csharp" or "c#"       => "c-sharp",
            _                      => "python",
        };
    }

    /// <summary>A terminal's control sequences (ESC [ … letter): the colours IPython writes a traceback in.</summary>
    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex TerminalColours();
}
