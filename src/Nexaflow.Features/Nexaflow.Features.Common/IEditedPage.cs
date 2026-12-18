namespace Nexaflow.Features.Common;

/// <summary>
/// A page that changes a file and holds the changes until they are saved: an editor. The assistant asks a page it made
/// without a tab whether changes are waiting, and has them saved; a page that changes nothing needs nothing of this.
/// </summary>
public interface IEditedPage
{
    /// <summary>True while the page holds changes not yet written to its file.</summary>
    bool HoldsUnsavedEdits { get; }

    /// <summary>Writes the page's changes to its file: true when nothing is left unsaved.</summary>
    Task<bool> SaveEditsAsync(CancellationToken ct);
}
