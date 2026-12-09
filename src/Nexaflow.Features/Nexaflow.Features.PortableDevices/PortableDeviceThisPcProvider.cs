using Nexaflow.Features.Common.ThisPc;
using Nexaflow.IO.Common;
using Devices = Nexaflow.IO.Common.Hardware.PortableDevices;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.PortableDevices;

/// <summary>
/// Every phone and camera plugged in, in This PC: each portable device's location, as the runtime mounted it, a row that opens it;
/// one that could not be mounted, a row that says why.
/// </summary>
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

    private static bool IsDevice(string kind) => string.Equals(kind, Devices.LocationKind, StringComparison.Ordinal);

    public IReadOnlyList<ThisPcItem> GetItems()
    {
        var items = new List<ThisPcItem>();
        foreach (var device in _locations.Mounted.Where(l => IsDevice(l.Kind)))
            items.Add(Row(device.Id, device.Label, device.Root, items.Count));
        foreach (var unreachable in _locations.Unreachable.Where(u => IsDevice(u.Connection.Kind)))
            items.Add(Row(unreachable.Connection.Id, unreachable.Connection.Label, VirtualMount.RootFor(unreachable.Connection.Id), items.Count));
        return items;
    }

    private static ThisPcItem Row(string id, string label, string root, int order) => new()
    {
        Id         = id,
        Label      = label,
        TargetPath = root,
        TypeLabel  = Str.Get("PortableDevices.TypeLabel"),
        Icon       = ThisPcItemIcon.Phone,
        Backing    = ThisPcItemBacking.Virtual,
        SortOrder  = order,
    };

    /// <summary>A mounted device is there and opens as a folder of its storages; one that could not be mounted says why.</summary>
    public Task<ThisPcItemDetail> GetDetailAsync(ThisPcItem item, CancellationToken ct = default)
    {
        var unreachable = _locations.Unreachable.FirstOrDefault(u => string.Equals(u.Connection.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(unreachable is null
            ? new ThisPcItemDetail
            {
                Available   = _locations.Mounted.Any(m => string.Equals(m.Id, item.Id, StringComparison.OrdinalIgnoreCase)),
                HasChildren = true,
            }
            : new ThisPcItemDetail
            {
                Available = false,
                Label     = Str.Format("PortableDevices.UnreachableFormat", item.Label, unreachable.Reason),
            });
    }
}
