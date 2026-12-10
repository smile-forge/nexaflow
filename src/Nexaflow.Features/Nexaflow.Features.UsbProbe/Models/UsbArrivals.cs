using Nexaflow.IO.Usb.Browsing;
using Nexaflow.IO.Usb.Inventory;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>
/// The devices plugged in while the USB page was open and not looked at since: what the page marks new. A device stops
/// being new once the page goes to it, or to anything inside it; one unplugged is forgotten.
/// </summary>
public sealed class UsbArrivals
{
    readonly HashSet<string> _arrived = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folds a batch of the inventory's changes in: arrivals marked, removals forgotten.</summary>
    public void Take(IReadOnlyList<UsbInventoryChange> changes)
    {
        foreach (var change in changes)
        {
            if (change.Kind == UsbInventoryChangeKind.Arrived) _arrived.Add(change.InstanceId);
            else if (change.Kind == UsbInventoryChangeKind.Removed) _arrived.Remove(change.InstanceId);
        }
    }

    /// <summary>Whether <paramref name="location"/> is a device that arrived and has not been looked at.</summary>
    public bool IsNew(UsbLocation location) =>
        location.Kind == UsbLocationKind.Device && location.Device is { } device && _arrived.Contains(device.InstanceId);

    /// <summary>The page looked at <paramref name="location"/>: true when that took its device's mark away.</summary>
    public bool Seen(UsbLocation location) => location.Device is { } device && _arrived.Remove(device.InstanceId);
}
