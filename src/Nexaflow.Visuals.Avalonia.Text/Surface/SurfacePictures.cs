using System.Runtime.CompilerServices;
using Avalonia.Media;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// The pictures a document names, as the surface draws them: the bytes its host reads (<see cref="IContentPictures"/>), decoded whole —
/// so nothing is held open behind the document — and immutable, so any thread can draw them and every view of the page shares them. The
/// same bytes are decoded once.
/// </summary>
internal static class SurfacePictures
{
    /// <summary>What one host's bytes decoded to: the picture, or null for bytes this machine does not read as one.</summary>
    private sealed record Decoded(IImage? Picture);

    private static readonly ConditionalWeakTable<byte[], Decoded> Held = [];

    /// <summary>Where the engine finds a picture <paramref name="pictures"/> names: its bytes, decoded.</summary>
    public static Func<string, LayoutPicture?> Finding(IContentPictures? pictures) => named =>
    {
        if (pictures is null) return null;

        byte[]? bytes;
        try
        {
            bytes = pictures.Named(named);
        }
        catch (Exception)
        {
            // A host that threw looking for a picture has answered nothing; losing the document over it would be the renderer taking the
            // host's bug personally. The words written instead of the picture are drawn.
            return null;
        }

        return bytes is not null && Held.GetValue(bytes, static read => new Decoded(EmbeddedPictures.Metafile(read) ?? PictureDecoding.Decode(read))).Picture is { } picture
            ? AvaloniaPicture.Of(picture)
            : null;
    };
}
