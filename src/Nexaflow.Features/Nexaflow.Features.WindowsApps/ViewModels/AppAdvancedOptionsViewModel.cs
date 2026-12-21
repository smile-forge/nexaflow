using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.Features.WindowsApps.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsApps.ViewModels;

/// <summary>
/// The "Advanced options" side pane for one Store app — the same surface Windows offers: the
/// background-execution dropdown, Terminate / Repair / Reset, a Move-to-another-drive picker, and the
/// list of add-ons installed against the app.
///
/// Every operation is queued onto the shell's background-activity queue (the completion callback comes
/// back marshalled), so the pane never blocks the UI thread and never touches the dispatcher itself.
/// The destructive ones — Reset and removing an add-on — confirm first.
/// </summary>
public sealed partial class AppAdvancedOptionsViewModel : ObservableObject
{
    private readonly IShellServices _shell;
    private readonly InstalledAppsService _service;
    private readonly IStoreAppOperations? _ops;
    private readonly Action _close;

    /// <summary>The row this pane describes. Re-pointed at the fresh item after a rescan.</summary>
    [ObservableProperty] private InstalledAppItem _item;

    /// <summary>An operation is in flight — the pane's buttons are disabled while it runs.</summary>
    [ObservableProperty] private bool _isBusy;

    /// <summary>The outcome of the last operation, shown under the buttons. Null when there's nothing to say.</summary>
    [ObservableProperty] private string? _status;

    /// <summary>Set when the pane was opened by "Move…" rather than "Advanced options".</summary>
    [ObservableProperty] private bool _moveHighlighted;

    /// <summary>False until the add-on scan has run once, so "none" isn't claimed before we looked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoAddOns))]
    private bool _addOnsScanned;

    /// <summary>The scan ran and found no add-ons — only then does the pane say there are none.</summary>
    public bool HasNoAddOns => AddOnsScanned && AddOns.Count == 0;

    public ObservableCollection<AppAddOn> AddOns { get; } = [];
    public ObservableCollection<AppVolume> Volumes { get; } = [];

    /// <summary>The background dropdown's choices, looked up once for this pane.</summary>
    public IReadOnlyList<BackgroundModeOption> BackgroundModes { get; } = BackgroundModeOption.All;

    /// <summary>The drive Move would relocate the package to.</summary>
    [ObservableProperty] private AppVolume? _selectedVolume;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackgroundModeDescription))]
    private BackgroundModeOption? _selectedBackgroundMode;

    /// <summary>What the chosen background mode means, under the dropdown; nothing until the stored mode is read.</summary>
    public string? BackgroundModeDescription => SelectedBackgroundMode?.Description;

    /// <summary>Guards the initial read from being written straight back as if the user had chosen it.</summary>
    private bool _applyingStoredMode;

    public AppAdvancedOptionsViewModel(IShellServices shell, InstalledAppsService service,
                                       InstalledAppItem item, Action close)
    {
        _shell   = shell;
        _service = service;
        _ops     = service.StoreOperations;
        _item    = item;
        _close   = close;

        AddOns.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoAddOns));
    }

    /// <summary>Dismisses the pane. Owned here so the view binds one DataContext, not its grandparent's.</summary>
    [RelayCommand]
    private void Close() => _close();

    /// <summary>Reads the stored background policy and kicks off the drive + add-on scans; <see cref="Loaded"/> completes when they land.</summary>
    public void Load()
    {
        var family = Item.App.PackageFamilyName;
        if (!string.IsNullOrWhiteSpace(family))
        {
            _applyingStoredMode = true;
            SelectedBackgroundMode = BackgroundModeOption.For(_service.BackgroundAccess.Get(family));
            _applyingStoredMode = false;
        }

        Loaded = Task.WhenAll(LoadVolumesAsync(), ScanAddOnsAsync());
    }

    /// <summary>Completes once the drive and add-on scans a freshly opened pane started have landed.</summary>
    public Task Loaded { get; private set; } = Task.CompletedTask;

    /// <summary>Points the pane at the equivalent row from a fresh scan, keeping it open across a refresh.</summary>
    public void Rebind(InstalledAppItem item) => Item = item;

    // ── Background execution ──────────────────────────────────────────────────

    partial void OnSelectedBackgroundModeChanged(BackgroundModeOption? value)
    {
        if (_applyingStoredMode || value is null) return;

        var family = Item.App.PackageFamilyName;
        if (string.IsNullOrWhiteSpace(family)) return;

        _lastModeChange = ApplyBackgroundMode(family, value);
    }

    private AppActionOutcome _lastModeChange;

    private AppActionOutcome ApplyBackgroundMode(string family, BackgroundModeOption mode)
    {
        if (_service.BackgroundAccess.Set(family, mode.Mode))
        {
            var set = Str.Format("WindowsApps.Advanced.Background.SetFormat", mode.Label);
            Status = set;
            return new(true, set);
        }

        var failed = Str.Format("WindowsApps.Advanced.Background.SetFailedFormat", Item.Name);
        _shell.ShowError(failed);
        return new(false, failed);
    }

    /// <summary>Chooses <paramref name="mode"/> in the background dropdown, as picking it does, and says what became of the setting.</summary>
    internal AppActionOutcome ChooseBackgroundMode(BackgroundAppMode mode)
    {
        if (string.IsNullOrWhiteSpace(Item.App.PackageFamilyName))
            return new(false, "This package has no family name, so Windows keeps no background policy for it.");

        var option = BackgroundModes.First(o => o.Mode == mode);
        if (SelectedBackgroundMode?.Mode == mode) return new(true, Str.Format("WindowsApps.Advanced.Background.SetFormat", option.Label));

        SelectedBackgroundMode = option;
        return _lastModeChange;
    }

    // ── Terminate / Repair / Reset ────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanRunOperation))]
    private void Terminate() => _ = TerminateNowAsync();

    /// <summary>Stops the app's running processes, as Terminate does, and says how many were stopped.</summary>
    internal Task<AppActionOutcome> TerminateNowAsync()
    {
        if (!TryBegin(out var ops)) return Task.FromResult(AppActionOutcome.Unavailable);

        var task = new TerminateAppTask(ops, Item.App);
        return Run(task, () =>
        {
            var stopped = task.Killed switch
            {
                0 => Str.Format("WindowsApps.Advanced.Terminate.NotRunningFormat", Item.Name),
                1 => Str.Format("WindowsApps.Advanced.Terminate.StoppedOneFormat", task.Killed),
                _ => Str.Format("WindowsApps.Advanced.Terminate.StoppedManyFormat", task.Killed),
            };
            Status = stopped;
            return new AppActionOutcome(true, stopped);
        });
    }

    [RelayCommand(CanExecute = nameof(CanRunOperation))]
    private void Repair() => _ = RepairNowAsync();

    /// <summary>Re-registers the package from its manifest, as Repair does; its data is left alone.</summary>
    internal Task<AppActionOutcome> RepairNowAsync()
    {
        if (!TryBegin(out var ops)) return Task.FromResult(AppActionOutcome.Unavailable);

        var task = new RepairAppTask(ops, Item.App);
        return Run(task, () => Report(
            task.Result,
            Str.Format("WindowsApps.Advanced.Repair.DoneFormat", Item.Name),
            Str.Format("WindowsApps.Advanced.Repair.FailedFormat", Item.Name, task.Result.Error)));
    }

    [RelayCommand(CanExecute = nameof(CanRunOperation))]
    private async Task Reset()
    {
        if (_ops is null || IsBusy) return;

        var confirmed = await _shell.ConfirmAsync(
            Str.Format("WindowsApps.Advanced.Reset.ConfirmTitleFormat", Item.Name),
            Str.Get("WindowsApps.Advanced.Reset.ConfirmMessage"),
            Str.Get("WindowsApps.Advanced.Reset.Label"), Str.Get("WindowsApps.Dialog.Cancel"));
        if (!confirmed) return;

        await ResetNowAsync();
    }

    /// <summary>Deletes the app's saved data and re-registers it, as Reset does once the person has said yes — the dialog's Reset, or the
    /// assistant once they have approved it.</summary>
    internal Task<AppActionOutcome> ResetNowAsync()
    {
        if (!TryBegin(out var ops)) return Task.FromResult(AppActionOutcome.Unavailable);

        var task = new ResetAppTask(ops, Item.App);
        return Run(task, () => Report(
            task.Result,
            Str.Format("WindowsApps.Advanced.Reset.DoneFormat", Item.Name),
            Str.Format("WindowsApps.Advanced.Reset.FailedFormat", Item.Name, task.Result.Error)));
    }

    // ── Move ──────────────────────────────────────────────────────────────────

    private Task LoadVolumesAsync()
    {
        if (_ops is null) return Task.CompletedTask;

        var done = new TaskCompletionSource();
        var task = new LoadAppVolumesTask(_ops);
        _shell.QueueBackgroundTask(task, onComplete: ok =>
        {
            if (ok)
            {
                Volumes.Clear();
                foreach (var volume in task.Result) Volumes.Add(volume);

                // Pre-select the drive the package is on today, so the dropdown reads as "where it is".
                SelectedVolume  = task.Result.FirstOrDefault(CurrentlyHosts) ?? task.Result.FirstOrDefault();
                HasMoveTarget   = task.Result.Count > 1;
                MoveCommand.NotifyCanExecuteChanged();
            }
            done.TrySetResult();
        });
        return done.Task;
    }

    /// <summary>
    /// More than one drive can host packages. False means there is nowhere to move to — the pane says so
    /// rather than offering a dropdown with a single, pointless entry.
    /// </summary>
    [ObservableProperty] private bool _hasMoveTarget;

    private bool CurrentlyHosts(AppVolume volume)
    {
        var path = Item.App.InstallLocation;
        return !string.IsNullOrWhiteSpace(path)
               && !string.IsNullOrWhiteSpace(volume.MountPoint)
               && path.StartsWith(volume.MountPoint, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True once a drive other than the current one is picked — moving in place is a no-op.</summary>
    public bool CanMove => CanRunOperation() && SelectedVolume is { } v && !CurrentlyHosts(v);

    partial void OnSelectedVolumeChanged(AppVolume? value) => MoveCommand.NotifyCanExecuteChanged();

    [RelayCommand(CanExecute = nameof(CanMove))]
    private void Move()
    {
        if (SelectedVolume is not { } target) return;

        _ = MoveToAsync(target);
    }

    /// <summary>Relocates the package to <paramref name="target"/>, as Move does.</summary>
    internal Task<AppActionOutcome> MoveToAsync(AppVolume target)
    {
        if (!TryBegin(out var ops)) return Task.FromResult(AppActionOutcome.Unavailable);

        var task = new MoveAppTask(ops, Item.App, target);
        var drive = target.MountPoint.TrimEnd('\\');
        return Run(task, () => Report(
            task.Result,
            Str.Format("WindowsApps.Advanced.Move.DoneFormat", Item.Name, drive),
            Str.Format("WindowsApps.Advanced.Move.FailedFormat", Item.Name, task.Result.Error)));
    }

    /// <summary>The drive <paramref name="drive"/> names — <c>D</c>, <c>D:</c> or <c>D:\</c> — among those the Move dropdown offers, or null.</summary>
    internal AppVolume? VolumeFor(string drive)
    {
        var letter = drive.Trim().TrimEnd('\\', ':');
        return Volumes.FirstOrDefault(v => string.Equals(v.MountPoint.TrimEnd('\\', ':'), letter, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the package already lives on <paramref name="volume"/>, where moving it is a no-op.</summary>
    internal bool IsOn(AppVolume volume) => CurrentlyHosts(volume);

    /// <summary>Picks <paramref name="volume"/> in the Move dropdown, as choosing it does, and moves the package there.</summary>
    internal Task<AppActionOutcome> MoveToDriveAsync(AppVolume volume)
    {
        SelectedVolume = volume;
        return MoveToAsync(volume);
    }

    // ── Add-ons ───────────────────────────────────────────────────────────────

    [RelayCommand]
    private void RefreshAddOns() => _ = ScanAddOnsAsync();

    /// <summary>Scans for the app's add-ons again, as Refresh does, and completes when they are listed.</summary>
    internal Task ScanAddOnsAsync()
    {
        if (_ops is null) { AddOnsScanned = true; return Task.CompletedTask; }

        var done = new TaskCompletionSource();
        var task = new LoadAddOnsTask(_ops, Item.App);
        _shell.QueueBackgroundTask(task, onComplete: ok =>
        {
            if (ok)
            {
                AddOns.Clear();
                foreach (var addOn in task.Result) AddOns.Add(addOn);
            }
            AddOnsScanned = true;
            done.TrySetResult();
        });
        return done.Task;
    }

    private bool CanRemoveAddOn(AppAddOn? addOn) => addOn is not null && CanRunOperation();

    [RelayCommand(CanExecute = nameof(CanRemoveAddOn))]
    private async Task RemoveAddOn(AppAddOn? addOn)
    {
        if (addOn is null || _ops is null || IsBusy) return;

        var confirmed = await _shell.ConfirmAsync(
            Str.Format("WindowsApps.Advanced.AddOns.ConfirmTitleFormat", addOn.Name),
            Str.Format("WindowsApps.Advanced.AddOns.ConfirmMessageFormat", Item.Name),
            Str.Get("WindowsApps.Advanced.AddOns.Remove"), Str.Get("WindowsApps.Dialog.Cancel"));
        if (!confirmed) return;

        await RemoveAddOnNowAsync(addOn);
    }

    /// <summary>Removes <paramref name="addOn"/> and leaves its app, as Remove does once the person has said yes — the dialog's Remove, or the
    /// assistant once they have approved it.</summary>
    internal Task<AppActionOutcome> RemoveAddOnNowAsync(AppAddOn addOn)
    {
        if (!TryBegin(out var ops)) return Task.FromResult(AppActionOutcome.Unavailable);

        var task = new RemoveAddOnTask(ops, addOn);
        return Run(task, () =>
        {
            var outcome = Report(
                task.Result,
                Str.Format("WindowsApps.Advanced.AddOns.RemovedFormat", addOn.Name),
                Str.Format("WindowsApps.Advanced.AddOns.RemoveFailedFormat", Item.Name, task.Result.Error));
            if (task.Result.Success) AddOns.Remove(addOn);
            return outcome;
        });
    }

    // ── Shared plumbing ───────────────────────────────────────────────────────

    /// <summary>Nothing may run without a Store backend, and never two operations at once.</summary>
    private bool CanRunOperation() => _ops is not null && !IsBusy;

    private bool TryBegin(out IStoreAppOperations ops)
    {
        ops = _ops!;
        if (_ops is null || IsBusy) return false;

        Status = null;
        IsBusy = true;
        return true;
    }

    /// <summary>Queues <paramref name="task"/> and completes with what <paramref name="onDone"/> makes of it when it lands.</summary>
    private Task<AppActionOutcome> Run(IBackgroundTask task, Func<AppActionOutcome> onDone)
    {
        var done = new TaskCompletionSource<AppActionOutcome>();
        _shell.QueueBackgroundTask(task, onComplete: ok =>
        {
            IsBusy = false;
            if (ok)
            {
                done.TrySetResult(onDone());
                return;
            }

            var unfinished = Str.Format("WindowsApps.Advanced.TaskUnfinishedFormat", task.Description);
            _shell.ShowError(unfinished);
            done.TrySetResult(new(false, unfinished));
        });
        return done.Task;
    }

    /// <summary>Shows <paramref name="success"/> under the buttons, or raises <paramref name="failure"/> as an error.</summary>
    private AppActionOutcome Report(AppOperationResult result, string success, string failure)
    {
        if (result.Success)
        {
            Status = success;
            return new(true, success);
        }

        _shell.ShowError(failure);
        return new(false, failure);
    }

    partial void OnIsBusyChanged(bool value)
    {
        TerminateCommand.NotifyCanExecuteChanged();
        RepairCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
        MoveCommand.NotifyCanExecuteChanged();
        RemoveAddOnCommand.NotifyCanExecuteChanged();
    }
}
