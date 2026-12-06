using Nexaflow.Features.Common;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Web;

/// <summary>
/// The Web page: a web address or an HTML file, from its "path" parameter, or the workspace's home page without one. It is in
/// the page catalog as "Web" on that home page, which is what "/web" in the AI bar and a Web button on the ribbon open. The tab's
/// title and breadcrumb follow the page as it moves (<see cref="WebPageChrome"/>).
/// </summary>
public sealed class HtmlTabRegistration(IShellServices shell, IVirtualFileSystem files, WebConfig config) : IPageRegistration
{
    public static string StaticPageKind => "Html";
    public string PageKind => StaticPageKind;

    public IReadOnlyList<PageParameter> Parameters =>
    [
        new("path", "Full path of an HTML file, or a web address (http or https). Without one, the workspace's home page.",
            Required: false, OnDisk: true),
    ];

    /// <summary>Openable with nothing given: on the home page.</summary>
    public bool CanBeContextItem => true;

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        var url  = pageParams?.GetValueOrDefault("path") is { Length: > 0 } given ? given : config.HomePageAddress().AbsoluteUri;
        var page = new Page
        {
            Icon  = "🌐",
            Title = WebPageChrome.Title(url, null),
        };
        // Initial crumbs are static (nothing navigated yet); they're rebuilt with live navigation once the
        // first navigation fires.
        foreach (var crumb in WebPageChrome.Crumbs(url, _ => { }))
            page.Breadcrumbs.Add(crumb);

        page.ViewModelFactory = () =>
        {
            var vm = new HtmlViewModel(url, files, shell);
            vm.PageChanged += () => UpdateChrome(page, vm);
            return vm;
        };
        return page;
    }

    /// <summary>
    /// The catalog's one Web page: titled "Web", so "/web" finds it, and opened on the home page — named in its parameters, so a
    /// tab already on the home page is the one brought forward.
    /// </summary>
    public IReadOnlyList<Page> CreatePageDefinitions(Dictionary<string, string>? pageParams = null)
    {
        if (pageParams is not null) return [CreatePageDefinition(pageParams)];

        var home = new Dictionary<string, string> { ["path"] = config.HomePageAddress().AbsoluteUri };
        var page = CreatePageDefinition(home);
        page.Title      = Str.Get("Web.Page.Title");
        page.PageParams = home;
        return [page];
    }

    /// <summary>Refreshes the tab title and breadcrumb from the page's current URL + page title.</summary>
    private static void UpdateChrome(Page page, HtmlViewModel vm)
    {
        var url = vm.CurrentUrl;
        if (string.IsNullOrEmpty(url)) return;

        page.Title = WebPageChrome.Title(url, vm.PageTitle);

        page.Breadcrumbs.Clear();
        foreach (var crumb in WebPageChrome.Crumbs(url, vm.NavigateTo))
            page.Breadcrumbs.Add(crumb);
    }
}
