using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Web;

/// <summary>
/// The Web page: a web address or an HTML file, from its "path" parameter, or the workspace's home page without one. It is in
/// the page catalog as "Web" on that home page, which is what "/web" in the AI bar and a Web button on the ribbon open. The tab's
/// title and breadcrumb follow the page as it moves (<see cref="WebPageChrome"/>). The pages its tabs go to are kept in the workspace's
/// <see cref="WebHistory"/>, and a window a page asks for opens as a Web tab beside it (<see cref="WebWindowRequests"/>).
/// </summary>
public sealed class HtmlTabRegistration(IShellServices shell, IVirtualFileSystem files, WebConfig config, WebHistory history) : IPageRegistration
{
    private readonly WebWindowRequests _windows = new();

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
        var url    = pageParams?.GetValueOrDefault("path") is { Length: > 0 } given ? given : config.HomePageAddress().AbsoluteUri;
        var opener = _windows.Claim(pageParams);
        var page   = new Page
        {
            Icon  = "🌐",
            Title = WebPageChrome.Title(url, null),
        };
        // Initial crumbs are static (nothing navigated yet); they're rebuilt with live navigation once the
        // first navigation fires.
        foreach (var crumb in WebPageChrome.Crumbs(url, _ => { }))
            page.Breadcrumbs.Add(crumb);

        // A window request the tab closes before taking over is declined, so the page that asked is not left waiting.
        if (opener is not null) page.Closed += (_, _) => opener.Decline();

        page.ViewModelFactory = () =>
        {
            var vm = new HtmlViewModel(url, files, shell, history, config, opener);
            vm.PageChanged     += () => UpdateChrome(page, vm);
            vm.WindowRequested += request => OpenWindow(request, page);
            vm.CloseRequested  += () => shell.CloseTab(page);
            return vm;
        };
        return page;
    }

    /// <summary>
    /// Opens a Web tab beside <paramref name="caller"/> to be the window <paramref name="request"/> asks for — the tab's page claims it as
    /// it is made. Opening runs on the UI thread, where the request was raised, so by the time it returns the tab has claimed it or none
    /// will; one left unclaimed is declined.
    /// </summary>
    private void OpenWindow(IWebWindowRequest request, Page caller)
    {
        var pageParams = _windows.Hold(request);
        shell.OpenTab(StaticPageKind, pageParams, caller);
        _windows.Release(pageParams);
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
