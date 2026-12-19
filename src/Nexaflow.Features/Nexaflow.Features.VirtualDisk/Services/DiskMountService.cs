using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.VirtualDisk.Services;

/// <summary>
/// The single place mount policy lives, so the "Mount" file action and the inspector's action bar behave
/// identically. Chooses the in-process path (ISO — no admin) or the elevated privilege-bridge path
/// (VHD/VHDX), runs the work off the UI thread, and reports the outcome through the shell. Awaited from a UI
/// command, so the shell notifications resume on the UI thread.
/// </summary>
public static class DiskMountService
{
    /// <summary>Mounts <paramref name="imagePath"/>, notifying the assigned drive letter or the failure.
    /// Stays quiet when the user declines the UAC prompt. Says how it came out.</summary>
    public static async Task<DiskMountOutcome> MountAsync(IShellServices shell, string imagePath, CancellationToken ct = default)
    {
        var name = Path.GetFileName(imagePath);
        if (MountSupport.RequiresElevation(imagePath))
        {
            var res = await shell.RunElevatedAsync(
                ElevatedRequest.Single(ElevatedOps.DiskMount, (ElevatedArgs.ImagePath, imagePath)), ct);
            if (res.WasDeclined) return new DiskMountOutcome(false, null, null, Declined: true);
            if (!res.Success) { shell.ShowError(Str.Format("VirtualDisk.Mount.MountFailedFormat", name, res.Message)); return new DiskMountOutcome(false, null, res.Message, false); }
            var drive = res.Operations.Count > 0
                ? res.Operations[0].Data.GetValueOrDefault(ElevatedArgs.DriveLetter)
                : null;
            DiskMounter.NoteMounted(drive, imagePath);   // the bridge did the mount; record it for Unmount
            Notify(shell, name, drive);
            return new DiskMountOutcome(true, drive, null, false);
        }
        else
        {
            // DiskMounter.Mount records the mount itself.
            var outcome = await Task.Run(() => new DiskMounter().Mount(imagePath), ct);
            if (!outcome.Success) { shell.ShowError(Str.Format("VirtualDisk.Mount.MountFailedFormat", name, outcome.Error)); return new DiskMountOutcome(false, null, outcome.Error, false); }
            Notify(shell, name, outcome.DriveLetter);
            return new DiskMountOutcome(true, outcome.DriveLetter, null, false);
        }
    }

    /// <summary>Unmounts <paramref name="imagePath"/> (ISO in-process, VHD/VHDX elevated).</summary>
    public static async Task UnmountAsync(IShellServices shell, string imagePath, CancellationToken ct = default)
    {
        var name = Path.GetFileName(imagePath);
        if (MountSupport.RequiresElevation(imagePath))
        {
            var res = await shell.RunElevatedAsync(
                ElevatedRequest.Single(ElevatedOps.DiskUnmount, (ElevatedArgs.ImagePath, imagePath)), ct);
            if (res.WasDeclined) return;
            if (!res.Success) { shell.ShowError(Str.Format("VirtualDisk.Mount.UnmountFailedFormat", name, res.Message)); return; }
        }
        else
        {
            // DiskMounter.Dismount forgets the mount itself.
            var ok = await Task.Run(() => new DiskMounter().Dismount(imagePath), ct);
            if (!ok) { shell.ShowError(Str.Format("VirtualDisk.Mount.UnmountFailedBareFormat", name)); return; }
        }
        DiskMounter.NoteUnmounted(imagePath);   // covers the elevated path (bridge did the dismount)
        shell.ShowNotification(Str.Format("VirtualDisk.Mount.UnmountedFormat", name));
    }

    private static void Notify(IShellServices shell, string name, string? drive) =>
        shell.ShowNotification(drive is null
            ? Str.Format("VirtualDisk.Mount.MountedFormat", name)
            : Str.Format("VirtualDisk.Mount.MountedAsFormat", name, drive));
}

/// <summary>How mounting an image came out: the drive it was given, or why it was not — a person who declined the elevation prompt
/// is not a failure.</summary>
public sealed record DiskMountOutcome(bool Mounted, string? Drive, string? Problem, bool Declined);
