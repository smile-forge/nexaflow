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
/// A picture written into a document's own source (<see cref="EmbeddedPicture"/>), decoded into something to draw by the picture decoders
/// (<see cref="PictureDecoding"/>): a PNG, a JPEG or a bitmap, and a Windows metafile — which no decoder reads — laid as the marks it draws,
/// at the size RTF says beside it where it carries no header saying so.
///
/// <para>
/// <strong>Decoded once.</strong> A document is laid out again whenever its room changes, and the same reading of it holds the same
/// pictures, so what each decodes to is kept for as long as the picture is.
/// </para>
/// </summary>
public static class EmbeddedPictures
{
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
                "image/emf" or "image/wmf" => PictureDecoding.MetafilePainted(picture.Bytes, picture.Metafile),
                _ => PictureDecoding.Decode(picture.Bytes),
            };
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or ExternalException or OverflowException)
        {
            // Not a picture, or not one this machine reads: nothing is drawn for it.
            return null;
        }
    }


}
