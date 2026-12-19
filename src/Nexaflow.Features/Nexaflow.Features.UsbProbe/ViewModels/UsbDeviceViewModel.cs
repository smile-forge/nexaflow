using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.UsbProbe.Models;
using Nexaflow.Icons;
using Nexaflow.IO.Usb.Binding;
using Nexaflow.IO.Usb.Browsing;
using Nexaflow.IO.Usb.Descriptors;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Naming;
using Nexaflow.IO.Usb.Tools;
using Nexaflow.Localization;
using Nexaflow.Plugins;

namespace Nexaflow.Features.UsbProbe.ViewModels;

/// <summary>
/// One device, opened from the USB page: what it is (Overview), what can be done with it now (Live tools), what it is
/// made of (Interfaces) and what is wrong with it (Diagnostics).
/// </summary>
/// <remarks>
/// <para>
/// The page follows the device rather than the port (<see cref="UsbDeviceTrack"/>): the device can be unplugged — the page
/// says so and its tools stop — and plugged back in, into the same port or another, and the page picks it up again.
/// </para>
/// <para>
/// Live tools come from <see cref="IUsbToolProvider"/> plugins, offered the device whenever its functions change. The
/// page knows none of them: each tool is a headless view-model drawn by the view its own assembly marks as drawing it,
/// and the page adds the tile around it. Whatever on the device no tool covers gets a last tile saying what it is and why.
/// </para>
/// </remarks>
public sealed partial class UsbDeviceViewModel : ObservableObject, IPageViewModel, IDisposable
{
    public const int OverviewTab = 0, LiveToolsTab = 1, InterfacesTab = 2, DiagnosticsTab = 3;

    readonly IUsbDeviceInventory _inventory;
    readonly UsbIdsStore _names;
    readonly IReadOnlyList<ISubfeatureHandle<IUsbToolProvider>> _providers;
    readonly IShellServices _shell;
    readonly IUsbDeviceBroker _broker;
    readonly CancellationTokenSource _lifetime = new();
    readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);
    readonly ToolHost _host;
    readonly UsbDebugCollector _debug;
    readonly UsbDeviceTrack _track;

    UsbDescriptorMapCache _maps;
    UsbBrowser _browser;
    int _offerGeneration;
    bool _started, _pageShown, _disposed, _readFailed, _offering;

    public UsbDeviceViewModel(IUsbDeviceInventory inventory, UsbIdsStore names,
        IReadOnlyList<ISubfeatureHandle<IUsbToolProvider>> providers, IShellServices shell, IUsbDeviceBroker broker, string target)
    {
        _inventory = inventory;
        _names = names;
        _providers = providers;
        _shell = shell;
        _broker = broker;
        _track = new UsbDeviceTrack(target);
        _maps = new UsbDescriptorMapCache(names.Current);
        _browser = new UsbBrowser(UsbInventorySnapshot.Empty, _maps);
        _host = new ToolHost(this);
        _debug = new UsbDebugCollector(providers, shell, names);
        _names.Changed += OnNamesChanged;
    }

    /// <summary>The device was found, renamed or moved port — the registration re-titles the tab.</summary>
    public event Action? Moved;

    [ObservableProperty] private UsbDeviceNode? _device;
    [ObservableProperty] private UsbLocation? _location;
    [ObservableProperty] private bool _isPresent;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private int _selectedTab;

    public string Title => Device?.DisplayName ?? _track.Target;

    /// <summary>The device's port path — what the USB page and the agent's tools call it.</summary>
    public string Path => Device?.Location.PortPath ?? _track.Target;

    public string Ids => Device is { } d ? $"{d.VendorId:X4}:{d.ProductId:X4}" : "";
    public IconRef Icon => Location is { } l ? UsbIcons.Of(l) : IconRef.Fluent("usb_plug");
    public string Subtitle => Location?.Summary ?? "";

    /// <summary>Read, and the live tools offered: what the model is told names them.</summary>
    public bool IsContextReady => _started && !IsBusy && !_offering;

    // ── Overview ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What it is first, then its identity, connection and driver — not its functions or its problems, which
    /// the Interfaces and Diagnostics tabs show in full.</summary>
    public ObservableCollection<UsbFactGroup> FactGroups { get; } = [];

    // ── Live tools ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary><see cref="UsbToolTile"/>s in provider order, then a <see cref="UsbUncoveredTile"/> when anything is left.</summary>
    public ObservableCollection<UsbTile> Tiles { get; } = [];

    /// <summary>Why the Live tools tab is empty, when it is; null while it has tiles.</summary>
    [ObservableProperty] private string? _noTools;

    // ── Interfaces ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Each configuration, with its associations, interfaces and endpoints under what holds them.</summary>
    public ObservableCollection<UsbStructureNode> Structure { get; } = [];
    [ObservableProperty] private UsbStructureNode? _selectedStructure;
    [ObservableProperty] private UsbDetailViewModel? _structureDetail;
    [ObservableProperty] private int _structureDetailTab;

    // ── Diagnostics ────────────────────────────────────────────────────────────────────────────────────────

    public ObservableCollection<string> Problems { get; } = [];
    [ObservableProperty] private bool _hasProblems;
    public UsbToolLog Log { get; } = [];

    // ── Life ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The first look: reads the tree (or finds it already read by the USB page) and starts following it.</summary>
    public async Task StartAsync()
    {
        if (_started || _disposed) return;
        _started = true;
        IsBusy = true;
        Status = Str.Get("UsbProbe.Device.Status.Reading");
        try
        {
            await _inventory.StartAsync(_lifetime.Token);
            _inventory.Changed += OnInventoryChanged;
            Show(_inventory.Snapshot);
            Status = Device is null ? Str.Format("UsbProbe.Device.Status.NotFound", _track.Target) : "";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _readFailed = true;
            Status = Str.Format("UsbProbe.Device.Status.Failed", e.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(IsContextReady));
        }
    }

    /// <summary>The view is on screen or not: tools only run where they can be seen.</summary>
    public void SetPageShown(bool shown)
    {
        _pageShown = shown;
        SyncInView();
    }

    /// <summary>The shell re-pointing the tab at another device.</summary>
    public void Retarget(string target)
    {
        if (UsbLocationPath.Normalize(target) == Path) return;
        _track.Retarget(target);
        ClearTools();
        if (_started) Show(_inventory.Snapshot);
    }

    /// <summary>The shell re-pointing this tab: a new <c>device</c> moves the page to it; none leaves it where it is.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue(UsbDevicePageRegistration.DeviceParam, out var device)) Retarget(device);
    }

    partial void OnSelectedTabChanged(int value) => SyncInView();

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsContextReady));

    partial void OnSelectedStructureChanged(UsbStructureNode? value) =>
        StructureDetail = value is null ? null : new UsbDetailViewModel(value.Location);

    void SyncInView()
    {
        bool inView = _pageShown && SelectedTab == LiveToolsTab && IsPresent;
        foreach (var tile in Tiles.OfType<UsbToolTile>()) tile.SetInView(inView);
    }

    // ── Following the device ───────────────────────────────────────────────────────────────────────────────

    void OnInventoryChanged(object? sender, UsbInventoryChangedEventArgs e)
    {
        if (_disposed) return;
        _ = _shell.RunOnUiAsync(() =>
        {
            if (!_disposed) Show(e.Snapshot);
        });
    }

    /// <summary>Folds a newer snapshot in: the device as it now is, or the news that it has gone.</summary>
    internal void Show(UsbInventorySnapshot snapshot)
    {
        _browser = new UsbBrowser(snapshot, _maps);
        if (_track.Locate(snapshot, _browser) is not { } device)
        {
            if (IsPresent)
            {
                IsPresent = false;
                Status = Str.Format("UsbProbe.Device.Status.Unplugged", Title);
                ClearTools();
                _track.Lost();
                SyncInView();
            }
            return;
        }

        bool returned = !IsPresent && _track.InstanceId is not null;
        _track.Found(device);
        Device = device;
        Location = _browser.Resolve(device.Location.PortPath);
        IsPresent = true;

        RefreshOverview();
        RefreshStructure();
        RefreshProblems(device);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(Ids));
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(Subtitle));
        Moved?.Invoke();
        if (returned) Status = Str.Format("UsbProbe.Device.Status.Returned", Title);

        if (_track.OfferDue(device)) Offered = OfferAsync(device);
        SyncInView();
    }

    void RefreshOverview()
    {
        FactGroups.Clear();
        if (Location is not { } location) return;
        var shown = UsbLocationFacts.Of(location)
            .Where(g => g.Topic is not (UsbFactTopic.Functions or UsbFactTopic.Diagnostics))
            .OrderBy(g => g.Topic == UsbFactTopic.Summary ? 0 : 1);
        foreach (var group in shown) FactGroups.Add(group);
    }

    /// <summary>Each configuration with its associations, interfaces and endpoints, under what holds them; the place picked
    /// before is picked again, or else the first interface.</summary>
    void RefreshStructure()
    {
        string? keep = SelectedStructure?.Path;
        Structure.Clear();
        if (Location is not { } device) return;
        foreach (var configuration in _browser.Children(device).Where(c => c.Kind == UsbLocationKind.Configuration))
        {
            var node = new UsbStructureNode(configuration);
            Walk(node);
            Structure.Add(node);
        }
        var all = Structure.SelectMany(n => n.SelfAndBeneath()).ToList();
        SelectedStructure = all.FirstOrDefault(n => n.Path == keep)
            ?? all.FirstOrDefault(n => n.Location.Entry?.Type == UsbDescriptorType.Interface)
            ?? all.FirstOrDefault();

        void Walk(UsbStructureNode parent)
        {
            foreach (var child in _browser.Children(parent.Location))
            {
                if (child.Entry?.Type is not (UsbDescriptorType.InterfaceAssociation or UsbDescriptorType.Interface or UsbDescriptorType.Endpoint)) continue;
                var node = new UsbStructureNode(child);
                Walk(node);
                parent.Children.Add(node);
            }
        }
    }

    void RefreshProblems(UsbDeviceNode device)
    {
        Problems.Clear();
        foreach (var problem in UsbDeviceProblems.Of(device, Location, _browser)) Problems.Add(problem);
        HasProblems = Problems.Count > 0;
    }

    // ── Live tools ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The latest offer to the providers, done when its tiles are in place — what a test waits on.</summary>
    internal Task Offered { get; private set; } = Task.CompletedTask;

    async Task OfferAsync(UsbDeviceNode device)
    {
        int generation = ++_offerGeneration;
        SetOffering(true);
        try
        {
            var offered = await Task.Run(() => Collect(device));
            if (_disposed || generation != _offerGeneration || !IsPresent)
            {
                foreach (var (_, tool) in offered) tool.Dispose();
                return;
            }
            Reconcile(device, offered);
        }
        finally
        {
            // A newer offer keeps the page unready until it is in: only the latest says so.
            if (generation == _offerGeneration) SetOffering(false);
        }
    }

    void SetOffering(bool offering)
    {
        if (_offering == offering) return;
        _offering = offering;
        OnPropertyChanged(nameof(IsContextReady));
    }

    /// <summary>Every provider's tools for the device; a provider that throws is logged and skipped.</summary>
    List<(IUsbToolProvider Provider, IUsbTool Tool)> Collect(UsbDeviceNode device) =>
        UsbToolOffers.From(_providers, device, _host,
            (provider, e) => _ = _shell.RunOnUiAsync(() => AddLog(provider, Str.Format("UsbProbe.Device.Log.ProviderFailed", e.Message))));

    /// <summary>Replaces the tiles with the newly offered tools, keeping each tool's open or shut state by its key.</summary>
    void Reconcile(UsbDeviceNode device, List<(IUsbToolProvider Provider, IUsbTool Tool)> offered)
    {
        ClearTools();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, tool) in offered)
        {
            if (!seen.Add(tool.Key)) { tool.Dispose(); continue; }
            var tile = new UsbToolTile(tool, UsbFunctionCoverage.TileFunctionLabel(device, tool.FunctionInstanceId), !_collapsed.Contains(tool.Key));
            tile.PropertyChanged += OnTileChanged;
            Tiles.Add(tile);
        }

        var uncovered = device.IsEjected ? [] : UsbFunctionCoverage.Uncovered(device, offered.Select(o => o.Tool));
        if (uncovered.Count > 0) Tiles.Add(new UsbUncoveredTile(uncovered));

        NoTools = Tiles.Count > 0 ? null
            : device.IsEjected ? Str.Get("UsbProbe.Device.Tools.Ejected")
            : device.IsHub ? Str.Get("UsbProbe.Device.Tools.Hub")
            : Str.Get("UsbProbe.Device.Tools.None");
        SyncInView();
    }

    void OnTileChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not UsbToolTile tile || e.PropertyName != nameof(UsbToolTile.IsExpanded)) return;
        if (tile.IsExpanded) _collapsed.Remove(tile.Key);
        else _collapsed.Add(tile.Key);
    }

    void ClearTools()
    {
        foreach (var tile in Tiles.OfType<UsbToolTile>())
        {
            tile.PropertyChanged -= OnTileChanged;
            tile.Dispose();
        }
        Tiles.Clear();
        NoTools = null;
    }

    internal void AddLog(string tool, string message) => Log.Write(DateTimeOffset.Now, tool, message);

    /// <summary>The tile whose tool has this key or id — how the agent names one.</summary>
    internal UsbToolTile? Tile(string keyOrId) =>
        Tiles.OfType<UsbToolTile>().FirstOrDefault(t => t.Key == keyOrId)
        ?? Tiles.OfType<UsbToolTile>().FirstOrDefault(t => t.Tool.ToolId == keyOrId);

    // ── Commands ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Asks the device for its descriptors and strings again, waking it — standard GET_DESCRIPTOR requests only.</summary>
    [RelayCommand]
    private Task ReReadAsync() => ReReadNowAsync();

    /// <summary>The re-read behind the button and the agent's <c>usb_device_reread</c>.</summary>
    internal async Task ReReadNowAsync()
    {
        if (_track.InstanceId is not { } id || !IsPresent) return;
        IsBusy = true;
        try
        {
            await _inventory.RefreshDeviceAsync(id, _lifetime.Token);
            Show(_inventory.Snapshot);
            Status = Str.Format("UsbProbe.Device.Status.ReRead", Title);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally { IsBusy = false; }
    }

    /// <summary>Shows the device in the USB page's tree.</summary>
    [RelayCommand]
    private void OpenInExplorer() =>
        _shell.OpenTab(UsbProbePageRegistration.StaticPageKind, new() { [UsbProbePageRegistration.LocationParam] = Path });

    /// <summary>Copies the device's debug details — for the developers, see <see cref="UsbDebugCollector"/> — with what
    /// each tool open here sees and what they did.</summary>
    [RelayCommand]
    private Task CopyDebugDetailsAsync() =>
        TakeDebugDetailsAsync(device => _debug.CopyAsync(device, LiveTools(), Log.Lines(), _lifetime.Token));

    /// <summary>Saves the device's debug details as a .json, to send.</summary>
    [RelayCommand]
    private async Task SaveDebugDetailsAsync()
    {
        if (Device is not { } device || await _debug.PickSaveFileAsync(device) is not { } path) return;
        await SaveDebugDetailsToAsync(path);
    }

    /// <summary>Saves the device's debug details to <paramref name="path"/>, the status line saying how it went — the Save button with the
    /// file the person picked, or the agent's <c>usb_device_save_debug</c>.</summary>
    internal async Task<bool> SaveDebugDetailsToAsync(string path)
    {
        var failed = false;
        await TakeDebugDetailsAsync(async d =>
        {
            try { return await _debug.SaveAsync(path, d, LiveTools(), Log.Lines(), _lifetime.Token); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed = true; throw; }
        });
        return !failed && Device is not null;
    }

    async Task TakeDebugDetailsAsync(Func<UsbDeviceNode, Task<string>> take)
    {
        if (Device is not { } device) return;
        IsBusy = true;
        Status = Str.Get("UsbProbe.Status.CollectingDebug");
        try { Status = await take(device); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = Str.Format("UsbProbe.Status.DebugFailed", e.Message); }
        finally { IsBusy = false; }
    }

    IReadOnlyList<IUsbTool> LiveTools() => [.. Tiles.OfType<UsbToolTile>().Select(t => t.Tool)];

    // ── Names ──────────────────────────────────────────────────────────────────────────────────────────────

    void OnNamesChanged(object? sender, EventArgs e) => _ = _shell.RunOnUiAsync(() =>
    {
        if (_disposed) return;
        _maps = new UsbDescriptorMapCache(_names.Current);
        if (_started) Show(_inventory.Snapshot);
    });

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _names.Changed -= OnNamesChanged;
        _inventory.Changed -= OnInventoryChanged;
        _lifetime.Cancel();
        ClearTools();
        _inventory.Dispose();
        _lifetime.Dispose();
    }

    /// <summary>What a tool on this page may do outside itself.</summary>
    sealed class ToolHost(UsbDeviceViewModel page) : IUsbToolHost
    {
        public UsbIdsDatabase? Names => page._names.Current;

        public IUsbDeviceBroker DriverBroker => page._broker;

        public Task RunOnUiAsync(Action action) => page._shell.RunOnUiAsync(action);

        public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct, string? confirmLabel = null) =>
            page._shell.ConfirmAsync(title, message, confirmLabel, null, ct);

        public bool OpenPath(string path) => page._shell.HandleObject(path);

        public Task<string?> PickOpenFileAsync(IReadOnlyList<string>? extensions) => page._shell.PickOpenFileAsync(extensions, reach: FileReach.ThisComputer);

        public Task<string?> PickSaveFileAsync(string defaultFileName, IReadOnlyList<string>? extensions) =>
            page._shell.PickSaveFileAsync(defaultFileName, extensions, reach: FileReach.ThisComputer);

        public void OpenPage(string pageKind, IReadOnlyDictionary<string, string> parameters) =>
            page._shell.OpenTab(pageKind, new Dictionary<string, string>(parameters));

        public void Log(IUsbTool tool, string message)
        {
            string title = tool.Title;
            _ = page._shell.RunOnUiAsync(() =>
            {
                if (!page._disposed) page.AddLog(title, message);
            });
        }
    }
}
