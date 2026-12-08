using Nexaflow.Features.Font.Decoding;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Font.Models;

/// <summary>
/// Reads a font file into the families it holds, through the runtime's file system — so a font on this disk, in an archive or on a
/// location is read the same way, into memory, with nothing written anywhere. Raw sfnt files (<c>.ttf</c>, <c>.otf</c>, <c>.ttc</c>)
/// are read as they are; a wrapped format is first unwrapped by the <see cref="IFontFormatDecoder"/> that handles it. Adding a format
/// is one more decoder in <see cref="_decoders"/>.
/// <para>
/// A file never throws out of here: one that cannot be read comes back as a single <see cref="LoadedFont.Failed"/> family saying why.
/// </para>
/// </summary>
public sealed class FontFileReader
{
    private static readonly HashSet<string> RawSfntExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ttf", ".otf", ".ttc" };

    private readonly IReadOnlyList<IFontFormatDecoder> _decoders = [new WoffDecoder()];

    /// <summary>Whether a file with <paramref name="extension"/> (".woff") can be read.</summary>
    public bool IsSupported(string extension) =>
        RawSfntExtensions.Contains(extension) || _decoders.Any(d => d.CanDecode(extension));

    /// <summary>The families in the file at <paramref name="path"/>, in the order its faces are stored, each with its faces.</summary>
    public async Task<IReadOnlyList<LoadedFont>> ReadAsync(IVirtualFileSystem vfs, string path, CancellationToken ct = default)
    {
        var extension = Path.GetExtension(path);
        var decoder = RawSfntExtensions.Contains(extension) ? null : _decoders.FirstOrDefault(d => d.CanDecode(extension));
        if (decoder is null && !RawSfntExtensions.Contains(extension))
            return [LoadedFont.Failed(path, Str.Format("Font.Error.UnsupportedFormat", extension))];

        try
        {
            var bytes = await vfs.ReadAllBytesAsync(path, ct);
            var faces = await Task.Run(() =>
            {
                var sfnt = decoder is null ? bytes : decoder.DecodeToSfnt(new MemoryStream(bytes, writable: false));
                return OpenTypeReader.ReadFaces(sfnt, path);
            }, ct);

            var families = faces
                .GroupBy(f => f.FamilyName, StringComparer.OrdinalIgnoreCase)
                .Select(family => LoadedFont.FromFile(path, decoded: decoder is not null, [.. family]))
                .ToList();
            return families.Count > 0 ? families : [LoadedFont.Failed(path, Str.Get("Font.Error.NoFamilies"))];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [LoadedFont.Failed(path, ex.Message)];
        }
    }
}
