using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Icons;
using Nexaflow.IO.Usb.Diagnostics;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Storage;
using Nexaflow.IO.Usb.Tools;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.UsbProbe.StorageTools;

/// <summary>A volume the storage stack mounted for the device: the folder it is browsed at, and what it says of itself.</summary>
/// <param name="Root">Its first mount point — <c>E:\</c> — or the volume name where it has none.</param>
/// <param name="Name">"E: Backups" — the drive and the label, as a person names a volume.</param>
/// <param name="Facts">Its file system, room and whether it is read-only, as one line.</param>
/// <param name="UsedFraction">How full it is, 0 to 1; 0 when <paramref name="HasRoom"/> is false.</param>
/// <param name="HasRoom">Whether the volume said how big it is and how much is free.</param>
public sealed record UsbStorageVolume(string Root, string Name, string Facts, double UsedFraction = 0, bool HasRoom = false);

/// <summary>
/// H1, mass storage: the device's mounted volumes, each with its file system and room, each opened in a file browser tab — where
/// its files are browsed, copied, renamed and deleted as any disk's are, a copy onto it read back and checked because it is
/// removable.
/// </summary>
public sealed partial class UsbStorageTool : ObservableObject, IUsbTool, IUsbToolDebugDetails, IUsbToolShownFolders
{
    readonly UsbFunctionNode _function;
    readonly IUsbStorageLocator _locator;
    readonly IUsbToolHost _host;
    bool _read;

    public UsbStorageTool(UsbFunctionNode function, IUsbStorageLocator locator, IUsbToolHost host)
    {
        _function = function;
        _locator = locator;
        _host = host;
        _status = Str.Get("StorageTools.Status.NotRead");
    }

    public string ToolId => "usb.storage";
    public string Key => $"{ToolId}:{_function.InstanceId}";
    public string Title => Str.Get("StorageTools.Title");
    public IconRef Icon => IconRef.Fluent("usb_stick");
    public string Description => Str.Get("StorageTools.Description");
    public string? FunctionInstanceId => _function.InstanceId;
    public UsbToolSize Size => UsbToolSize.Wide;
    public bool IsBusy => false;

    /// <summary>The device's volumes, as last read.</summary>
    public ObservableCollection<UsbStorageVolume> Volumes { get; } = [];

    /// <summary>Why there is no volume: no disk yet, a disk with nothing Windows mounts, or what failed.</summary>
    [ObservableProperty] private string? _note;

    [ObservableProperty] private string _status;

    /// <summary>The volumes listed, each a folder on this PC shown whole.</summary>
    public IReadOnlyList<string> ShownFolders => [.. Volumes.Select(v => v.Root)];

    public async Task ActivateAsync(CancellationToken ct)
    {
        _read = true;
        await ReadVolumesAsync(ct);
    }

    /// <summary>Nothing here is live.</summary>
    public void Deactivate() { }

    /// <summary>The volumes the storage stack has mounted for this function, read afresh.</summary>
    [RelayCommand]
    async Task ReadVolumesAsync(CancellationToken ct)
    {
        var disks = await Task.Run(() => _locator.DisksOf(_function), ct);
        var volumes = disks.SelectMany(d => d.Volumes).ToList();
        var errors = disks.Where(d => d.Error is not null).Select(d => d.Error!).ToList();
        string? note = volumes.Count > 0 ? null
            : errors.Count > 0 ? string.Join(" ", errors)
            : disks.Count > 0 ? Str.Get("StorageTools.Note.NoVolume") : Str.Get("StorageTools.Note.NoDisk");

        await _host.RunOnUiAsync(() =>
        {
            Volumes.Clear();
            foreach (var volume in volumes) Volumes.Add(new UsbStorageVolume(volume.Root, volume.DisplayName, FactsOf(volume), UsedOf(volume), volume.Capacity is > 0 && volume.Free is not null));
            Note = note;
            Status = Volumes.FirstOrDefault() is { } first ? $"{first.Name} · {first.Facts}" : note ?? "";
        });
    }

    static string FactsOf(UsbVolume volume)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(volume.FileSystem)) parts.Add(volume.FileSystem);
        if (volume.Capacity is { } total && volume.Free is { } free)
            parts.Add(Str.Format("StorageTools.Volume.Space", SizeFormatter.FormatBytes(free), SizeFormatter.FormatBytes(total)));
        if (volume.IsReadOnly) parts.Add(Str.Get("StorageTools.Volume.ReadOnly"));
        return string.Join(" · ", parts);
    }

    /// <summary>How full the volume is, 0 to 1; 0 when it did not say.</summary>
    static double UsedOf(UsbVolume volume) =>
        volume.Capacity is { } total and > 0 && volume.Free is { } free ? Math.Clamp(1 - (double)free / total, 0, 1) : 0;

    /// <summary>Opens a volume in a file browser tab.</summary>
    [RelayCommand]
    void OpenVolume(UsbStorageVolume volume) => _host.OpenPath(volume.Root);

    // ── The agent ──────────────────────────────────────────────────────────────────────────────────────────

    public string Describe() => !_read ? "Not read yet: open the tile or run list_volumes."
        : Volumes.Count == 0 ? Note ?? ""
        : "The device's volumes, which every file tool reads, copies and changes at the paths given:\n"
          + string.Join("\n", Volumes.Select(v => $"{v.Root} — {v.Name} · {v.Facts}"));

    public IReadOnlyList<UsbToolOperation> Operations =>
    [
        new("list_volumes", "Reads the device's volumes again: drive letters, labels, file systems, free space.", false, [],
            async (_, ct) => { await ActivateAsync(ct); return Describe(); }),
    ];

    /// <summary>The disks the storage stack made of the function and what was mounted on them — labels hashed, and of
    /// folder mount points only how many, since their paths are the user's.</summary>
    public async Task<JsonObject> DebugDetailsAsync(UsbDebugMask mask, CancellationToken ct)
    {
        var disks = await Task.Run(() => _locator.DisksOf(_function), ct);
        return new JsonObject
        {
            ["disks"] = new JsonArray([.. disks.Select(d => (JsonNode)new JsonObject
            {
                ["instanceId"] = mask.Text(d.InstanceId),
                ["name"] = mask.Text(d.Name),
                ["diskNumber"] = d.DiskNumber,
                ["size"] = d.Size,
                ["error"] = d.Error,
                ["volumes"] = new JsonArray([.. d.Volumes.Select(v => (JsonNode)new JsonObject
                {
                    ["driveRoots"] = new JsonArray([.. v.MountPoints.Where(p => p.Length <= 3).Select(p => (JsonNode)p)]),
                    ["folderMounts"] = v.MountPoints.Count(p => p.Length > 3),
                    ["label"] = UsbDebugMask.Name(v.Label),
                    ["fileSystem"] = v.FileSystem,
                    ["capacity"] = v.Capacity,
                    ["free"] = v.Free,
                    ["readOnly"] = v.IsReadOnly,
                    ["error"] = v.Error,
                })]),
            })]),
        };
    }

    public void Dispose() { }
}
