using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Visuals.Text.Surface;

/// <summary>
/// The pictures a document names, as the surface draws them: the bytes its host reads (<see cref="IContentPictures"/>), decoded
/// whole and frozen — whole so nothing is held open behind the document, frozen so any thread can draw it and every view of the
/// page shares it. The same bytes are decoded once.
/// </summary>
internal static class SurfacePictures
{
    /// <summary>What one host's bytes decoded to: the picture, or null for bytes this machine does not read as one.</summary>
    private sealed record Decoded(ImageSource? Picture);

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
            // A host that threw looking for a picture has answered nothing; losing the document over it would be the renderer
            // taking the host's bug personally. The words written instead of the picture are drawn.
            return null;
        }

        return bytes is not null && Held.GetValue(bytes, Decode).Picture is { } picture ? WpfPicture.Of(picture) : null;
    };

    private static Decoded Decode(byte[] bytes)
    {
        try
        {
            var read = new BitmapImage();

            read.BeginInit();
            read.CacheOption  = BitmapCacheOption.OnLoad;
            read.StreamSource = new MemoryStream(bytes, writable: false);
            read.EndInit();
            read.Freeze();

            return new Decoded(read);
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException or IOException)
        {
            // Not a picture, or not one this machine can read. The words written instead of it are the answer.
            return new Decoded(null);
        }
    }
}
