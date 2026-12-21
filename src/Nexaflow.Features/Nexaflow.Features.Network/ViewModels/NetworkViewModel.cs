using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Network.Model;
using Nexaflow.IO.Network.Actions;
using Nexaflow.IO.Network.Adapters;
using Nexaflow.IO.Network.Model;
using Nexaflow.IO.Network.Probes;
using Nexaflow.Plugins;
using Nexaflow.Localization;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Features.Network.ViewModels;

/// <summary>
/// The discovery page.
/// </summary>
/// <remarks>
/// <para>
/// It knows about no protocol, no probe and no action. Layers and actions both arrive as subfeature handles; what the
/// layers find goes into the page's <see cref="DeviceDiscovery"/>, whose graph decides when two findings are one device,
/// and the actions are offered for whichever device is selected. A new capability of either kind is a new assembly, and —
/// for a discovery that is merely request and response — a new JSON file.
/// </para>
/// <para>
/// Everything that reaches the wire goes through the discovery's guard; what is here is what the page shows and when.
/// </para>
/// </remarks>
public sealed partial class NetworkViewModel : ObservableObject, IPageViewModel
{
    private readonly IReadOnlyList<ISubfeatureHandle<INetworkProbe>> _layers;
    private readonly IReadOnlyList<ISubfeatureHandle<IDeviceAction>> _actions;
    private readonly NetworkConfig _config;
    private readonly IShellServices _shell;
    private readonly DeviceDiscovery _discovery;

    /// <summary>
    /// Everything this page has in flight, cancelled when its tab closes for good.
    /// </summary>
    /// <remarks>
    /// Options → Save closes and reopens the tab to apply what changed, and the page being closed must stop sending then
    /// rather than finish a sweep under settings the user has just changed — the kill switch among them.
    /// </remarks>
    private readonly CancellationTokenSource _lifetime = new();
    private Task _inFlight = Task.CompletedTask;

    public NetworkViewModel(IReadOnlyList<ISubfeatureHandle<INetworkProbe>> layers,
                            IReadOnlyList<ISubfeatureHandle<IDeviceAction>> actions,
                            NetworkConfig config,
                            IShellServices shell)
        : this(layers, actions, config, shell, DeviceDiscovery.OnThisMachine(config)) { }

    /// <param name="discovery">What the page sends through: its guard, its adapters and its wire. The app gives it the machine's own;
    /// a test gives it a wire that sends nothing.</param>
    public NetworkViewModel(IReadOnlyList<ISubfeatureHandle<INetworkProbe>> layers,
                            IReadOnlyList<ISubfeatureHandle<IDeviceAction>> actions,
                            NetworkConfig config,
                            IShellServices shell,
                            DeviceDiscovery discovery)
    {
        _layers = layers;
        _actions = actions;
        _config = config;
        _shell = shell;

        foreach (var layer in layers)
        {
            var row = new LayerRow(layer.Id, layer.DisplayName, layer.Description,
                                   config.LayerEnabled.TryGetValue(layer.Id, out var on) ? on : layer.DefaultEnabled);
            row.PropertyChanged += OnLayerSwitched;
            Layers.Add(row);
        }

        _discovery = discovery;

        Status = Adapters.Count == 0
            ? Str.Get("Network.Status.NoAdapter")
            : !config.Enabled
                ? Str.Get("Network.Status.SendingOff")
                : Str.Format("Network.Status.ReadyFormat", Adapters.Count, Layers.Count);
    }

    public IReadOnlyList<NetworkAdapterInfo> Adapters => _discovery.Adapters;
    public ObservableCollection<LayerRow> Layers { get; } = [];
    public ObservableCollection<DeviceRow> Devices { get; } = [];
    public ObservableCollection<string> Log { get; } = [];

    /// <summary>What the panel is about. Null when nothing is selected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen))]
    private DeviceRow? _selected;

    /// <summary>Whether the panel is shown: only while a device is selected, so at rest there is no pane full of nothing.</summary>
    public bool IsPanelOpen => Selected is not null;

    /// <summary>The panel tabs. The first is what discovery knows; the rest are what actions found.</summary>
    public ObservableCollection<PanelTab> Tabs { get; } = [];

    public ObservableCollection<ActionRow> Actions { get; } = [];

    [ObservableProperty] private PanelTab? _activeTab;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isSweeping;

    /// <summary>The most devices the assistant is told about one by one; past this it is told how many more there are.</summary>
    private const int ListedDevices = 200;

    /// <summary>
    /// What the page shows, for the assistant: the adapters it looks through, where discovery stands, each device found with
    /// its addresses, how it was found and whether it is still there, and the device open in the panel with what is known of it.
    /// </summary>
    public string GetContext()
    {
        var context = new StringBuilder();
        context.AppendLine("Network discovery page: the devices on this computer's network segments.");
        context.AppendLine(IsSweeping ? $"A discovery sweep is running. {Status}" : Status);
        if (Adapters.Count > 0)
            context.AppendLine("Adapters looked through: " + string.Join(", ", Adapters.Select(adapter => adapter.Name)));

        if (Devices.Count == 0)
        {
            context.AppendLine("No devices found yet.");
        }
        else
        {
            context.AppendLine($"{Devices.Count} device(s):");
            foreach (var device in Devices.Take(ListedDevices))
                context.AppendLine($"  - {Described(device)}");
            if (Devices.Count > ListedDevices) context.AppendLine($"  (+{Devices.Count - ListedDevices} more)");
        }

        if (Selected is { } open)
        {
            context.AppendLine($"Open in the panel: {open.Name}" + (ActiveTab is { } tab ? $" ({tab.Title})" : ""));
            foreach (var fact in ActiveTab?.Rows ?? [])
                context.AppendLine($"  {fact.Label}: {fact.Value}" + (fact.Contested ? " (contested)" : ""));
        }
        return context.ToString().TrimEnd();
    }

    private static string Described(DeviceRow device)
    {
        var parts = new List<string> { device.Name };
        if (device.IPv4.Count > 0) parts.Add("IPv4 " + string.Join(" ", device.IPv4));
        if (device.IPv6.Count > 0) parts.Add("IPv6 " + string.Join(" ", device.IPv6));
        if (device.Mac.Length > 0) parts.Add("MAC " + device.Mac);
        if (device.Detail.Length > 0) parts.Add(device.Detail);
        parts.Add($"found by {device.FoundBy}");
        parts.Add(device.Presence switch
        {
            Presence.Present => "present",
            Presence.Stale   => "not re-confirmed",
            _                => "absent",
        } + (device.IsNew ? ", new" : ""));
        return string.Join("; ", parts);
    }

    /// <summary>The device whose name, address or MAC is <paramref name="words"/>: exactly, or failing that the one device it is part of.
    /// Null when none, or when several, are.</summary>
    internal DeviceRow? FindDevice(string words, out int matches)
    {
        var wanted = words.Trim();
        bool Is(DeviceRow device) =>
            device.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || device.Mac.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || device.IPv4.Concat(device.IPv6).Any(address => address.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        bool Has(DeviceRow device) =>
            device.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)
            || device.IPv4.Concat(device.IPv6).Any(address => address.Contains(wanted, StringComparison.OrdinalIgnoreCase));

        var found = wanted.Length == 0 ? [] : Devices.Where(Is).ToList();
        if (found.Count == 0 && wanted.Length > 0) found = [.. Devices.Where(Has)];
        matches = found.Count;
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>What the page offers the assistant: looking at a device the page has found, and running discovery, which asks first and is
    /// held to the kill switch and limits of Options → Network. There is no device action: nothing here changes anything on a device.</summary>
    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool(
            "show_device",
            "Open one of the devices already found in the panel, as clicking its row does, and answer what is known of it and how each fact was learned. Names, IPv4 or IPv6 addresses or a MAC identify it.",
            [new ClientToolParameter("device", "The device's name, address or MAC, exactly or in part.")],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                var words = ToolArgs.Str(args, "device", "name") ?? "";
                if (words.Trim().Length == 0) return Task.FromResult(ToolResult.Error("No device named."));
                if (Devices.Count == 0) return Task.FromResult(ToolResult.Error("No devices have been found yet."));
                if (FindDevice(words, out var matches) is not { } device)
                    return Task.FromResult(ToolResult.Error(matches == 0
                        ? $"No device found matching '{words}'."
                        : $"{matches} devices match '{words}': name one of them more exactly."));
                Selected = device;
                return Task.FromResult(ToolResult.Ok($"Opened {device.Name}", GetContext()));
            }),

        new DelegateClientTool(
            "network_discover",
            "Run discovery as the page's Discover button does: the switched-on layers look over this computer's network segments, and the devices found are listed. It sends only what the person's Options → Network settings allow — it does nothing while sending is switched off there, and stays within the packet and time limits set there, which it cannot change. Needs the person's approval.",
            [],
            ToolSafety.RequiresApproval,
            (_, ct) => DiscoverForAssistantAsync(ct)),
    ];

    /// <summary>The local network the page discovers on — one per machine, so a second Network tab pinned beside it is the same scope.</summary>
    public string? GetSecurityContext() => "local-network";

    /// <summary>Runs a sweep as the Discover button does, once the person has approved it, and says what was found. The kill switch and
    /// the limits are the ones the page was opened with: they are the person's, and the sweep is bounded by them.</summary>
    private async Task<ToolResult> DiscoverForAssistantAsync(CancellationToken ct)
    {
        if (!_config.Enabled)
            return ToolResult.Error("Sending is switched off in Options → Network, so nothing was sent. Only the person can switch it on.");
        if (Adapters.Count == 0) return ToolResult.Error(Str.Get("Network.Status.NoAdapter"));
        if (IsSweeping) return ToolResult.Error("A discovery sweep is already running.");
        if (!DiscoverCommand.CanExecute(null))
            return ToolResult.Error("Every discovery layer is switched off on the page, so there is nothing to run.");

        try { await DiscoverCommand.ExecuteAsync(null).WaitAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ToolResult.Error($"Discovery failed: {ex.Message}"); }

        return ToolResult.Ok(Status, GetContext());
    }

    /// <summary>Remembers a layer switch, so the page opens the way it was left.</summary>
    private void OnLayerSwitched(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LayerRow.IsEnabled) || sender is not LayerRow row) return;

        _config.LayerEnabled[row.Id] = row.IsEnabled;
        _shell.SaveFeatureConfig(_config);
        DiscoverCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Stops whatever the page has in flight. Called when its tab closes for good.
    /// </summary>
    public async Task ShutDownAsync()
    {
        _lifetime.Cancel();

        // A cancelled sweep ends in a cancellation, and anything else it ended in was reported to the page that is now
        // closing. There is nobody left to tell either way.
        try { await _inFlight.ConfigureAwait(false); }
        catch { }
    }

    // ── The panel ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Rebuilds the panel for whatever is selected.
    /// </summary>
    /// <remarks>
    /// The actions are recomputed rather than filtered at render time, because <c>AppliesTo</c> is the whole contract: a
    /// device that has published no web address is not offered a button for one, so the user never meets a control that
    /// cannot do anything.
    /// </remarks>
    partial void OnSelectedChanged(DeviceRow? value)
    {
        Tabs.Clear();
        Actions.Clear();
        ActiveTab = null;

        if (value is null) return;

        var discovery = new PanelTab(Str.Get("Network.Panel.Discovery"), "", canClose: false);
        discovery.Show(value.Node, value.Node.Facts.Where(f => f.SupersededUtc is null));
        Tabs.Add(discovery);
        ActiveTab = discovery;

        foreach (var handle in _actions)
            if (handle.Value.AppliesTo(value.Node)) Actions.Add(new ActionRow(handle.Value, RunActionAsync));
    }

    // ── Doing something to one of them ────────────────────────────────────────

    /// <summary>
    /// Runs one action against the selected device and folds anything it learned back into the graph.
    /// </summary>
    /// <remarks>
    /// An action is another way of finding out about a device, so what it returns goes in through the same door a probe's
    /// observation does. A ping that answers becomes a fact with a two-minute life, shown beside the ones ARP and SSDP
    /// contributed and saying which of them said so.
    /// </remarks>
    private async Task RunActionAsync(IDeviceAction action)
    {
        if (Selected is not { } target) return;

        // Anything that changes a device, or makes real noise on the segment, is agreed to first. A ping is neither; a scan
        // would be both.
        if (action.IsDestructive || action.Cost >= ProbeCost.Sweep)
            if (!await _shell.ConfirmAsync(action.DisplayName, action.Description)) return;

        var host = new DeviceActionHost(_discovery.NewTransport(), Adapters, _shell, Log.Add);

        try
        {
            var result = await Task.Run(() => action.PerformAsync(target.Node, host, _lifetime.Token))
                                   .ConfigureAwait(false);

            await _shell.RunOnUiAsync(() => Report(action, target, result));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The tab closed under it. There is no panel left to report to.
        }
        catch (Exception ex)
        {
            await _shell.RunOnUiAsync(() =>
                Show(new PanelTab(action.DisplayName, Str.Format("Network.Panel.FailedFormat", ex.Message),
                                  canClose: true, Drop) { ActionId = action.ActionId }));
        }
    }

    /// <summary>
    /// Puts what an action came back with into a tab of its own.
    /// </summary>
    /// <remarks>
    /// A tab rather than a line, because a line was where the result went to die: set, then cleared by the panel rebuilding
    /// before it had been drawn. A ping did its work, established two facts, and from the outside looked like a button that
    /// does nothing.
    /// </remarks>
    private void Report(IDeviceAction action, DeviceRow target, DeviceActionResult result)
    {
        var tab = new PanelTab(action.DisplayName, result.Message, canClose: true, Drop) { ActionId = action.ActionId };

        if (result.Learned is { } learned)
        {
            // Into the graph first, so what was learned belongs to the device and is dated, then shown here. Discovery is
            // refilled too — a fact learned by an action belongs in the history.
            _discovery.Learn(learned);
            tab.Show(target.Node, learned.Facts);

            if (Tabs.FirstOrDefault(t => !t.CanClose) is { } discovery)
                discovery.Show(target.Node, target.Node.Facts.Where(f => f.SupersededUtc is null));
        }

        Show(tab);
    }

    /// <summary>Shows a tab, replacing an earlier one from the same action rather than stacking them.</summary>
    private void Show(PanelTab tab)
    {
        if (Tabs.FirstOrDefault(t => t.CanClose && t.ActionId == tab.ActionId) is { } already) Tabs.Remove(already);

        Tabs.Add(tab);
        ActiveTab = tab;
    }

    private void Drop(PanelTab tab)
    {
        Tabs.Remove(tab);
        ActiveTab = Tabs.FirstOrDefault();
    }

    // ── Discovery ─────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanDiscover))]
    private async Task DiscoverAsync()
    {
        IsSweeping = true;
        DiscoverCommand.NotifyCanExecuteChanged();
        Status = Str.Get("Network.Status.Looking");

        try
        {
            var chosen = Layers.Where(l => l.IsEnabled).Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
            var probes = _layers.Where(h => chosen.Contains(h.Id)).Select(h => h.Value).ToList();

            // Everything below here is off the UI thread: reading a neighbour table takes milliseconds and an SSDP window
            // takes seconds, and a feature never touches the dispatcher itself. The rows are made there too.
            var sweep = Task.Run(async () =>
            {
                var found = await _discovery.SweepAsync(probes, _lifetime.Token).ConfigureAwait(false);
                return (Found: found, Rows: found.Devices.Select(DeviceRow.Of).ToList());
            }, _lifetime.Token);
            _inFlight = sweep;

            var (found, rows) = await sweep.ConfigureAwait(false);
            var summary = rows.Count == 0
                ? Str.Get("Network.Status.NothingAnswered")
                : Str.Format("Network.Status.FoundFormat", rows.Count, found.Observations, probes.Count);

            await _shell.RunOnUiAsync(() =>
            {
                var was = Selected?.Node.Id;

                Devices.Clear();
                foreach (var row in rows) Devices.Add(row);

                Log.Clear();
                foreach (var m in found.Log) Log.Add(m);

                Status = summary;

                // Keep the panel on whatever it was on. A sweep that silently deselected would throw away what the user
                // was reading every time it refreshed.
                Selected = was is null ? null : Devices.FirstOrDefault(d => d.Node.Id == was);
            });
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The tab closed mid-sweep. Nothing is waiting for the answer.
        }
        finally
        {
            await _shell.RunOnUiAsync(() =>
            {
                IsSweeping = false;
                DiscoverCommand.NotifyCanExecuteChanged();
            });
        }
    }

    private bool CanDiscover() => !IsSweeping && Adapters.Count > 0 && Layers.Any(l => l.IsEnabled);
}
