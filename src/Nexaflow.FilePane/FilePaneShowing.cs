namespace Nexaflow.FilePane;

/// <summary>
/// What a pane shows of what its places hold: the rows a place hides (<see cref="FilePaneItem.IsHidden"/>), or not. One per
/// pane, read by its list and by every node of its tree, so the two always agree.
/// </summary>
public sealed class FilePaneShowing
{
    /// <summary>Whether hidden and system rows are shown. Every row is, until the pane's host says otherwise.</summary>
    public bool ShowsHidden { get; set; } = true;

    /// <summary>Whether <paramref name="item"/> is shown.</summary>
    public bool Shows(FilePaneItem item) => ShowsHidden || !item.IsHidden;
}
