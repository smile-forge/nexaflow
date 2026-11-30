namespace Nexaflow.Markdown.Mermaid;

/// <summary>
/// A Mermaid diagram as Nexaflow draws it, away from every window: whether it draws as written, the words it draws, and a picture
/// of it beside another — what a figure drawn again as a diagram is checked against. Measuring and painting are the platform's,
/// so it is the UI app that supplies one; any thread may ask, and the picture work runs on a thread of its own.
/// </summary>
public interface IDiagramPictures
{
    /// <summary>Whether <paramref name="mermaid"/> is read and laid out as written, without a trouble.</summary>
    bool Draws(string mermaid);

    /// <summary>Every run of words <paramref name="mermaid"/> draws, in the order it draws them.</summary>
    Task<IReadOnlyList<string>> WordsAsync(string mermaid);

    /// <summary>
    /// The picture in <paramref name="figure"/> on the left under an A and <paramref name="mermaid"/> drawn on the right under a
    /// B, as one PNG on white — one picture, so a model shown one at a time sees both.
    /// </summary>
    Task<byte[]> SideBySideAsync(byte[] figure, string mermaid);
}
