using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsApps.Models;

using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsApps.Services;

/// <summary>
/// Scans installed apps off the UI thread (shown in the shell's background-activity area). The result
/// is read from <see cref="Result"/> in the <c>QueueBackgroundTask</c> completion callback.
/// </summary>
public sealed class LoadInstalledAppsTask(InstalledAppsService service) : IBackgroundTask
{
    public string Description => Str.Get("WindowsApps.Task.Scan");

    public IReadOnlyList<InstalledApp> Result { get; private set; } = [];

    public async Task RunAsync(CancellationToken ct) => Result = await service.LoadAsync(ct);
}

/// <summary>Uninstalls one app off the UI thread. <see cref="Result"/> carries success + any error text.</summary>
public sealed class UninstallAppTask(InstalledAppsService service, InstalledApp app) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.UninstallFormat", app.Name);

    public AppOperationResult Result { get; private set; } = AppOperationResult.Ok;

    public async Task RunAsync(CancellationToken ct) => Result = await service.UninstallAsync(app, ct);
}

/// <summary>
/// Reopens the program's installer in maintenance mode ("Modify"). The vendor's UI is interactive, so
/// this task stays alive for as long as the user is in it.
/// </summary>
public sealed class ModifyAppTask(InstalledAppsService service, InstalledApp app) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.ModifyFormat", app.Name);

    public AppOperationResult Result { get; private set; } = AppOperationResult.Ok;

    public async Task RunAsync(CancellationToken ct) => Result = await service.ModifyAsync(app, ct);
}

/// <summary>Removes a stale/orphaned list record off the UI thread. <see cref="Succeeded"/> reports the outcome.</summary>
public sealed class DeleteAppRecordTask(InstalledAppsService service, InstalledApp app) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.RemoveRecordFormat", app.Name);

    public bool Succeeded { get; private set; }

    public async Task RunAsync(CancellationToken ct) => Succeeded = await service.DeleteRecordAsync(app, ct);
}

/// <summary>
/// Second load pass: measures the on-disk size of apps that didn't report one (the slow part, kept off the initial discovery).
/// What it measured lands in <see cref="Measured"/>, keyed by the very app it was handed, for the page to apply to its rows
/// on the UI thread in the completion callback.
/// </summary>
public sealed class FillAppSizesTask(IReadOnlyList<InstalledApp> apps) : IBackgroundTask
{
    public string Description => Str.Get("WindowsApps.Task.MeasureSizes");

    public Dictionary<InstalledApp, long> Measured { get; } = new(ReferenceEqualityComparer.Instance);

    public Task RunAsync(CancellationToken ct) => Task.Run(() =>
    {
        foreach (var app in apps)
        {
            ct.ThrowIfCancellationRequested();
            if (app.SizeBytes is not null) continue;
            var loc = app.InstallLocation;
            if (string.IsNullOrWhiteSpace(loc)) continue;
            if (FolderSize.Measure(loc, ct) is { } size) Measured[app] = size;
        }
    }, ct);
}

// ── Advanced options (Store apps) ─────────────────────────────────────────────

/// <summary>Lists the drives a package could be moved to, for the Move dropdown.</summary>
public sealed class LoadAppVolumesTask(IStoreAppOperations ops) : IBackgroundTask
{
    public string Description => Str.Get("WindowsApps.Task.FindDrives");

    public IReadOnlyList<AppVolume> Result { get; private set; } = [];

    public async Task RunAsync(CancellationToken ct) => Result = await ops.GetVolumesAsync(ct);
}

/// <summary>Relocates a package's files to another drive.</summary>
public sealed class MoveAppTask(IStoreAppOperations ops, InstalledApp app, AppVolume target)
    : IBackgroundTask
{
    public string Description =>
        Str.Format("WindowsApps.Task.MoveFormat", app.Name, target.MountPoint.TrimEnd('\\'));

    public AppOperationResult Result { get; private set; } = AppOperationResult.Ok;

    public async Task RunAsync(CancellationToken ct) => Result = await ops.MoveAsync(app, target, ct);
}

/// <summary>Re-registers a package from its manifest, leaving its data alone ("Repair").</summary>
public sealed class RepairAppTask(IStoreAppOperations ops, InstalledApp app) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.RepairFormat", app.Name);

    public AppOperationResult Result { get; private set; } = AppOperationResult.Ok;

    public async Task RunAsync(CancellationToken ct) => Result = await ops.RepairAsync(app, ct);
}

/// <summary>Stops a package, deletes its saved data, then re-registers it ("Reset").</summary>
public sealed class ResetAppTask(IStoreAppOperations ops, InstalledApp app) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.ResetFormat", app.Name);

    public AppOperationResult Result { get; private set; } = AppOperationResult.Ok;

    public async Task RunAsync(CancellationToken ct) => Result = await ops.ResetAsync(app, ct);
}

/// <summary>Kills a package's running processes. <see cref="Killed"/> is how many were stopped.</summary>
public sealed class TerminateAppTask(IStoreAppOperations ops, InstalledApp app) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.TerminateFormat", app.Name);

    public int Killed { get; private set; }

    public async Task RunAsync(CancellationToken ct) => Killed = await ops.TerminateAsync(app, ct);
}

/// <summary>Finds the optional packages installed against an app — its add-ons / downloadable content.</summary>
public sealed class LoadAddOnsTask(IStoreAppOperations ops, InstalledApp app) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.FindAddOnsFormat", app.Name);

    public IReadOnlyList<AppAddOn> Result { get; private set; } = [];

    public async Task RunAsync(CancellationToken ct) => Result = await ops.GetAddOnsAsync(app, ct);
}

/// <summary>Removes one add-on, leaving the app it extends installed.</summary>
public sealed class RemoveAddOnTask(IStoreAppOperations ops, AppAddOn addOn) : IBackgroundTask
{
    public string Description => Str.Format("WindowsApps.Task.RemoveAddOnFormat", addOn.Name);

    public AppOperationResult Result { get; private set; } = AppOperationResult.Ok;

    public async Task RunAsync(CancellationToken ct) => Result = await ops.RemoveAddOnAsync(addOn, ct);
}
