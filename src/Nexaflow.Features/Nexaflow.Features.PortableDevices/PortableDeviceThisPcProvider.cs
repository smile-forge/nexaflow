using Nexaflow.Features.Common.ThisPc;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;
using Devices = Nexaflow.IO.Common.Hardware.PortableDevices;

namespace Nexaflow.Features.PortableDevices;

/// <summary>Every phone and camera plugged in, in This PC: each portable device's location, as the runtime mounted it, a row with a
/// phone's icon that opens it at its storages.</summary>
public sealed class PortableDeviceThisPcProvider : IThisPcItemProvider
{
    private readonly ILocationDirectory _locations;

    public PortableDeviceThisPcProvider(ILocationDirectory locations)
    {
        _locations = locations;
        _locations.Changed += () => Changed?.Invoke();
    }

    public string ProviderId => "portable-devices";

    /// <summary>After the volumes and the cloud folders, before the other locations: a device on its cable is nearer than a server.</summary>
    public int SortOrder => 30;

    public event Action? Changed;

    public IReadOnlyList<ThisPcItem> GetItems()
        => [.. _locations.Mounted.Where(l => string.Equals(l.Kind, Devices.LocationKind, StringComparison.Ordinal)).Select((device, order) => new ThisPcItem
        {
            Id         = device.Id,
            Label      = device.Label,
            TargetPath = device.Root,
            TypeLabel  = Str.Get("PortableDevices.TypeLabel"),
            Icon       = ThisPcItemIcon.Phone,
            Backing    = ThisPcItemBacking.Virtual,
            SortOrder  = order,
        })];

    /// <summary>A mounted device is there and opens as a folder of its storages, without the device being asked.</summary>
    public Task<ThisPcItemDetail> GetDetailAsync(ThisPcItem item, CancellationToken ct = default)
        => Task.FromResult(new ThisPcItemDetail
        {
            Available   = _locations.Mounted.Any(m => string.Equals(m.Id, item.Id, StringComparison.OrdinalIgnoreCase)),
            HasChildren = true,
        });
}
