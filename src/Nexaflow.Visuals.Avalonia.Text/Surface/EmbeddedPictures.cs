using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Markdown.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A picture written into a document's own source (<see cref="EmbeddedPicture"/>), decoded into something to draw: a PNG, a JPEG or a
/// bitmap by the picture decoders (<see cref="PictureDecoding"/>), and a Windows metafile — which no decoder reads — played onto a picture by
/// the system (<see cref="ISystemPictures"/>), as the WPF surface plays it. Where the system plays none, a metafile is not drawn.
///
/// <para>
/// <strong>Decoded once.</strong> A document is laid out again whenever its room changes, and the same reading of it holds the same
/// pictures, so what each decodes to is kept for as long as the picture is.
/// </para>
/// </summary>
public static class EmbeddedPictures
{
    /// <summary>The widest or tallest a metafile is played at, in pixels, whatever size it says it is.</summary>
    private const int Largest = 4096;

    private static readonly ConditionalWeakTable<EmbeddedPicture, Decoding> Decoded = new();

    /// <summary>What was made of one picture: the picture, or nothing where its bytes are not a picture this machine reads — and the last size it was drawn at.</summary>
    private sealed class Decoding(AvaloniaPicture? picture)
    {
        public AvaloniaPicture? Picture { get; } = picture;

        /// <summary>What it was last drawn as, and at which text size — swapped whole, so a thread reading it sees one or the other.</summary>
        public SizedPicture? Sized { get; set; }
    }

    /// <summary>A picture as drawn for text of one size.</summary>
    private sealed record SizedPicture(double TextSize, AvaloniaPicture Picture);

    /// <summary>
    /// <paramref name="picture"/>, decoded and drawn at the size its writer asked for — measured in the size the source calls ordinary text,
    /// which is drawn at <paramref name="textSize"/> — or its own size where they did not say. Null where its bytes are not a picture this
    /// machine can read.
    /// </summary>
    public static AvaloniaPicture? Drawn(EmbeddedPicture picture, double textSize)
    {
        var decoding = Decoded.GetValue(picture, static read => new Decoding(Decode(read)));
        if (decoding.Picture is not { } decoded) return null;

        // The one drawn at this size last time, so a document laid out again draws the same picture rather than one that looks the same.
        if (decoding.Sized is { } kept && kept.TextSize == textSize) return kept.Picture;

        var (wide, tall) = Size(picture, decoded, textSize);

        // Drawn at the size asked for rather than resampled to it, so it stays as sharp as its pixels allow.
        var drawn = Math.Abs(wide - decoded.Width) >= 0.5 || Math.Abs(tall - decoded.Height) >= 0.5 ? new AvaloniaPicture(decoded.Image, wide, tall) : decoded;

        decoding.Sized = new SizedPicture(textSize, drawn);
        return drawn;
    }

    /// <summary>How big it is drawn: as asked, keeping its shape where only one side was asked for.</summary>
    private static (double Wide, double Tall) Size(EmbeddedPicture picture, AvaloniaPicture decoded, double textSize)
    {
        var wide = picture.Width is > 0 ? picture.Width.Value * textSize : (double?)null;
        var tall = picture.Height is > 0 ? picture.Height.Value * textSize : (double?)null;

        if (wide is null && tall is null) return (decoded.Width, decoded.Height);

        var aspect = decoded.Height > 0 ? decoded.Width / decoded.Height : 1;

        return (wide ?? tall!.Value * aspect, tall ?? wide!.Value / aspect);
    }

    private static AvaloniaPicture? Decode(EmbeddedPicture picture)
    {
        try
        {
            return picture.MediaType switch
            {
                "image/emf" => Enhanced(picture.Bytes),
                "image/wmf" => Windows(picture.Bytes, picture.Metafile),
                _ => PictureDecoding.Decode(picture.Bytes),
            };
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or ExternalException or OverflowException)
        {
            // Not a picture, or not one this machine reads: nothing is drawn for it.
            return null;
        }
    }

    // ── Metafiles ───────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="bytes"/> played as the Windows metafile they are — an enhanced one (EMF), or one of the older kind (WMF), with the header a
    /// placeable one carries its size in or without — onto a picture; null where they are no metafile, or one the system cannot play. What a document
    /// keeps a picture as in a file of its own, an embedded object's preview most of all.
    /// </summary>
    public static AvaloniaPicture? Metafile(byte[] bytes)
    {
        try
        {
            // An enhanced metafile opens with its header record (type 1), " EMF" forty bytes in.
            if (bytes.Length >= 44 && BitConverter.ToInt32(bytes, 0) == 1 && BitConverter.ToUInt32(bytes, 40) == 0x464D4520)
                return Enhanced(bytes);

            // A placeable one opens with its key, then where it is drawn and how many of its units make an inch; the metafile itself follows.
            if (bytes.Length > 22 && BitConverter.ToUInt32(bytes, 0) == 0x9AC6CDD7)
            {
                var (left, top, right, bottom) = (BitConverter.ToInt16(bytes, 6), BitConverter.ToInt16(bytes, 8), BitConverter.ToInt16(bytes, 10), BitConverter.ToInt16(bytes, 12));
                var inch = Math.Max(1, (int)BitConverter.ToUInt16(bytes, 14));
                var size = new PictureMetafile(Anisotropic, (right - left) * 2540 / inch, (bottom - top) * 2540 / inch);
                return Windows(bytes[22..], size);
            }

            // One with no such header opens with where it is kept (1, in memory; 2, on disk) and its header's length in words, nine.
            if (bytes.Length >= 18 && BitConverter.ToUInt16(bytes, 0) is 1 or 2 && BitConverter.ToUInt16(bytes, 2) == 9)
                return Windows(bytes, null);

            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ExternalException or OverflowException)
        {
            return null;
        }
    }

    /// <summary><c>MM_ANISOTROPIC</c>: what a placeable metafile is played in, stretched to the size its header says.</summary>
    private const int Anisotropic = 8;

    /// <summary>An enhanced metafile played by the system; null where it plays none.</summary>
    private static AvaloniaPicture? Enhanced(byte[] bytes)
        => SystemPictures.Current?.PlayEnhanced(bytes, Largest) is { } played ? SystemPictures.Picture(played) : null;

    /// <summary>A Windows metafile played by the system as <paramref name="played"/> says; null where it plays none.</summary>
    private static AvaloniaPicture? Windows(byte[] bytes, PictureMetafile? played)
        => SystemPictures.Current?.PlayWindows(bytes, played, Largest) is { } drawn ? SystemPictures.Picture(drawn) : null;
}
