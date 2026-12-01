using System;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The pictures a document names, as whatever shows the document is handed them: their bytes, which it decodes in its own toolkit.
/// Where they come from — a file beside the document, a language pack, an archive, a location — is the host's.
/// <para>
/// A picture is asked for while the page is laid out, which nothing may wait on: one at hand is answered at once, and one still on
/// its way is answered as none, with <see cref="Arrived"/> raised once it has come, so the page is laid out again.
/// </para>
/// </summary>
public interface IContentPictures
{
    /// <summary>
    /// The bytes of the picture <paramref name="named"/>, or null where the name means none — or one still on its way. The same
    /// picture is answered with the same array, so it is decoded once.
    /// </summary>
    byte[]? Named(string named);

    /// <summary>A picture answered as none while it was on its way has come. Raised on whichever thread fetched it.</summary>
    event EventHandler? Arrived;
}
