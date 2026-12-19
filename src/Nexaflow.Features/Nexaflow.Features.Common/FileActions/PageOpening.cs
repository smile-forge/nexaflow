namespace Nexaflow.Features.Common;

/// <summary>
/// A page a file is shown in: the page kind and the parameters its tab is opened with. A viewer's file action names it
/// (<see cref="IFileAction.ViewerPageFor"/>) and opens its tab with it; the assistant makes the same page without a tab, to
/// use the viewer's own tools on a file in a folder the user has open.
/// </summary>
public sealed record PageOpening(string PageKind, Dictionary<string, string> Parameters)
{
    /// <summary>Opens <paramref name="page"/> in a tab: false where there is none, a file the action does not show.</summary>
    public static Task<bool> InTab(IShellServices shell, PageOpening? page)
    {
        if (page is null) return Task.FromResult(false);
        shell.OpenTab(page.PageKind, page.Parameters);
        return Task.FromResult(true);
    }
}
