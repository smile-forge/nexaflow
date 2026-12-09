using Nexaflow.FilePane;

namespace Nexaflow.Features.Common.FileSystems;

/// <summary>
/// Opens a file as a double-click in a file pane opens it, wherever the file is: a container that is browsed in place — an archive —
/// comes back to be browsed; anything else opens as the file map says, in Nexaflow's viewer for it or by its default action, on a
/// copy fetched to this computer where Windows reaches it by no path. A provider whose places hold files that any viewer reads hands
/// its opens here, so a file opens one way wherever it is.
/// </summary>
[ServedByAFeature]
public interface IFileOpener
{
    /// <summary>Opens <paramref name="path"/>, or says it is to be browsed into.</summary>
    ValueTask<FilePaneOpening> OpenAsync(string path, CancellationToken ct);
}
