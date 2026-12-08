using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsSearch.Models;
using Nexaflow.Features.WindowsSearch.ViewModels;

namespace Nexaflow.Features.WindowsSearch;

public sealed class SearchTabRegistration(IShellServices shellServices) : IPageRegistration
{
    public static string StaticPageKind => "Search";
    public string PageKind => StaticPageKind;

    public IReadOnlyList<PageParameter> Parameters =>
    [
        new("query", "What to search for.", Required: false),
        new("root", "Full path of the folder to search in.", Required: false, OnDisk: true),
    ];

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        var query = pageParams?.GetValueOrDefault("query") ?? string.Empty;
        var root  = pageParams?.GetValueOrDefault("root")  ?? string.Empty;
        var vm    = new SearchViewModel(query, root, SearchScope.DrivesFrom(pageParams?.GetValueOrDefault("drives")), shellServices);

        // The view-model owns the tab's title, trail and parameters, and keeps them as the query and the scope change — so the
        // page is handed to it bare rather than labelled twice.
        var tab = new Page { Icon = "🔍" };
        vm.Tab = tab;
        tab.ViewModelFactory = () => vm;
        return tab;
    }
}
