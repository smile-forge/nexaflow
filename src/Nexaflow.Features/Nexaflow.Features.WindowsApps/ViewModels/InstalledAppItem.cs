using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.WindowsApps.ViewModels;

/// <summary>
/// One row of the installed-apps list: an <see cref="InstalledApp"/> and the words its cells show. The app is replaced, not
/// edited, when the background size pass measures it, so <see cref="SizeText"/> redraws and a sort by size reads the new
/// value. What the disk says about it — its folder, its uninstaller — is read the first time a menu asks, once per scan.
/// </summary>
[LocalDiskOnly("an installed app's folder and uninstaller, on this computer")]
public sealed class InstalledAppItem(InstalledApp app) : ObservableObject
{
    private AppOnDisk? _disk;

    public InstalledApp App { get; private set; } = app;

    public string Name => App.Name;
    public string Publisher => App.Publisher ?? string.Empty;
    public string Version => App.Version ?? string.Empty;

    /// <summary>On-disk size in bytes. Null until known; the second load pass measures the missing ones.</summary>
    public long? SizeBytes => App.SizeBytes;

    public string InstallDateText => InstalledAppText.InstallDate(App);
    public string SizeText => InstalledAppText.Size(App.SizeBytes);
    public string SourceLabel => InstalledAppText.Source(App);

    /// <summary>A Store/MSIX package — gates "Move" and "Advanced options".</summary>
    public bool IsStore => App.IsStore;

    /// <summary>Gates "Modify", as Add/remove programs decides it.</summary>
    public bool CanModify => App.CanModify;

    /// <summary>An install location is recorded and exists — gates "Open Location".</summary>
    public bool HasLocation => Disk.HasLocation;

    /// <summary>A stale Win32 leftover with no folder and no working uninstaller — gates "Remove from list".</summary>
    public bool IsOrphaned => Disk.IsLeftover;

    private AppOnDisk Disk => _disk ??= AppOnDisk.Probe(App);

    /// <summary>Takes the size the background pass measured for an app that reported none.</summary>
    public void TakeMeasuredSize(long bytes)
    {
        App = App with { SizeBytes = bytes };
        OnPropertyChanged(nameof(SizeBytes));
        OnPropertyChanged(nameof(SizeText));
    }
}
