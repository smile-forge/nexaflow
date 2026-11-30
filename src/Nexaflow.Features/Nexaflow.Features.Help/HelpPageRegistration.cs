using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Help;

namespace Nexaflow.Features.Help;

/// <summary>
/// The Help page: a showcase of what a page can do, opened beside it by the shell's Help button or F1. <c>topic</c> names the page
/// kind to explain — omit it for the list of every help page — and <c>query</c> searches as it opens. Neither says which tab this is,
/// only where to look, so a window keeps one Help tab and every open re-points it.
/// </summary>
/// <param name="shell">The runtime's shell.</param>
/// <param name="pages">The help pages, which the session hands over by the feature injection.</param>
internal sealed class HelpPageRegistration(IShellServices shell, IHelpPages pages) : IPageRegistration
{
    /// <summary>The pictures the pages show, decoded once for every window of the workspace.</summary>
    private readonly HelpPictures _pictures = new(pages);

    public static string StaticPageKind => IHelpPageModel.PageKind;

    public string PageKind => StaticPageKind;

    public IReadOnlyList<PageParameter> Parameters { get; } =
    [
        new("topic", "The page kind whose help to show, e.g. \"Text\" or \"FileSystem\"; omit it for the list of every help page.",
            Required: false, Identity: false),
        new("query", "Text to search for as the help opens: the page shown first, then every other help page.",
            Required: false, Identity: false),
    ];

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        var page = new Page { Title = pages.Title, Icon = "❓" };
        // Closes over the page rather than the params: the shell stamps PageParams after this returns, and a re-point
        // that lands before the tab is first shown has to be what the view model reads when it is.
        page.ViewModelFactory = () => new HelpViewModel(pages, _pictures, shell, page);
        return page;
    }
}
