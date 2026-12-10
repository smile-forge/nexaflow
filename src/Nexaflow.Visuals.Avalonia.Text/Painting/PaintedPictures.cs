namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// The kept pictures a paint drew (<see cref="Nexaflow.Markdown.Layout.LayoutKept"/>), held for as long as whoever painted keeps
/// what it painted — a surface, until it paints again. A kept picture is held only while something draws it, and an Avalonia drawing
/// context replays a picture rather than holding it, so the holding is said here: a picture the next paint does not draw is let go
/// with the last one, and one it does is drawn from what was kept rather than recorded anew.
/// </summary>
public sealed class PaintedPictures
{
    private readonly List<object> _held = [];

    /// <summary>How many pictures are held.</summary>
    public int Count => _held.Count;

    internal void Hold(object picture) => _held.Add(picture);
}
