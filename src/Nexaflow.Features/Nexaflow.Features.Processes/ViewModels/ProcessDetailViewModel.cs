using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Processes.ClientTools;
using Nexaflow.Features.Processes.Models;
using Nexaflow.Features.Processes.Services;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.Processes.ViewModels;

/// <summary>
/// The per-process details page (General / Performance / Threads / Modules / Handles as vertical tabs). Refreshes once a second
/// only while it is on screen. Performance figures update in place through <see cref="Detail"/>; the thread, module and handle
/// lists are each a <see cref="KeyedRows{T}"/>, reconciled by key so they keep their scroll each tick, and shown through the
/// section's search and the modules' sort. Sections that can't be read without elevation show a banner.
/// </summary>
public sealed partial class ProcessDetailViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IShellServices _shell;
    private readonly IProcessSource _source;
    private readonly IUiTimer _timer;
    private readonly SampleHistory _cpu = new();
    private int _pid;
    private bool _refreshing;
    private bool _suppressPriority;

    private readonly KeyedRows<ThreadInfo> _threads = new(ThreadId);
    private readonly KeyedRows<ModuleInfo> _modules = new(ModuleId);
    private readonly KeyedRows<HandleInfo> _handles = new(HandleId);

    /// <summary>Every thread, module and open handle read — what the refresh tick reconciles. Handles come from an elevated
    /// <c>process.inspect</c> on demand, never the tick: there is no managed API, and each load is one UAC.</summary>
    public ObservableCollection<ThreadInfo> Threads => _threads.All;
    public ObservableCollection<ModuleInfo> Modules => _modules.All;
    public ObservableCollection<HandleInfo> Handles => _handles.All;

    /// <summary>The lists as the page shows them: narrowed by a "?" search on their section, the modules in their sort.</summary>
    public ObservableCollection<ThreadInfo> ShownThreads => _threads.Shown;
    public ObservableCollection<ModuleInfo> ShownModules => _modules.Shown;
    public ObservableCollection<HandleInfo> ShownHandles => _handles.Shown;

    [ObservableProperty] private string _moduleSortColumn = nameof(ModuleInfo.Name);
    [ObservableProperty] private bool _moduleSortAscending = true;

    /// <summary>The priority classes the process can be set to, labelled in the user's language.</summary>
    public IReadOnlyList<PriorityChoice> PriorityChoices { get; } = PriorityChoice.All();

    [ObservableProperty] private string _title = Str.Get("Processes.Detail.Title");
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImagePath))]
    private ProcessDetail? _detail;
    [ObservableProperty] private bool _threadsDenied;
    [ObservableProperty] private bool _modulesDenied;
    [ObservableProperty] private bool _handlesLoaded;
    [ObservableProperty] private bool _handlesLoading;
    [ObservableProperty] private string? _handlesError;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isGone;

    /// <summary>The process has not been read once: reading it failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _detailUnreadable;
    [ObservableProperty] private bool _autoRefreshEnabled = true;
    [ObservableProperty] private string? _selectedPriority;
    [ObservableProperty] private IReadOnlyList<double> _cpuHistory = [];

    /// <summary>Upper bound of the CPU sparkline — scaled to the recent peak (<see cref="SampleHistory.PercentCeiling"/>).</summary>
    [ObservableProperty] private double _cpuHistoryMax = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _hasData;

    public ProcessDetailViewModel(IShellServices shell, int pid)
        : this(shell, pid, new LiveProcessSource()) { }

    public ProcessDetailViewModel(IShellServices shell, int pid, IProcessSource source)
    {
        _shell  = shell;
        _source = source;
        _pid    = pid;
        Title   = Str.Format("Processes.Detail.TitleFormat", pid);
        _modules.Order(ModuleInfo.Ordering(ModuleSortColumn, ModuleSortAscending));
        _timer  = shell.CreateUiTimer(TimeSpan.FromSeconds(1), TriggerRefresh);
        // The first read happens when the page is shown, not at construction.
    }

    [RelayCommand]
    private void SortModules(string column)
    {
        if (string.IsNullOrEmpty(column)) return;
        if (ModuleSortColumn == column) ModuleSortAscending = !ModuleSortAscending;
        else { ModuleSortColumn = column; ModuleSortAscending = true; }
        _modules.Order(ModuleInfo.Ordering(ModuleSortColumn, ModuleSortAscending));
    }

    public int Pid => _pid;

    /// <summary>The program's image path, once the process has been read; blank before then.</summary>
    public string ImagePath => Detail?.Path ?? "";

    // ── On screen ───────────────────────────────────────────────────────────────────────────────

    public void OnActivated()
    {
        if (AutoRefreshEnabled && !IsGone) _timer.Start();
        TriggerRefresh();
    }

    public void OnDeactivated() => _timer.Stop();

    partial void OnAutoRefreshEnabledChanged(bool value)
    {
        if (value && !IsGone) { _timer.Start(); TriggerRefresh(); }
        else _timer.Stop();
    }

    /// <summary>Shown again with a pid: inspects that process.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue("pid", out var s) && int.TryParse(s, out var pid))
            Reinitialize(pid);
    }

    /// <summary>The page is shown again with params — possibly another PID.</summary>
    public void Reinitialize(int pid)
    {
        if (pid == _pid) { TriggerRefresh(); return; }
        _pid = pid;
        Title = Str.Format("Processes.Detail.TitleFormat", pid);
        IsGone = false;
        DetailUnreadable = false;
        _cpu.Clear();
        _threads.Clear();
        _modules.Clear();
        _handles.Clear();
        HandlesLoaded = false;
        HandlesError = null;
        HasData = false;
        if (AutoRefreshEnabled) _timer.Start();
        TriggerRefresh();
    }

    [RelayCommand]
    private void RefreshNow() => TriggerRefresh();

    private void TriggerRefresh() => _ = ReadAgainAsync();

    /// <summary>Reads the process now and shows it, unless a read is already under way; completes when it has.</summary>
    internal async Task ReadAgainAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        int pid = _pid;
        try
        {
            var detail = await Task.Run(() => _source.ReadDetail(pid));
            if (pid == _pid) ApplyDetail(detail);
        }
        catch
        {
            // The tab stays alive, and one never read says so rather than gathering for ever.
            if (pid == _pid && !HasData) DetailUnreadable = true;
        }
        finally { _refreshing = false; }
    }

    internal void ApplyDetail(ProcessDetail? d)
    {
        if (d is null)
        {
            IsGone = true;
            _timer.Stop();
            return;
        }

        Detail = d;
        DetailUnreadable = false;
        Title  = $"{d.Name} ({d.Pid})";
        ThreadsDenied = d.ThreadsDenied;
        ModulesDenied = d.ModulesDenied;

        _threads.Take(d.Threads);
        _modules.Take(d.Modules);

        _cpu.Push(d.CpuPercent);
        CpuHistory    = _cpu.Values;
        CpuHistoryMax = _cpu.PercentCeiling();

        _suppressPriority = true;
        SelectedPriority = d.PriorityClass;
        _suppressPriority = false;

        if (!HasData) HasData = true;
    }

    partial void OnSelectedPriorityChanged(string? value)
    {
        if (_suppressPriority || string.IsNullOrEmpty(value)) return;
        if (Detail is not null && value == Detail.PriorityClass) return;
        _ = ApplyPriority(value);
    }

    private async Task ApplyPriority(string priority)
    {
        await ProcessActions.SetPriorityAsync(_shell, _pid, Detail?.Name ?? $"PID {_pid}", priority);
        TriggerRefresh();
    }

    [RelayCommand]
    private async Task Kill()
    {
        var name = Detail?.Name ?? Str.Format("Processes.PidFormat", _pid);
        var (title, body) = ProcessWords.KillQuestion(name, _pid, tree: false);
        if (!await _shell.ConfirmAsync(title, body)) return;
        await ProcessActions.KillAsync(_shell, _pid, name, tree: false);
        TriggerRefresh();
    }

    /// <summary>Loads the process's open handles (and, for a protected process, its modules and command line) through one
    /// elevated <c>process.inspect</c>. Driven by the Handles tab's button, never the refresh tick.</summary>
    [RelayCommand]
    private Task LoadHandles() => LoadHandlesAsync();

    /// <summary>Loads the process's open handles (and, for a protected process, its modules and command line) through one elevated
    /// <c>process.inspect</c> — the person is asked to elevate. Whatever went wrong is left in <see cref="HandlesError"/>.</summary>
    internal async Task LoadHandlesAsync()
    {
        if (HandlesLoading) return;
        HandlesLoading = true;
        HandlesError = null;
        try
        {
            var r = await ProcessInspect.InspectAsync(_shell, _pid, "all");
            ApplyInspect(r);
        }
        finally { HandlesLoading = false; }
    }

    /// <summary>Ends this process, with its children when asked, as the Kill button does once the person has said yes.</summary>
    internal async Task<ProcessActionOutcome> KillByToolAsync(bool tree)
    {
        var outcome = await ProcessActions.KillAsync(_shell, _pid, Detail?.Name ?? Str.Format("Processes.PidFormat", _pid), tree);
        TriggerRefresh();
        return outcome;
    }

    /// <summary>Changes this process's priority, as the priority list does when a class is picked.</summary>
    internal async Task<ProcessActionOutcome> SetPriorityByToolAsync(string priority)
    {
        var outcome = await ProcessActions.SetPriorityAsync(_shell, _pid, Detail?.Name ?? Str.Format("Processes.PidFormat", _pid), priority);
        TriggerRefresh();
        return outcome;
    }



    public IReadOnlyList<IClientTool> GetClientTools() => ProcessDetailTools.For(this);

    internal void ApplyInspect(ProcessInspect.InspectResult r)
    {
        if (r.Declined) { HandlesError = Str.Get("Processes.Detail.Handles.Declined"); return; }
        if (!r.Success) { HandlesError = r.Message; _shell.ShowError(r.Message); return; }

        _handles.Take(r.Handles);
        HandlesLoaded = true;

        if (r.Modules is { } mods)
        {
            _modules.Take(mods);
            ModulesDenied = false;
        }
        if (r.CommandLine is { Length: > 0 } cl && Detail is not null)
            Detail = Detail with { CommandLine = cl };
    }

    [RelayCommand]
    private void OpenLocation()
    {
        var dir = string.IsNullOrWhiteSpace(Detail?.Path) ? null : System.IO.Path.GetDirectoryName(Detail!.Path);
        if (string.IsNullOrEmpty(dir)) { _shell.ShowError(Str.Get("Processes.Error.ImagePathUnavailable")); return; }
        OpenFolder(dir, Detail!.Name);
    }

    [RelayCommand]
    private void OpenModuleLocation(ModuleInfo? module)
    {
        var dir = string.IsNullOrWhiteSpace(module?.Path) ? null : System.IO.Path.GetDirectoryName(module!.Path);
        if (string.IsNullOrEmpty(dir)) { _shell.ShowError(Str.Get("Processes.Error.ModulePathUnavailable")); return; }
        OpenFolder(dir, module!.Name);
    }

    private void OpenFolder(string dir, string label) =>
        _shell.OpenTab("FileSystem", new Dictionary<string, string>
        {
            ["mode"]  = "path",
            ["path"]  = dir,
            ["label"] = label,
        });

    [RelayCommand]
    private async Task CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(text));
    }

    // ── IPageViewModel ─────────────────────────────────────────────────────────────────────────────

    public string GetContext()
    {
        if (IsGone) return $"Process {_pid} has exited.";
        if (Detail is { } d) return ProcessWords.DetailContext(d);
        return DetailUnreadable ? $"Process {_pid} could not be read." : $"Process {_pid}: still gathering…";
    }

    public bool IsContextReady => HasData || IsGone || DetailUnreadable;

    public ContextSecurityRisk GetContextSecurityRisk() => ContextSecurityRisk.High;

    public string? GetSecurityContext() => "running-processes";

    public void Dispose()
    {
        _timer.Dispose();
        (_source as IDisposable)?.Dispose();
    }
}
