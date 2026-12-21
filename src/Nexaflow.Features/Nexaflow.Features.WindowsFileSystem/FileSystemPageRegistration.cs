using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using System.Collections.Generic;
using System.Linq;

namespace Nexaflow.Features.WindowsFileSystem;

// The FileMapConfig / ExternalAppsConfig / TemplatedCreateConfig parameters are declared so
// FeatureManager builds a config→registration mapping for them; that lets an Options save reopen the
// open file-system tabs when any of them is saved, so the new action set / verb gating / template list
// takes effect immediately.
// They are intentionally unread — only their types matter to the discovery.
#pragma warning disable CS9113 // Parameter is unread.
public sealed class FileSystemPageRegistration(
    IShellServices shell,
    IAIService ai,
    IReadOnlyDictionary<Type, IFeatureConfig> configs,
    FileMapConfig _fileMapConfig,
    ExternalAppsConfig _externalAppsConfig,
    TemplatedCreateConfig _templatedCreateConfig,
    IVirtualFileSystem vfs,
    FileSystemFeatureRegistry registry,
    FileOperationQueue operations,
    FileCompanions companions,
    BrowsingHistory history) : IPageRegistration
{
#pragma warning restore CS9113
    public const string PageKind       = "FileSystem";
    public const string FileActionKind = "FileAction";

    public static string StaticPageKind => PageKind;
    string IPageRegistration.PageKind => PageKind;

    IReadOnlyList<PageParameter> IPageRegistration.Parameters =>
    [
        new("mode",  "\"thispc\" for the drive list (default), or \"path\" to open a folder.", Required: false),
        new("path",  "Full path of the folder to open. Required when mode is \"path\".", Required: false, OnDisk: true),
        new("label", "Display name for the tab.", Required: false),
    ];

    /// <summary>The file browser opens standalone — offer it (and its named-folder variants) for the dropdown.</summary>
    bool IPageRegistration.CanBeContextItem => true;

    /// <summary>
    /// "This PC" plus each named Windows folder. The folder set is resolved once (known-folder lookups
    /// are P/Invokes); each call only builds fresh, cheap <see cref="Page"/> stubs from the cached paths.
    /// </summary>
    IReadOnlyList<Page> IPageRegistration.CreatePageDefinitions(Dictionary<string, string>? pageParams)
    {
        var pages = new List<Page> { CreatePageDefinition(new() { ["mode"] = "thispc" }) };
        foreach (var (title, icon, path) in NamedFolders.Value)
            pages.Add(FolderPage(title(), icon, path));
        return pages;
    }

    // GUIDs match IO.Native's ShellKnownFolders so the resolved paths equal the {Token}-expanded
    // default-ribbon paths — letting the editor exclude folders already on the ribbon.
    private static readonly Guid Documents = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7");
    private static readonly Guid Pictures  = new("33E28130-4E1E-4676-835A-98395C3BC3BB");
    private static readonly Guid Videos    = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC");
    private static readonly Guid Music     = new("4BD8D571-6D19-48D3-BE97-422220080E43");
    private static readonly Guid Desktop   = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>Named Windows folders (title, icon, resolved path), resolved once per process. The title is looked
    /// up when a page is built, not held here, so it follows the active language.</summary>
    private static readonly Lazy<IReadOnlyList<(Func<string> Title, string Icon, string Path)>> NamedFolders = new(() =>
    {
        var list = new List<(Func<string>, string, string)>();
        void Add(Func<string> title, string icon, Guid folderId)
        {
            var path = NativeMethods.GetKnownFolderPath(folderId);
            if (!string.IsNullOrEmpty(path)) list.Add((title, icon, path));
        }
        Add(() => Str.Get("WindowsFileSystem.Folders.Desktop"),   "📂", Desktop);
        Add(() => Str.Get("WindowsFileSystem.Folders.Documents"), "📄", Documents);
        Add(() => Str.Get("WindowsFileSystem.Folders.Downloads"), "📥", Downloads);
        Add(() => Str.Get("WindowsFileSystem.Folders.Pictures"),  "🖼", Pictures);
        Add(() => Str.Get("WindowsFileSystem.Folders.Music"),     "🎵", Music);
        Add(() => Str.Get("WindowsFileSystem.Folders.Videos"),    "🎬", Videos);
        return list;
    });

    /// <summary>A cheap catalog stub: metadata only, no view-model factory (the editor reads Title/Icon/params).</summary>
    private static Page FolderPage(string title, string icon, string path) => new()
    {
        Title      = title,
        Icon       = icon,
        PageKind   = PageKind,
        PageParams = new() { ["mode"] = "path", ["path"] = path },
    };

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        var mode = pageParams?.GetValueOrDefault("mode") ?? "thispc";

        if (mode == "path" && pageParams!.TryGetValue("path", out var path))
        {
            // "label" is optional, and most openers don't supply it — a ribbon button stores only mode+path,
            // and ApplyBreadcrumbs rewrites the params to mode+path on every navigation, so a tab rebuilt
            // afterwards (options save, restored session) arrives here without one. Falling back to a literal
            // put "Files" on the tab in all of those cases; the folder's own name is the answer everywhere, as the
            // file system names it — a drive or share root whole, a distro's folder by its Linux name.
            var label = pageParams.GetValueOrDefault("label") is { Length: > 0 } given
                ? given
                : vfs.GetDisplayName(path);
            var tab = new Page
            {
                Title       = label,
                Icon        = "📁",
                PageKind    = PageKind,
                PageParams  = pageParams,
                Breadcrumbs = { new BreadcrumbSegment { Label = label, Path = path, Content = new PlaceContent(path, PlaceNaming.OwnName) } }
            };
            tab.ViewModelFactory = () => FollowNavigation(new FileSystemViewModel(path, shell, ai, configs, vfs, registry, operations, companions, history), tab);
            return tab;
        }
        else
        {
            var tab = new Page
            {
                Title       = Str.Get("WindowsFileSystem.ThisPc.Title"),
                Icon        = "🖥",
                PageKind    = PageKind,
                PageParams  = pageParams ?? new() { ["mode"] = "thispc" },
                Breadcrumbs = { new BreadcrumbSegment { Label = Str.Get("WindowsFileSystem.ThisPc.Title") } }
            };
            tab.ViewModelFactory = () => FollowNavigation(FileSystemViewModel.CreateThisPc(shell, ai, configs, vfs, registry, operations, companions, history), tab);
            return tab;
        }
    }

    /// <summary>Has <paramref name="tab"/>'s title, params and breadcrumb follow the folder <paramref name="fsVm"/> is in.</summary>
    private static FileSystemViewModel FollowNavigation(FileSystemViewModel fsVm, Page tab)
    {
        bool applying = false;
        fsVm.NavigationChanged += segments =>
        {
            if (applying) return;
            applying = true;
            try { ApplyBreadcrumbs(tab, fsVm, segments); }
            finally { applying = false; }
        };
        return fsVm;
    }

    private static void ApplyBreadcrumbs(
        Page tab,
        FileSystemViewModel vm,
        IReadOnlyList<FilePaneCrumb> segments)
    {
        var crumbs = segments.Select((seg, i) =>
        {
            var crumb = CrumbTo(vm, seg.Label, seg.Path);
            if (i == segments.Count - 1) crumb.Navigate = null;   // where the pane already is
            // This PC is the top: nothing is beside it.
            if (seg.Path.Length > 0) crumb.SiblingsReader = ct => CrumbsBesideAsync(vm, seg.Path, ct);
            return crumb;
        }).ToList();

        // The full folder name. How much of it fits on a tab is the shell's rule (TabTitle), applied by the
        // tab strip for every feature — a feature shortening its own title made this one disagree with the
        // rest (11 characters where the shell allows 15) and hid the full name from the hover that shows it.
        tab.Title = segments[^1].Label;
        tab.PageParams = string.IsNullOrEmpty(segments[^1].Path)
            ? new Dictionary<string, string> { ["mode"] = "thispc" }
            : new Dictionary<string, string> { ["mode"] = "path", ["path"] = segments[^1].Path };

        tab.Breadcrumbs.Clear();
        foreach (var c in crumbs) tab.Breadcrumbs.Add(c);
    }

    /// <summary>A crumb that takes <paramref name="vm"/>'s pane to <paramref name="path"/>, or to This PC, which has none.</summary>
    private static BreadcrumbSegment CrumbTo(FileSystemViewModel vm, string label, string path) => path.Length == 0
        // "This PC" is a place, not a path — it has nothing to copy, so the crumb offers no Copy path.
        ? new BreadcrumbSegment { Label = label, Navigate = () => _ = vm.GoToThisPcAsync() }
        // Every folder stands for itself by its own name, which the display filters restate as a person names it.
        : new BreadcrumbSegment
        {
            Label    = label,
            Path     = path,
            Content  = new PlaceContent(path, PlaceNaming.OwnName),
            Navigate = () => _ = vm.BrowseToAsync(path),
        };

    /// <summary>The folders beside <paramref name="path"/> that the pane shows, as crumbs that go to them.</summary>
    private static async Task<IReadOnlyList<BreadcrumbSegment>> CrumbsBesideAsync(FileSystemViewModel vm, string path, CancellationToken ct)
        => [.. (await vm.Model.Navigation.PlacesBesideAsync(path, ct)).Select(place => CrumbTo(vm, place.ShownName, place.Path))];
}
