using Nexaflow.IO.Usb.Browsing;
using Nexaflow.IO.Usb.Inventory;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>
/// Which device a device page is following. It looks for what the page was opened at — a port path, anything inside it, a
/// name or VID:PID — and then locks onto the instance id it found, so the device can be unplugged and plugged back in, into
/// the same port or another, and still be the page's.
/// </summary>
public sealed class UsbDeviceTrack(string target)
{
    string? _offeredFor;

    /// <summary>What the page was opened at, or the device's port path once found.</summary>
    public string Target { get; private set; } = UsbLocationPath.Normalize(target);

    /// <summary>The device locked onto; null until one is found.</summary>
    public string? InstanceId { get; private set; }

    /// <summary>The device as <paramref name="snapshot"/> has it; null when it is not plugged in.</summary>
    public UsbDeviceNode? Locate(UsbInventorySnapshot snapshot, UsbBrowser browser)
    {
        if (InstanceId is not null) return snapshot.Find(InstanceId);
        var location = browser.Resolve(Target) ?? browser.Find(Target).FirstOrDefault();
        return location?.Device;
    }

    /// <summary>The device was found where it now is: the page follows it from here on.</summary>
    public void Found(UsbDeviceNode device)
    {
        InstanceId = device.InstanceId;
        Target = device.Location.PortPath;
    }

    /// <summary>The page is re-pointed at another device: nothing found so far counts.</summary>
    public void Retarget(string target)
    {
        Target = UsbLocationPath.Normalize(target);
        InstanceId = null;
        _offeredFor = null;
    }

    /// <summary>The device went: when it returns, its tools are offered afresh.</summary>
    public void Lost() => _offeredFor = null;

    /// <summary>
    /// Whether the device's tools are to be offered again — true the first time, and after anything they depend on changed —
    /// noting that they are.
    /// </summary>
    public bool OfferDue(UsbDeviceNode device)
    {
        var signature = Signature(device);
        if (signature == _offeredFor) return false;
        _offeredFor = signature;
        return true;
    }

    /// <summary>What the tools depend on: the functions, their drivers and what Windows made of them. A change here is a reason
    /// to offer the device to the providers again; a renamed string is not.</summary>
    static string Signature(UsbDeviceNode device) => $"{device.Driver.ProblemCode}#" + string.Join("|", device.Functions.Select(f =>
        $"{f.InstanceId};{f.Driver.Service};{f.Driver.ProblemCode};{f.Mode};{f.ComPort};{string.Join(",", f.Children.Select(c => c.InstanceId))}"));
}
