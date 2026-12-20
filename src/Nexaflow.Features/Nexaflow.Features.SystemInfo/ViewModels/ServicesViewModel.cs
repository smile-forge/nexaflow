using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.SystemInfo.ClientTools;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Features.SystemInfo.Services;
using Nexaflow.Interaction;

namespace Nexaflow.Features.SystemInfo.ViewModels;

/// <summary>
/// The Windows Services page: the list (<see cref="ServiceList"/>) read off the UI thread, the rows the filter keeps, and
/// the control and startup-type changes each row asks for, run through the elevated privilege bridge (one UAC prompt per
/// action). Exposes the list to the AI as a summary plus read/act client tools.
/// </summary>
public sealed partial class ServicesViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IShellServices _shell;
    private readonly IServicesCollector _collector;
    private readonly ServiceList _list = new();
    private readonly CancellationTokenSource _cts = new();

    /// <summary>The row each service is shown in, made once per gather so a row keeps its view while the filter moves.</summary>
    private Dictionary<ServiceRow, ServiceItemViewModel> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoading;

    [ObservableProperty]
    private string _filterText = "";

    /// <summary>The rows the filter keeps, in the list's order.</summary>
    public ObservableCollection<ServiceItemViewModel> VisibleServices { get; } = [];

    /// <summary>Startup types offered in the per-row picker.</summary>
    public IReadOnlyList<StartModeOption> StartModes => StartModeOption.Offered;

    private string _contextText = "Windows services: still gathering…";

    public ServicesViewModel(IShellServices shell) : this(shell, new ServicesCollector()) { }

    public ServicesViewModel(IShellServices shell, IServicesCollector collector)
    {
        _shell = shell;
        _collector = collector;
        Refresh();
    }

    partial void OnFilterTextChanged(string value)
    {
        // Typing over the box drops whatever "?" put behind it — the text on screen is always what is
        // being filtered by.
        if (!_suppressFilterReset) ClearSearchState();
        _list.Filter.Text = value;
        ShowVisible();
    }

    [RelayCommand]
    private void Refresh() => _ = ReadAgainAsync();

    /// <summary>Reads the services again in the background and shows them; completes when they are shown (at once, if a read is already under way).</summary>
    internal Task ReadAgainAsync()
    {
        if (IsLoading) return Task.CompletedTask;
        IsLoading = true;

        var done = new TaskCompletionSource();
        var task = new LoadServicesTask(_collector);
        _shell.QueueBackgroundTask(task, onComplete: ok =>
        {
            if (ok && task.Result is { } rows) Load(rows);
            else if (_list.All.Count == 0) _contextText = "Windows services: they could not be read.";
            IsLoading = false;
            done.TrySetResult();
        }, _cts.Token);
        return done.Task;
    }

    /// <summary>Shows the services a gather read in place of the last ones.</summary>
    internal void Load(IReadOnlyList<ServiceRow> rows)
    {
        _list.Replace(rows);
        _items = rows.ToDictionary(r => r, r => new ServiceItemViewModel(r, this));
        ShowVisible();
        UpdateContext();
    }

    /// <summary>Brings the shown rows to what the filter keeps, changing only what differs.</summary>
    private void ShowVisible() => VisibleServices.SyncTo([.. _list.Visible().Select(r => _items[r])]);

    /// <summary>Runs a service control op via the bridge and refreshes the row. Shared by the rows and the tools.</summary>
    internal async Task<ElevatedResult> ControlAsync(ServiceRow row, string op)
    {
        if (row is null) return ElevatedResult.Fail(ElevatedErrorKind.Unexpected, "No service.");
        var res = await _shell.RunElevatedAsync(
            ElevatedRequest.Single(op, (ElevatedArgs.ServiceName, row.Name)));
        if (!res.Success && !res.WasDeclined) _shell.ShowError(res.Message);
        RefreshRow(row);
        return res;
    }

    /// <summary>Applies a startup-mode change via the bridge and reads the row's real state back.</summary>
    internal async Task<ElevatedResult> SetStartModeAsync(ServiceRow row, string mode)
    {
        var res = await _shell.RunElevatedAsync(ElevatedRequest.Single(ElevatedOps.ServiceSetStartMode,
            (ElevatedArgs.ServiceName, row.Name), (ElevatedArgs.StartMode, mode)));
        if (!res.Success && !res.WasDeclined) _shell.ShowError(res.Message);
        RefreshRow(row);
        return res;
    }

    private void RefreshRow(ServiceRow row)
    {
        if (_collector.ReadState(row.Name) is not { } state) return;
        row.Status    = state.Status;
        row.StartMode = state.StartMode;
        UpdateContext();
    }

    internal ServiceRow? Find(string nameOrDisplay) => _list.Find(nameOrDisplay);

    internal IReadOnlyList<ServiceRow> Snapshot() => [.. _list.All];

    private void UpdateContext() => _contextText = _list.Describe(Environment.MachineName);

    // ── IPageViewModel ──────────────────────────────────────────────────────────────────────────
    public string GetContext() =>
        IsLoading && _list.All.Count == 0 ? "Windows services: still gathering…" : _contextText;

    public bool IsContextReady => !IsLoading;

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new ServiceTools.GetServices(this),
        new ServiceTools.FindService(this),
        new ServiceTools.GetService(this),
        new ServiceTools.StartService(this),
        new ServiceTools.StopService(this),
        new ServiceTools.RestartService(this),
        new ServiceTools.SetServiceStartMode(this),
        new ServiceTools.PauseService(this),
        new ServiceTools.ResumeService(this),
        new DelegateClientTool(
            "refresh_services",
            "Read the services again now, as the page's refresh button does, and answer how they stand.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                await ReadAgainAsync();
                return ToolResult.Ok("read again", GetContext());
            }),
    ];

    public string? GetSecurityContext() => "system-services";

    public ContextSecurityRisk GetContextSecurityRisk() => ContextSecurityRisk.High;

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
