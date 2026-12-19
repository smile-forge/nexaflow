namespace Nexaflow.FilePane;

/// <summary>
/// What a page asks of its pane's list beyond a column's order: the place's rows gathered under headings, each heading's rows
/// in the order it wants — a browser's Smart view. The list shows the headings (<see cref="FilePaneSection"/>), the rows of
/// the open ones, and any <see cref="FilePaneStack"/> an arrangement gathered files into; the place's own rows
/// (<see cref="FilePaneListing.Entries"/>) stay as they are, so everything that reads them is untouched.
/// <para>
/// Asked again whenever the place's rows change, and off the UI thread for a large place, so it reads only what it is handed
/// and what it keeps itself, and keeps that safe to read from any thread.
/// </para>
/// </summary>
public interface IFilePaneArrangement
{
    /// <summary>The groups to show, in order. One group is shown without its heading.</summary>
    IReadOnlyList<FilePaneArrangedGroup> Arrange(FilePaneArrangeRequest request);

    /// <summary>
    /// Raised on the UI thread when it would arrange a place differently now — something it looked up without waiting has
    /// arrived — so the list asks again.
    /// </summary>
    event Action? Changed;
}

/// <summary>A place to arrange: its path, every row it lists in the pane's own order, and how names compare there.</summary>
public sealed record FilePaneArrangeRequest(string Folder, IReadOnlyList<FilePaneItem> Rows, StringComparer Names);

/// <summary>
/// A heading and the rows beneath it, in the order shown. <paramref name="Key"/> is what the heading is known by from one
/// reading of the place to the next — how its being shut or open is remembered — and <paramref name="StartsShut"/> whether it
/// is shut until the reader opens it.
/// </summary>
public sealed record FilePaneArrangedGroup(string Key, string Heading, IReadOnlyList<FilePaneItem> Rows, bool StartsShut = false);
