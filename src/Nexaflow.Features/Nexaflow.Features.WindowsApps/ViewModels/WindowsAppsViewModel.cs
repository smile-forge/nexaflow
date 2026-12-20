using System.IO;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using Nexaflow.Search;
using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.Features.WindowsApps.Services;
using Nexaflow.Localization;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.WindowsApps.ViewModels;

/// <summary>
/// The installed-apps page: an "Add or remove programs" style list of Win32 + Store apps, ordered by any column, narrowed by
/// name (the filter box, or a search from the AI bar), with the same per-row actions Windows offers — Uninstall for both,
/// Modify for a Win32 program, and Move / Advanced options for a Store package (the latter two open the right-hand
/// <see cref="AppAdvancedOptionsViewModel"/> pane, which then follows the selection from one Store app to the next). Every
/// operation runs off the UI thread via the shell's background-activity queue.
/// </summary>
public sealed partial class WindowsAppsViewModel : ObservableObject, IPageViewModel, ISearchable
{
    private readonly IShellServices _shell;
    private readonly InstalledAppsService _service;

    private IReadOnlyList<InstalledAppItem> _apps = [];
    private AppNameFilter _filter = AppNameFilter.None;

    /// <summary>The last scan came back with nothing to show for it, so an empty list is not a machine with no apps.</summary>
    private bool _scanFailed;

    private const string ScanFailedText = "Installed applications: the scan failed, so none are listed.";

    /// <summary>Set while a search writes what it searched for into the box, so the box's change is not taken as typing.</summary>
    private bool _showingSearch;

    /// <summary>
    /// The words in the filter box. Typing there narrows the list by name and supersedes a search from the AI bar; a search
    /// writes what it searched for here too, so the box always says what the list is narrowed to.
    /// </summary>
    [ObservableProperty] private string _filterText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoading;

    /// <summary>How many apps were found — and, while a filter narrows them, how many of those are shown.</summary>
    [ObservableProperty] private string _countText = string.Empty;

    /// <summary>The filter lets none of the apps through, so the list says so rather than standing empty.</summary>
    [ObservableProperty] private bool _isFilteredEmpty;

    /// <summary>The row the menu acts on: the grid's current row.</summary>
    [ObservableProperty] private InstalledAppItem? _selectedApp;

    /// <summary>Every app the last scan found, filter or not.</summary>
    public IReadOnlyList<InstalledAppItem> Apps => _apps;

    /// <summary>The rows the grid shows: <see cref="Apps"/> narrowed by the filter, in the order of the column sorted by.</summary>
    public InstalledAppRows Rows { get; } = new();

    /// <summary>The grid's selection, pushed from the view (several rows with Ctrl or Shift). Narrows <see cref="GetContext"/>.</summary>
    public IReadOnlyList<InstalledAppItem> SelectedApps { get; private set; } = [];

    public WindowsAppsViewModel(IShellServices shell) : this(shell, new InstalledAppsService()) { }

    public WindowsAppsViewModel(IShellServices shell, InstalledAppsService service)
    {
        _shell   = shell;
        _service = service;
        Recount();
        Refresh();
    }

    partial void OnFilterTextChanged(string value)
    {
        if (!_showingSearch) Narrow(AppNameFilter.Typed(value));
    }

    /// <summary>Empties the filter box, and with it any search the AI bar ran: every app shows again.</summary>
    [RelayCommand]
    private void ClearFilter() => FilterText = string.Empty;

    private void Narrow(AppNameFilter filter)
    {
        _filter = filter;
        Rows.ShowOnly(filter);
        Recount();
    }

    /// <summary>Narrows to what a search chose, writing <paramref name="words"/> into the box as what it searched for.</summary>
    private void ShowSearch(AppNameFilter filter, string words)
    {
        _showingSearch = true;
        try { FilterText = words; }
        finally { _showingSearch = false; }
        Narrow(filter);
    }

    private void Recount()
    {
        CountText = _filter.NarrowsAnything
            ? Str.Format("WindowsApps.Header.ShownCountFormat", Rows.Count, _apps.Count)
            : Str.Format("WindowsApps.Header.CountFormat", _apps.Count);
        IsFilteredEmpty = _filter.NarrowsAnything && Rows.Count == 0 && _apps.Count > 0;
    }

    // ── Loading ───────────────────────────────────────────────────────────
    [RelayCommand]
    private void Refresh() => _ = ReadAgainAsync();

    /// <summary>Scans the installed applications again in the background and lists them; completes when they are listed (at once, if a
    /// scan is already under way). Their sizes are measured after, in the background.</summary>
    internal Task ReadAgainAsync()
    {
        if (IsLoading) return Task.CompletedTask;
        IsLoading = true;

        var done = new TaskCompletionSource();
        // Pass 1 — fast: names + cheap metadata, shown as soon as it returns.
        var task = new LoadInstalledAppsTask(_service);
        _shell.QueueBackgroundTask(task, onComplete: ok =>
        {
            // Runs on the UI thread (ShellServices marshals the callback).
            _scanFailed = !ok;
            if (ok) Populate(task.Result);
            IsLoading = false;
            if (ok) StartSizePass();   // pass 2 runs in the background once the list is visible
            done.TrySetResult();
        });
        return done.Task;
    }

    private void Populate(IReadOnlyList<InstalledApp> apps)
    {
        _apps = apps.Select(app => new InstalledAppItem(app)).ToList();
        OnPropertyChanged(nameof(Apps));
        Rows.Hold(_apps);
        Recount();
        RebindAdvancedOptions();
    }

    /// <summary>
    /// A rescan replaces every row object, so an open Advanced-options pane would be left holding a detached item. Re-point
    /// it at the equivalent new row — or close it if the app is gone (which is what a successful uninstall looks like here).
    /// </summary>
    private void RebindAdvancedOptions()
    {
        if (AdvancedOptions is not { } pane) return;

        // Match on package identity, never on a null key — that would happily bind to the first Win32 row.
        var key = pane.Item.App.PackageFullName;
        var again = string.IsNullOrEmpty(key)
            ? null
            : _apps.FirstOrDefault(a => a.App.PackageFullName == key);

        if (again is null) AdvancedOptions = null;
        else pane.Rebind(again);
    }

    /// <summary>Pass 2 — measure the size of apps that didn't report one, then patch them in.</summary>
    private void StartSizePass()
    {
        var pending = _apps.Where(a => a.SizeBytes is null
                                       && !string.IsNullOrWhiteSpace(a.App.InstallLocation)).ToList();
        if (pending.Count == 0) return;

        var task = new FillAppSizesTask(pending.Select(item => item.App).ToList());
        _shell.QueueBackgroundTask(task, onComplete: _ =>
        {
            foreach (var item in pending)
                if (task.Measured.TryGetValue(item.App, out var size))
                    item.TakeMeasuredSize(size);

            // Sorted by size, the freshly measured rows move to where they now belong.
            Rows.Reorder(InstalledAppOrder.Size);
        });
    }

    // ── Selection ─────────────────────────────────────────────────────────
    public void SetSelection(IReadOnlyList<InstalledAppItem> selected) => SelectedApps = selected;

    /// <summary>An open Advanced options pane follows the selection to the next Store app, as an inspector does.</summary>
    partial void OnSelectedAppChanged(InstalledAppItem? value)
    {
        if (AdvancedOptions is { } pane && value is { IsStore: true } && !ReferenceEquals(pane.Item, value))
            OpenAdvancedOptions(value, forMove: false);
    }

    // ── Uninstall ─────────────────────────────────────────────────────────
    [RelayCommand]
    private async Task Uninstall(InstalledAppItem? item)
    {
        if (item is null) return;

        var kind = item.IsStore
            ? Str.Get("WindowsApps.Uninstall.ConfirmStore")
            : Str.Get("WindowsApps.Uninstall.ConfirmWin32");

        if (!await _shell.ConfirmAsync(Str.Format("WindowsApps.Uninstall.ConfirmTitleFormat", item.Name), kind))
            return;

        await UninstallNowAsync(item);
    }

    /// <summary>Uninstalls <paramref name="item"/> and lists what is installed now, as Uninstall does once the person has said yes — the
    /// dialog's yes, or the assistant once they have approved it.</summary>
    internal async Task<AppActionOutcome> UninstallNowAsync(InstalledAppItem item)
    {
        var task = new UninstallAppTask(_service, item.App);
        await QueueAsync(task);

        if (!task.Result.Success)
        {
            var failed = Str.Format("WindowsApps.Uninstall.FailedFormat", item.Name, task.Result.Error);
            _shell.ShowError(failed);
            return new(false, failed);
        }

        await ReadAgainAsync();
        return new(true, $"Uninstalled {item.Name}.");
    }

    /// <summary>Queues <paramref name="task"/> on the shell's background-activity queue and completes, on the UI thread, when it has run.</summary>
    private Task<bool> QueueAsync(IBackgroundTask task)
    {
        var done = new TaskCompletionSource<bool>();
        _shell.QueueBackgroundTask(task, onComplete: ok => done.TrySetResult(ok));
        return done.Task;
    }

    // ── Modify (Win32) ────────────────────────────────────────────────────────
    /// <summary>
    /// Reopens the program's own installer in maintenance mode so the user can add or remove features.
    /// No confirmation of ours: the vendor's UI is the confirmation, and nothing is removed until the
    /// user says so there — the same contract as Add/remove programs' "Modify".
    /// </summary>
    [RelayCommand]
    private void Modify(InstalledAppItem? item)
    {
        if (item is null || !item.CanModify) return;

        StartModify(item);
    }

    /// <summary>Starts the program's own installer in maintenance mode, as Modify does. It runs for as long as the person is in the
    /// installer, so this returns once it is started; a failure to start is shown as an error, and a success lists the apps again.</summary>
    internal void StartModify(InstalledAppItem item)
    {
        var task = new ModifyAppTask(_service, item.App);
        _shell.QueueBackgroundTask(task, onComplete: _ =>
        {
            if (task.Result.Success) Refresh();   // features may have changed → re-read the entry
            else _shell.ShowError(Str.Format("WindowsApps.Modify.FailedFormat", item.Name, task.Result.Error));
        });
    }

    // ── Advanced options pane (Store) ─────────────────────────────────────────

    /// <summary>The Store app whose Advanced-options pane is open, or null when the pane is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAdvancedOpen))]
    private AppAdvancedOptionsViewModel? _advancedOptions;

    /// <summary>Drives the right-hand pane's visibility (and its splitter).</summary>
    public bool IsAdvancedOpen => AdvancedOptions is not null;

    [RelayCommand]
    private void ShowAdvancedOptions(InstalledAppItem? item) => OpenAdvancedOptions(item, forMove: false);

    /// <summary>"Move…" opens the same pane with its Move card called out — that's where the drive picker lives.</summary>
    [RelayCommand]
    private void ShowMove(InstalledAppItem? item) => OpenAdvancedOptions(item, forMove: true);

    private void OpenAdvancedOptions(InstalledAppItem? item, bool forMove)
    {
        if (item is null || !item.IsStore) return;

        var pane = new AppAdvancedOptionsViewModel(_shell, _service, item, CloseAdvancedOptions)
        {
            MoveHighlighted = forMove,
        };
        AdvancedOptions = pane;
        pane.Load();
    }

    [RelayCommand]
    private void CloseAdvancedOptions() => AdvancedOptions = null;

    // ── Remove orphaned record ───────────────────────────────────────────────
    [RelayCommand]
    private async Task DeleteRecord(InstalledAppItem? item)
    {
        if (item is null || !item.IsOrphaned) return;

        var ok = await _shell.ConfirmAsync(
            Str.Format("WindowsApps.RemoveRecord.ConfirmTitleFormat", item.Name),
            Str.Get("WindowsApps.RemoveRecord.ConfirmMessage"));
        if (!ok) return;

        await DeleteRecordNowAsync(item);
    }

    /// <summary>Takes a leftover record out of the list, as Remove from list does once the person has said yes — the dialog's yes, or the
    /// assistant once they have approved it.</summary>
    internal async Task<AppActionOutcome> DeleteRecordNowAsync(InstalledAppItem item)
    {
        var task = new DeleteAppRecordTask(_service, item.App);
        await QueueAsync(task);

        if (!task.Succeeded)
        {
            var failed = Str.Format("WindowsApps.RemoveRecord.FailedFormat", item.Name);
            _shell.ShowError(failed);
            return new(false, failed);
        }

        await ReadAgainAsync();
        return new(true, $"Removed the record of {item.Name} from the list.");
    }

    // ── Open install location ────────────────────────────────────────────────
    [RelayCommand]
    [LocalDiskOnly("an installed app's folder, on this computer")]
    private void OpenLocation(InstalledAppItem? item)
    {
        var path = item?.App.InstallLocation;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;

        _shell.OpenTab("FileSystem", new Dictionary<string, string>
        {
            ["mode"]  = "path",
            ["path"]  = path,
            ["label"] = item!.Name,
        });
    }

    // ── ISearchable ───────────────────────────────────────────────────────────

    public string SearchTargetDescription => "the installed application list, by application name";

    public Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        // Apps have names, not files — a filename glob isn't a constraint this list can honour.
        if (request.HasNameOnlyTerms)
            return Task.FromResult(SearchOutcome.Unsupported("Filename filters don't apply to the application list."));

        if (request.IsRegex && !request.TryCompileRegex(out _, out var error))
            return Task.FromResult(SearchOutcome.Unsupported($"Invalid regular expression: {error}"));

        var matches = _apps.Where(a => request.Matches(a.Name)).ToList();

        if (display) ShowSearch(AppNameFilter.Searched(request), SearchSyntax.Format(request));

        return Task.FromResult(matches.Count == 0 ? SearchOutcome.None() : SearchOutcome.Found(HitsFor(matches)));
    }

    /// <summary>Pins the list to exactly the apps the agent chose, by name.</summary>
    public Task<bool> ShowResultsAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var names = hits.Select(h => h.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0) return Task.FromResult(false);

        // Decline rather than pin to nothing: see ServicesViewModel.ShowResultsAsync. Returning true here
        // told the agent it had narrowed the list when it had in fact emptied it.
        var kept = _apps.Count(a => names.Contains(a.Name));
        if (kept == 0) return Task.FromResult(false);

        ShowSearch(AppNameFilter.Pinned(names), Str.Format("WindowsApps.Filter.SelectedFormat", kept));
        return Task.FromResult(true);
    }

    private static IReadOnlyList<SearchHit> HitsFor(IEnumerable<InstalledAppItem> apps) =>
        apps.Select(a => new SearchHit(
                a.Name,
                a.Name,
                string.IsNullOrEmpty(a.Publisher) ? a.Version : $"{a.Publisher} {a.Version}".Trim()))
            .ToList();

    // ── IPageViewModel ───────────────────────────────────────────────────────
    public string GetContext()
    {
        var context = _scanFailed && _apps.Count == 0
            ? ScanFailedText
            : InstalledAppsReport.Context(SelectedApps.Select(a => a.App).ToList(), AllApps(), IsLoading);

        return AdvancedOptions is { } pane ? $"{context}\nAdvanced options are open for {pane.Item.Name}." : context;
    }

    /// <summary>Ready once pass 1 (the app list) has loaded; the background size pass enriches rows but
    /// isn't context-blocking. Tied to IsLoading so a failed scan still releases the send.</summary>
    public bool IsContextReady => !IsLoading;

    /// <summary>The machine's installed-application set is a single, machine-wide scope — the tools here
    /// query all installed apps, with no per-file/per-folder boundary. A stable constant (not null) so two
    /// installed-apps tabs pinned together collapse to one boundary instead of first-wins.</summary>
    public string? GetSecurityContext() => "installed-applications";

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool(
            "get_application_details",
            "Get details (publisher, version, install date, size, location, source) for one installed application by name.",
            [new ClientToolParameter("name", "The application name (case-insensitive, exact or partial match).")],
            ToolSafety.SafeOperation,
            (args, _) => Task.FromResult(GetApplicationDetails(args))),

        new DelegateClientTool(
            "refresh_applications",
            "Scan the installed applications again now, as the page's refresh button does, and say how many there are.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                await ReadAgainAsync();
                return _scanFailed ? ToolResult.Error(ScanFailedText) : ToolResult.Ok("scanned again", CountText);
            }),

        new DelegateClientTool(
            "list_installed_applications",
            "List the names of all installed applications (ignores the current selection and filter).",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(ListInstalledApplications())),

        .. ActionClientTools(),
    ];

    private List<InstalledApp> AllApps() => _apps.Select(a => a.App).ToList();

    private ToolResult GetApplicationDetails(JsonObject args)
    {
        var name = args["name"]?.GetValue<string>()?.Trim();
        if (string.IsNullOrEmpty(name))
            return ToolResult.Error("No name given", "The 'name' argument is required.");

        if (InstalledAppsReport.Find(AllApps(), name) is not { } app)
            return ToolResult.Error($"'{name}' not found", $"No installed application matches '{name}'.");

        return ToolResult.Ok($"Details for {app.Name}", InstalledAppsReport.Details(app));
    }

    private ToolResult ListInstalledApplications()
    {
        if (_scanFailed && _apps.Count == 0) return ToolResult.Error("The scan failed", ScanFailedText);
        if (_apps.Count == 0) return ToolResult.Ok("No applications", "No installed applications found.");
        return ToolResult.Ok($"{_apps.Count} applications", InstalledAppsReport.Names(AllApps()));
    }
}
