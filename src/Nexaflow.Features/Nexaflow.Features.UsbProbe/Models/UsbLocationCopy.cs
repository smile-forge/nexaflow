using Nexaflow.IO.Usb.Browsing;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>What a Copy item on the USB page copies.</summary>
public enum UsbCopyKind
{
    /// <summary>The place's USB path: <c>3-10.2</c>, what the page, the device page and the agent all take.</summary>
    Path,
    /// <summary>A device's Windows instance ID, as Device Manager and <c>pnputil</c> name it.</summary>
    InstanceId,
    /// <summary>A device's vendor and product IDs: <c>046D:C332</c>.</summary>
    Ids,
}

/// <summary>The text each Copy item puts on the clipboard for a place.</summary>
public static class UsbLocationCopy
{
    /// <summary>What <paramref name="kind"/> copies of <paramref name="location"/>; null where the place has none — a bus has no
    /// instance ID, the top no path, and only a device itself (not what it is made of) has IDs.</summary>
    public static string? TextOf(UsbLocation location, UsbCopyKind kind) => kind switch
    {
        UsbCopyKind.Path => location.Path.Length > 0 ? location.Path : null,
        UsbCopyKind.InstanceId => DeviceOf(location)?.InstanceId,
        _ => DeviceOf(location) is { } device ? $"{device.VendorId:X4}:{device.ProductId:X4}" : null,
    };

    /// <summary>The device a place is, when it is one.</summary>
    public static IO.Usb.Inventory.UsbDeviceNode? DeviceOf(UsbLocation location) =>
        location.Kind == UsbLocationKind.Device ? location.Device : null;
}
