using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// Windows' own picture formats, played here rather than by the system: an enhanced metafile — and the EMF+ it carries — or a Windows
/// metafile, placeable or not, laid as a tree of what it draws, at its own size in device-independent pixels.
/// </summary>
public static class MetafilePictures
{
    /// <summary>Whether <paramref name="bytes"/> open as an enhanced or a Windows metafile does.</summary>
    public static bool Names(ReadOnlySpan<byte> bytes) => EmfPlayer.Names(bytes) || WmfPlayer.Names(bytes);

    /// <summary>
    /// The metafile laid, and its size; null where it is no metafile or says nothing of how big it is. A Windows metafile written with no
    /// header of its own is sized as <paramref name="played"/> says, where it says.
    /// </summary>
    public static (LayoutTree Tree, double Width, double Height)? Laid(ILayoutMedium medium, byte[] bytes, PictureMetafile? played = null) =>
        EmfPlayer.Names(bytes) ? EmfPlayer.Laid(medium, bytes) : WmfPlayer.Laid(medium, bytes, played);
}
