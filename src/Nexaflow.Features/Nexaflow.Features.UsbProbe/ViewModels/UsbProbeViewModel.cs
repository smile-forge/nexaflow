using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.UsbProbe.Models;
using Nexaflow.Interaction;
using Nexaflow.IO.Usb.Browsing;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Naming;
using Nexaflow.IO.Usb.Tools;
using Nexaflow.Localization;
using Nexaflow.Plugins;

namespace Nexaflow.Features.UsbProbe.ViewModels;

/// <summary>
/// The USB page: the machine's buses, hubs, ports and devices as places to go, as the file browser has folders —
/// a tree of the places that hold something, a listing of what the open place holds, and below it everything
/// about the selected item, down to a descriptor field and its bytes.
/// </summary>
/// <remarks>
/// <para>
/// It is live. The inventory reports arrivals, removals and driver changes from a background thread; each is
/// marshalled here and folded into what is on screen in place — the open location, the selection, the tree's
/// expansion and the listing's rows all survive — and a device that arrives while the page is open is marked
/// new until it is looked at (<see cref="UsbArrivals"/>). When the open location's device leaves, the page moves to the
/// nearest place that still exists and says what went.
/// </para>
/// <para>
/// Every location is a <see cref="UsbBrowser"/> path, so the user (breadcrumbs, <c>&gt;</c> in the AI bar) and
/// the agent (its tools) move around the same tree by the same names.
/// </para>
/// </remarks>
public sealed partial class UsbProbeViewModel : ObservableObject, IPageViewModel, IDisposable
{
    const int OverviewTab = 0, DescriptorTab = 1;

    readonly IUsbDeviceInventory _inventory;
    readonly UsbIdsStore _names;
    readonly IShellServices _shell;
    readonly UsbNamesUpkeep _upkeep;
    readonly UsbDebugCollector _debug;
    readonly UsbArrivals _arrivals = new();
    readonly CancellationTokenSource _lifetime = new();

    UsbDescriptorMapCache _maps;
    UsbBrowser _browser;
    bool _started, _navigating, _disposed, _choosingTab;
    int _preferredTab;

    public UsbProbeViewModel(IUsbDeviceInventory inventory, UsbIdsStore names, UsbProbeConfig config,
        IReadOnlyList<ISubfeatureHandle<IUsbToolProvider>> providers, IShellServices shell, string? location)
    {
        _inventory = inventory;
        _names = names;
        _shell = shell;
        _upkeep = new UsbNamesUpkeep(names, config);
        _debug = new UsbDebugCollector(providers, shell, names);
        _maps = new UsbDescriptorMapCache(names.Current);
        _browser = new UsbBrowser(UsbInventorySnapshot.Empty, _maps);
        _currentPath = UsbLocationPath.Normalize(location);

        Root = new UsbTreeNode("", Expand) { IsLoaded = true };
        Root.Describe(_browser.Root, false);
        TreeRoots.Add(Root);
        _names.Changed += OnNamesChanged;
    }

    /// <summary>Raised after every move, with the crumbs from the root down — the registration turns them into the tab's breadcrumbs.</summary>
    public event Action<IReadOnlyList<(string Label, string Path)>>? NavigationChanged;

    public ObservableCollection<UsbTreeNode> TreeRoots { get; } = [];
    internal UsbTreeNode Root { get; }

    public RangeObservableCollection<UsbListRow> Rows { get; } = [];

    /// <summary>The snapshot the page is showing, as places.</summary>
    public UsbBrowser Browser => _browser;

    [ObservableProperty] private string _currentPath;
    [ObservableProperty] private UsbLocation? _current;
    [ObservableProperty] private UsbListRow? _selectedRow;
    [ObservableProperty] private UsbDetailViewModel? _detail;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isBusy;

    /// <summary>The place picked in the tree, which is where the page is — or, for a leaf in view, the place that holds it.</summary>
    [ObservableProperty] private UsbTreeNode? _selectedTreeNode;

    /// <summary>True where the listing holds ports and devices (the columns a device has); false inside a device.</summary>
    [ObservableProperty] private bool _isTopologyListing = true;

    /// <summary>The detail pane's tab, kept as the selection moves so a user reading descriptors keeps reading descriptors.</summary>
    [ObservableProperty] private int _detailTab;

    /// <summary>Words the listing's rows are narrowed to: each must be in a row's name, summary, type, port, IDs or driver.</summary>
    [ObservableProperty] private string _filterText = "";

    /// <summary>What the listing shows of its rows while <see cref="FilterText"/> narrows it; null shows them all.</summary>
    public Func<object?, bool>? ListingFilter { get; private set; }

    /// <summary>True while <see cref="FilterText"/> leaves none of the open place's rows: the listing says so.</summary>
    [ObservableProperty] private bool _filterHidesAll;

    public bool IsContextReady => _started && !IsBusy;

    /// <summary>The first look: reads the tree, opens the location the tab was given, and starts following changes.</summary>
    public async Task StartAsync()
    {
        if (_started || _disposed) return;
        _started = true;
        IsBusy = true;
        Status = Str.Get("UsbProbe.Status.Reading");
        try
        {
            await _inventory.StartAsync(_lifetime.Token);
            // Subscribed after the first pass, so the devices already plugged in are not announced as arrivals.
            _inventory.Changed += OnInventoryChanged;
            Show(_inventory.Snapshot, []);
            Go(_browser.Resolve(CurrentPath) ?? _browser.NearestExisting(CurrentPath));
            Status = Summary();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Status = Str.Format("UsbProbe.Status.Failed", e.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(IsContextReady));
        }
        CheckNamesInBackground();
    }

    // ── Moving around ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Opens <paramref name="target"/>: a location path, or — when nothing has that path — the first device whose
    /// name, VID:PID, serial or port path matches it. False when nothing does.
    /// </summary>
    public bool Navigate(string? target)
    {
        var location = _browser.Resolve(target) ?? _browser.Find(target ?? "").FirstOrDefault();
        if (location is null) return false;
        Go(location);
        return true;
    }

    /// <summary>Opens <paramref name="location"/> now, or — before the first read — makes it where the page opens.</summary>
    public void OpenWhenReady(string? location)
    {
        if (_started && Current is not null) Navigate(location);
        else CurrentPath = UsbLocationPath.Normalize(location);
    }

    /// <summary>The shell re-pointing this tab: a new <c>location</c> opens there; none leaves the user where they are.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue(UsbProbePageRegistration.LocationParam, out var location)) OpenWhenReady(location);
    }

    /// <summary>Up is offered below the top: every bus has a place above it, the top has none.</summary>
    private bool CanGoUp() => Current is { } current && _browser.Parent(current) is not null;

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void Up()
    {
        if (Current is { } current && _browser.Parent(current) is { } parent) Go(parent, select: current.Path);
    }

    /// <summary>
    /// Opens a place as the tree shows it: a tree node, a bus or a hub is gone into; a device opens on its own page, with its
    /// live tools, rather than into what it is made of, which the tree does not show. Anything else — a port, a configuration,
    /// an interface — is already shown in full by selecting it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open(object? target)
    {
        if (LocationOf(target) is not { } location) return;
        if (target is UsbTreeNode || IsTopology(location)) Go(location);
        else if (UsbLocationCopy.DeviceOf(location) is { } device) OpenDevicePage(device);
    }

    private bool CanOpen(object? target) =>
        LocationOf(target) is { } location && (target is UsbTreeNode || IsTopology(location) || UsbLocationCopy.DeviceOf(location) is not null);

    /// <summary>Reads the tree again; descriptors already read are kept.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!_started) return;
        IsBusy = true;
        try
        {
            Show(await _inventory.RefreshAsync(_lifetime.Token), []);
            Status = Summary();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Asks a device for its strings and BOS again, waking it if it was asleep — standard GET_DESCRIPTOR requests only, as
    /// the debug details' HID report descriptors are. The device is the one the menu was opened on, or else the one in view.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReRead))]
    private async Task ReReadAsync(object? target)
    {
        if (DeviceOf(target) is not { } device) return;
        try
        {
            await ReReadDeviceAsync(device.InstanceId, CancellationToken.None);
            Status = Str.Format("UsbProbe.Status.ReRead", device.DisplayName);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    }

    /// <summary>The re-read behind the button and the agent's <c>usb_reread</c>; the device as it now reads, or null once it has gone.</summary>
    internal async Task<UsbDeviceNode?> ReReadDeviceAsync(string instanceId, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        IsBusy = true;
        try
        {
            var device = await _inventory.RefreshDeviceAsync(instanceId, linked.Token);
            Show(_inventory.Snapshot, []);
            return device;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanReRead(object? target) => DeviceOf(target) is not null;

    /// <summary>Opens a device on its own page, with its live tools.</summary>
    [RelayCommand(CanExecute = nameof(CanReRead))]
    private void OpenDevice(object? target)
    {
        if (DeviceOf(target) is { } device) OpenDevicePage(device);
    }

    /// <summary>The place a command acts on: the tree node or row its menu was opened on, or — given none — the row
    /// selected, then the place open.</summary>
    internal UsbLocation? LocationOf(object? target) => target switch
    {
        UsbListRow row => row.Location,
        UsbTreeNode { IsPlaceholder: false } node => _browser.Resolve(node.Path),
        _ => SelectedRow?.Location ?? Current,
    };

    UsbDeviceNode? DeviceOf(object? target) => LocationOf(target) is { } location ? UsbLocationCopy.DeviceOf(location) : null;

    /// <summary>What a Copy item puts on the clipboard for the place its menu was opened on; null where the place has none.</summary>
    internal string? CopyTextOf(object? target, UsbCopyKind kind) => LocationOf(target) is { } location ? UsbLocationCopy.TextOf(location, kind) : null;

    bool CanCopyPath(object? target) => CopyTextOf(target, UsbCopyKind.Path) is not null;
    bool CanCopyInstanceId(object? target) => CopyTextOf(target, UsbCopyKind.InstanceId) is not null;
    bool CanCopyIds(object? target) => CopyTextOf(target, UsbCopyKind.Ids) is not null;

    [RelayCommand(CanExecute = nameof(CanCopyPath))]
    private Task CopyPath(object? target) => ToClipboardAsync(CopyTextOf(target, UsbCopyKind.Path));

    [RelayCommand(CanExecute = nameof(CanCopyInstanceId))]
    private Task CopyInstanceId(object? target) => ToClipboardAsync(CopyTextOf(target, UsbCopyKind.InstanceId));

    [RelayCommand(CanExecute = nameof(CanCopyIds))]
    private Task CopyIds(object? target) => ToClipboardAsync(CopyTextOf(target, UsbCopyKind.Ids));

    private async Task ToClipboardAsync(string? text)
    {
        if (text is null) return;
        if (!await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(text))) Status = Str.Get("UsbProbe.Status.ClipboardBusy");
    }

    /// <summary>Copies a device's debug details — for the developers, see <see cref="UsbDebugCollector"/>; each tool the
    /// device would be offered is asked what it sees.</summary>
    [RelayCommand(CanExecute = nameof(CanReRead))]
    private Task CopyDebugDetailsAsync(object? target) =>
        TakeDebugDetailsAsync(DeviceOf(target), device => _debug.CopyAsync(device, null, [], _lifetime.Token));

    /// <summary>Saves a device's debug details as a .json, to send.</summary>
    [RelayCommand(CanExecute = nameof(CanReRead))]
    private async Task SaveDebugDetailsAsync(object? target)
    {
        if (DeviceOf(target) is not { } device || await _debug.PickSaveFileAsync(device) is not { } path) return;
        await TakeDebugDetailsAsync(device, d => _debug.SaveAsync(path, d, null, [], _lifetime.Token));
    }

    async Task TakeDebugDetailsAsync(UsbDeviceNode? device, Func<UsbDeviceNode, Task<string>> take)
    {
        if (device is null) return;
        IsBusy = true;
        Status = Str.Get("UsbProbe.Status.CollectingDebug");
        try { Status = await take(device); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = Str.Format("UsbProbe.Status.DebugFailed", e.Message); }
        finally { IsBusy = false; }
    }

    internal void OpenDevicePage(UsbDeviceNode device) =>
        _shell.OpenTab(UsbDevicePageRegistration.StaticPageKind, new() { [UsbDevicePageRegistration.DeviceParam] = device.Location.PortPath });

    internal UsbDeviceNode? DeviceInView() => (SelectedRow?.Location ?? Current)?.Device;

    /// <summary>The user picked a node in the tree: the page goes there.</summary>
    partial void OnSelectedTreeNodeChanged(UsbTreeNode? value)
    {
        if (_navigating || value is null || value.IsPlaceholder || value.Path == CurrentPath) return;
        if (_browser.Resolve(value.Path) is { } location) Go(location);
    }

    void Go(UsbLocation location, string? select = null)
    {
        if (_navigating) return;
        _navigating = true;
        try
        {
            CurrentPath = location.Path;
            Current = location;
            Visited(location);
            IsTopologyListing = IsTopology(location);
            FilterText = "";
            Rows.ReplaceAll(_browser.Children(location).Select(c => new UsbListRow(c, _arrivals.IsNew(c))));
            SelectedRow = select is null ? null : Rows.FirstOrDefault(r => r.Path == select);
            Detail = new UsbDetailViewModel(SelectedRow?.Location ?? location);
            CountShown();
            RevealInTree(location);
            Announce();
        }
        finally
        {
            _navigating = false;
        }
    }

    static bool IsTopology(UsbLocation location) =>
        location.Kind is UsbLocationKind.Root or UsbLocationKind.Bus || location is { Kind: UsbLocationKind.Device, Device.IsHub: true };

    partial void OnSelectedRowChanged(UsbListRow? value)
    {
        if (_navigating) return;
        if (value is not null) Visited(value.Location);
        Detail = Current is null ? null : new UsbDetailViewModel(value?.Location ?? Current);
        NotifyCommands();
    }

    partial void OnFilterTextChanged(string value)
    {
        var words = value.Trim();
        ListingFilter = words.Length == 0 ? null : item => item is UsbListRow row && row.Matches(words);
        OnPropertyChanged(nameof(ListingFilter));
        CountShown();
    }

    void CountShown() => FilterHidesAll = ListingFilter is { } shows && Rows.Count > 0 && !Rows.Any(row => shows(row));

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsContextReady));

    /// <summary>The tab the user last chose, where the new item has it; otherwise the one it does have.</summary>
    partial void OnDetailChanged(UsbDetailViewModel? value)
    {
        _choosingTab = true;
        DetailTab = value is null ? OverviewTab
            : !value.HasFacts || (_preferredTab == DescriptorTab && value.HasDescriptor) ? DescriptorTab : OverviewTab;
        _choosingTab = false;
    }

    partial void OnDetailTabChanged(int value)
    {
        if (!_choosingTab) _preferredTab = value;
    }

    void Visited(UsbLocation location)
    {
        if (!_arrivals.Seen(location)) return;
        foreach (var row in Rows.Where(r => r.Device?.InstanceId == location.Device!.InstanceId)) row.IsNew = false;
        SyncTree(Root);
    }

    void Announce()
    {
        var crumbs = UsbLocationPath.Lineage(CurrentPath)
            .Select(path => (_browser.Resolve(path)?.Name ?? path, path))
            .ToList();
        NavigationChanged?.Invoke(crumbs);
        UpCommand.NotifyCanExecuteChanged();
        NotifyCommands();
    }

    void NotifyCommands()
    {
        OpenCommand.NotifyCanExecuteChanged();
        ReReadCommand.NotifyCanExecuteChanged();
        OpenDeviceCommand.NotifyCanExecuteChanged();
        CopyPathCommand.NotifyCanExecuteChanged();
        CopyInstanceIdCommand.NotifyCanExecuteChanged();
        CopyIdsCommand.NotifyCanExecuteChanged();
        CopyDebugDetailsCommand.NotifyCanExecuteChanged();
        SaveDebugDetailsCommand.NotifyCanExecuteChanged();
    }

    // ── The tree ───────────────────────────────────────────────────────────────────────────────────────────

    void Expand(UsbTreeNode node)
    {
        node.IsLoaded = true;
        SyncTree(node);
    }

    /// <summary>Opens the tree down to and including the place in view and picks it — or, for a leaf, the place that holds it.</summary>
    void RevealInTree(UsbLocation location)
    {
        var node = Root;
        foreach (var path in UsbLocationPath.Lineage(location.Path).Skip(1))
        {
            if (!node.IsLoaded) Expand(node);
            node.IsExpanded = true;
            var next = node.Children.FirstOrDefault(c => c.Path == path);
            if (next is null) break;
            node = next;
        }
        // The place in view opens too, as the file browser's folder does, so what arrives inside it shows.
        if (node.Path == location.Path)
        {
            if (!node.IsLoaded) Expand(node);
            node.IsExpanded = true;
        }
        SelectedTreeNode = node;
    }

    /// <summary>
    /// Opens the tree down to a device just plugged in, so it shows — with its New badge — without being picked: what
    /// the reader was looking at stays in view.
    /// </summary>
    void RevealArrival(string path)
    {
        var node = Root;
        foreach (var step in UsbLocationPath.Lineage(path).Skip(1))
        {
            if (step == path) break;
            if (!node.IsLoaded) Expand(node);
            node.IsExpanded = true;
            if (node.Children.FirstOrDefault(c => c.Path == step) is not { } next) return;
            node = next;
        }
        if (!node.IsLoaded) Expand(node);
        node.IsExpanded = true;
    }

    /// <summary>
    /// What the tree shows beneath a place: buses and the devices plugged in, so a hub opens onto what hangs off it. What a
    /// device is made of — its configurations, interfaces and endpoints — is the listing's and the device page's, not the
    /// tree's; empty ports are listing rows too.
    /// </summary>
    List<UsbLocation> TreePlaces(UsbLocation location) =>
        [.. _browser.Children(location).Where(c => c.Kind is UsbLocationKind.Bus or UsbLocationKind.Device)];

    /// <summary>Brings a node, and every loaded node beneath it, up to the current snapshot.</summary>
    void SyncTree(UsbTreeNode node)
    {
        if (_browser.Resolve(node.Path) is not { } location) return;
        node.Describe(location, _arrivals.IsNew(location));

        var containers = TreePlaces(location);
        if (!node.IsLoaded)
        {
            bool hasPlaceholder = node.Children.Count == 1 && node.Children[0].IsPlaceholder;
            if (containers.Count > 0 && !hasPlaceholder)
            {
                node.Children.Clear();
                node.Children.Add(new UsbTreeNode(UsbTreeNode.PlaceholderPath, Expand));
            }
            else if (containers.Count == 0 && node.Children.Count > 0) node.Children.Clear();
            return;
        }

        var wanted = containers.Select(c => c.Path).ToList();
        for (int i = node.Children.Count - 1; i >= 0; i--)
            if (!wanted.Contains(node.Children[i].Path)) node.Children.RemoveAt(i);
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = IndexOf(node.Children, wanted[i]);
            if (at < 0) node.Children.Insert(i, new UsbTreeNode(wanted[i], Expand));
            else if (at != i) node.Children.Move(at, i);
            SyncTree(node.Children[i]);
        }
    }

    static int IndexOf(ObservableCollection<UsbTreeNode> nodes, string path)
    {
        for (int i = 0; i < nodes.Count; i++)
            if (nodes[i].Path == path) return i;
        return -1;
    }

    // ── Following the machine ──────────────────────────────────────────────────────────────────────────────

    void OnInventoryChanged(object? sender, UsbInventoryChangedEventArgs e)
    {
        if (_disposed) return;
        _ = _shell.RunOnUiAsync(() =>
        {
            if (!_disposed) Show(e.Snapshot, e.Changes);
        });
    }

    /// <summary>Folds a newer snapshot into the page without losing the user's place.</summary>
    internal void Show(UsbInventorySnapshot snapshot, IReadOnlyList<UsbInventoryChange> changes)
    {
        string? leftName = changes
            .Where(c => c.Kind == UsbInventoryChangeKind.Removed)
            .FirstOrDefault(c => string.Equals(Current?.Device?.InstanceId, c.InstanceId, StringComparison.OrdinalIgnoreCase)) is not null
            ? Current!.Device!.DisplayName
            : null;
        _arrivals.Take(changes);

        _browser = new UsbBrowser(snapshot, _maps);
        SyncTree(Root);
        foreach (var arrived in changes.Where(c => c.Kind == UsbInventoryChangeKind.Arrived && c.Device is not null))
            RevealArrival(arrived.Device!.Location.PortPath);
        if (!_started || Current is null) return;

        if (_browser.Resolve(CurrentPath) is not { } current)
        {
            leftName ??= Current.Name;
            Go(_browser.NearestExisting(CurrentPath));
            Status = Str.Format("UsbProbe.Status.Disconnected", leftName);
            return;
        }

        Current = current;
        IsTopologyListing = IsTopology(current);
        SyncRows(current);
        Detail = new UsbDetailViewModel(SelectedRow?.Location ?? current);
        Announce();
        if (UsbChangeWords.Describe(changes) is { } said) Status = said;
    }

    /// <summary>Updates the listing row by row, so the selection and scroll position stay where they were.</summary>
    void SyncRows(UsbLocation location)
    {
        var children = _browser.Children(location);
        var existing = Rows.ToDictionary(r => r.Path);
        var wanted = new List<UsbListRow>(children.Count);
        foreach (var child in children)
        {
            if (existing.TryGetValue(child.Path, out var row)) row.Update(child, _arrivals.IsNew(child));
            else row = new UsbListRow(child, _arrivals.IsNew(child));
            wanted.Add(row);
        }

        var keep = wanted.ToHashSet();
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!keep.Contains(Rows[i])) Rows.RemoveAt(i);
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = Rows.IndexOf(wanted[i]);
            if (at < 0) Rows.Insert(i, wanted[i]);
            else if (at != i) Rows.Move(at, i);
        }
        if (SelectedRow is not null && !keep.Contains(SelectedRow)) SelectedRow = null;
        CountShown();
    }

    string Summary()
    {
        var root = _browser.Root;
        return _names.Current?.Version is { } version ? Str.Format("UsbProbe.Status.SummaryWithNames", root.Summary, version) : root.Summary;
    }

    // ── Device names ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The monthly look for a newer usb.ids — off the UI thread, and silent unless it fails.</summary>
    void CheckNamesInBackground() => _ = Task.Run(async () =>
    {
        try
        {
            if (await _upkeep.CheckIfDueAsync(_lifetime.Token).ConfigureAwait(false) is { } failed)
                await _shell.RunOnUiAsync(() => Status = Str.Format("UsbProbe.Status.NamesCheckFailed", failed)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    });

    void OnNamesChanged(object? sender, EventArgs e) => _ = ApplyNamesAsync();

    /// <summary>A newer usb.ids arrived (here or from Options): name everything from it.</summary>
    async Task ApplyNamesAsync()
    {
        try
        {
            var names = _names.Current;
            var snapshot = await _inventory.UseNamesAsync(names, _lifetime.Token).ConfigureAwait(false);
            await _shell.RunOnUiAsync(() =>
            {
                if (_disposed) return;
                _maps = new UsbDescriptorMapCache(names);
                Show(snapshot, []);
                Status = Str.Format("UsbProbe.Status.NamesUpdated", names?.Version ?? "?");
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _names.Changed -= OnNamesChanged;
        _inventory.Changed -= OnInventoryChanged;
        _lifetime.Cancel();
        _inventory.Dispose();
        _lifetime.Dispose();
    }
}
