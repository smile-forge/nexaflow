using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Nexaflow.Features.Svg.Loaders;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.Svg.Models;

/// <summary>
/// The SVG file a page shows, as the page reads and describes it: read once through the runtime's file system — on disk, in an archive
/// or on a location — refused past a size whose drawing could balloon, made into <see cref="SvgArtwork"/> off the UI thread, and put
/// into words for the assistant. Owns the artwork, and lets it go with itself.
/// </summary>
public sealed class SvgFile : IDisposable
{
    /// <summary>Files larger than this are not drawn — a pathological SVG can expand into an enormous picture. Its size still shows,
    /// with why the drawing does not.</summary>
    internal const long MaxRenderBytes = 64L * 1024 * 1024;

    private readonly IVirtualFileSystem _vfs;
    private readonly SvgLoader _loader;
    private Task? _reading;

    public SvgFile(string path, IVirtualFileSystem vfs, SvgLoader loader)
    {
        Path    = path;
        _vfs    = vfs;
        _loader = loader;
    }

    public string Path { get; }

    /// <summary>The file's name as its file system shows it.</summary>
    public string Name => _vfs.GetDisplayName(Path);

    /// <summary>The file's size, formatted; for a <c>.svgz</c> the compressed size.</summary>
    public string SizeText { get; private set; } = string.Empty;

    /// <summary>The artwork once read; null until then, and when the file could not be drawn at all.</summary>
    public SvgArtwork? Artwork { get; private set; }

    /// <summary>Why the file shows nothing, in the reader's words; null when it drew.</summary>
    public string? Failure { get; private set; }

    /// <summary>The declared width × height, as authored; the drawn extent where the document gives none.</summary>
    public string DimensionsText => Artwork is { } art
        ? $"{art.DeclaredWidth ?? Figure(art.Width)} × {art.DeclaredHeight ?? Figure(art.Height)}"
        : string.Empty;

    /// <summary>The declared viewBox; empty where the document gives none.</summary>
    public string ViewBoxText => Artwork?.ViewBox?.Trim() ?? string.Empty;

    public bool HasViewBox => ViewBoxText.Length > 0;

    public int ElementCount => Artwork?.ElementCount ?? 0;

    /// <summary>Reads the file once: every caller awaits the same read.</summary>
    public Task ReadAsync() => _reading ??= ReadOnceAsync();

    private async Task ReadOnceAsync()
    {
        try
        {
            long size = 0;
            try { size = (await _vfs.GetEntryAsync(Path).ConfigureAwait(false))?.Size ?? 0; } catch (IOException) { /* size is cosmetic */ }
            SizeText = SizeFormatter.FormatBytes(size);

            if (size > MaxRenderBytes)
            {
                Failure = Str.Format("Svg.Error.TooLargeFormat", SizeText);
                return;
            }

            var content = await _vfs.ReadAllBytesAsync(Path).ConfigureAwait(false);
            Artwork = await Task.Run(() => _loader.Load(content)).ConfigureAwait(false);

            if (Artwork.IsEmpty) Failure = Str.Get("Svg.Error.NothingToRender");
        }
        catch (Exception ex)
        {
            Failure = Str.Format("Svg.Error.OpenFailedFormat", ex.Message);
        }
    }

    /// <summary>The artwork as a PNG for the assistant to look at, rasterized off the UI thread; null when there is nothing to show.</summary>
    public Task<byte[]?> RenderPngAsync(int longestSide) =>
        Artwork is { IsEmpty: false } art ? Task.Run(() => art.ToPng(longestSide)) : Task.FromResult<byte[]?>(null);

    /// <summary>The figures the <c>get_svg_info</c> tool reports, a line each.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Name} — SVG vector image");
        sb.AppendLine($"Size: {DimensionsText}.");
        if (HasViewBox) sb.AppendLine($"viewBox: {ViewBoxText}.");
        sb.AppendLine($"Drawable elements: {ElementCount:N0}.");
        sb.Append($"File size: {SizeText}.");
        return sb.ToString();
    }

    /// <summary>What the assistant is told of the page once the file has been read.</summary>
    public string Context()
    {
        if (Failure is not null) return $"SVG \"{Name}\": failed to load — {Failure}";

        var viewBox = HasViewBox ? $", viewBox {ViewBoxText}" : "";
        return $"SVG image \"{Name}\": {DimensionsText}{viewBox}, {ElementCount:N0} drawable element(s), {SizeText}. " +
               "Vector art drawn with Skia.";
    }

    private static string Figure(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    public void Dispose() => Artwork?.Dispose();
}
