using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsRegistry.Model;
using Nexaflow.Features.WindowsRegistry.Services;
using Nexaflow.Features.WindowsRegistry.ViewModels;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsRegistry;

/// <summary>Advertises the registry viewer tab ("Reg: &lt;key&gt;").</summary>
public sealed class RegistryPageRegistration(IShellServices shell) : IPageRegistration
{
    public const string PageKind = "WindowsRegistry";
    public static string StaticPageKind => PageKind;
    string IPageRegistration.PageKind => PageKind;

    public IReadOnlyList<PageParameter> Parameters =>
    [
        new("hive", "Hive to open: HKCU, HKLM or HKCR (or its full name, such as HKEY_CURRENT_USER).", Required: false),
        new("path", "Key path under the hive to root the tree at (e.g. \"Software\\Microsoft\"); with hive.", Required: false),
    ];

    /// <summary>Standalone page — offer it to the AI "add context" menu.</summary>
    public bool CanBeContextItem => true;

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        var page = new Page
        {
            Title       = Str.Get("WindowsRegistry.Page.Title"),
            Icon        = "🗝",
            PageKind    = PageKind,
            PageParams  = pageParams,
            Breadcrumbs = { new BreadcrumbSegment { Label = Str.Get("WindowsRegistry.Page.Title") } },
        };

        page.ViewModelFactory = () =>
        {
            var vm = new RegistryViewModel(shell);

            bool applying = false;
            vm.NavigationChanged += segments =>
            {
                if (applying) return;
                applying = true;
                try { ApplyBreadcrumbs(page, vm, segments); }
                finally { applying = false; }
            };

            // Honour an initial hive/path param. A path roots the tree at that key; a bare hive just browses it.
            // Rooting happens once, here: re-activating the tab (re-click / routing) keeps the user's position.
            var hive = pageParams?.GetValueOrDefault("hive");
            var path = pageParams?.GetValueOrDefault("path");
            if (!string.IsNullOrWhiteSpace(hive))
            {
                if (string.IsNullOrWhiteSpace(path)) vm.NavigateTo(hive!);
                else                                 vm.RootAt($"{hive}\\{path}");
            }

            return vm;
        };
        return page;
    }

    /// <summary>The parameters that reopen a tab at <paramref name="key"/>: its hive, and its path when it is below it.</summary>
    internal static Dictionary<string, string> ParamsFor(RegistryKeyPath key) =>
        key.IsHive
            ? new() { ["hive"] = key.Root.Token }
            : new() { ["hive"] = key.Root.Token, ["path"] = key.SubPath };

    private static void ApplyBreadcrumbs(
        Page page, RegistryViewModel vm, IReadOnlyList<(string Label, string Path)> segments)
    {
        var crumbs = segments.Select((seg, i) =>
        {
            var crumb = CrumbTo(vm, seg.Label, seg.Path);
            if (i == segments.Count - 1) crumb.Navigate = null;   // where the page already is
            // A tab rooted at a key stays at or below it, so that key's crumb offers nothing beside it.
            if (RegistryKeyPath.TryParse(seg.Path, out var key) && (i > 0 || key.IsHive))
                crumb.SiblingsReader = ct => Task.Run<IReadOnlyList<BreadcrumbSegment>>(
                    () => [.. RegistryKeyReader.KeysBeside(key).Select(beside => CrumbTo(vm, beside.Label, beside.FullPath))], ct);
            return crumb;
        }).ToList();

        var leaf = segments[^1].Label;
        page.Title = Str.Format("WindowsRegistry.Page.KeyTitleFormat", leaf.Length > 14 ? leaf[..11] + "…" : leaf);
        page.PageParams = ParamsFor(vm.Current);

        page.Breadcrumbs.Clear();
        foreach (var c in crumbs) page.Breadcrumbs.Add(c);
    }

    private static BreadcrumbSegment CrumbTo(RegistryViewModel vm, string label, string path) =>
        new() { Label = label, Path = path, Navigate = () => vm.NavigateTo(path) };
}
