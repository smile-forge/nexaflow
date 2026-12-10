using Nexaflow.IO.Usb.Inventory;
using Nexaflow.Localization;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>What the inventory's changes are, as the USB page's status line says them: "Webcam plugged in · Mouse unplugged".</summary>
public static class UsbChangeWords
{
    /// <summary>The changes in the user's words; null when none of them is one the page speaks of.</summary>
    public static string? Describe(IReadOnlyList<UsbInventoryChange> changes)
    {
        var parts = new List<string>();
        foreach (var change in changes)
        {
            string name = change.Device?.DisplayName ?? change.InstanceId;
            switch (change.Kind)
            {
                case UsbInventoryChangeKind.Arrived: parts.Add(Str.Format("UsbProbe.Status.Arrived", name)); break;
                case UsbInventoryChangeKind.Removed: parts.Add(Str.Format("UsbProbe.Status.Removed", name)); break;
                case UsbInventoryChangeKind.DriverChanged: parts.Add(Str.Format("UsbProbe.Status.DriverChanged", name)); break;
            }
        }
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }
}
