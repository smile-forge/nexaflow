using System.Runtime.Versioning;

using Nexaflow.IO.Common.Hardware;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// The phones and cameras Windows makes portable devices of (Windows Portable Devices, over MTP or PTP), as the configuration
/// manager lists them: each by its device interface path, the devnode that owns it, and the location it is on the file system.
/// The WPD location backend finds its devices here, and a page that knows a device by its devnode — the USB device page — opens
/// the same location from it, so the two never disagree on a device's location.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PortableDevices
{
    /// <summary>The kind of a portable device's location (<c>ConnectionProfile.Kind</c>).</summary>
    public const string LocationKind = "wpd";

    /// <summary>GUID_DEVINTERFACE_WPD: the interface class every portable device's interface is of.</summary>
    private static readonly Guid InterfaceClass = new("6AC27878-A6FA-4155-BA85-F98F491D4F33");

    /// <summary>Every portable device's interface path: phones and cameras over USB, and the views Windows makes of other things.</summary>
    public static IReadOnlyList<string> Interfaces() => DeviceInterfaces.Of(InterfaceClass);

    /// <summary>The interface paths a devnode owns — an MTP function's, usually one; none for a devnode Windows made no portable
    /// device of.</summary>
    public static IReadOnlyList<string> InterfacesOf(string instanceId) =>
        [.. Interfaces().Where(path => string.Equals(DeviceInterfaces.InstanceIdOf(path), instanceId, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The devnode that owns an interface path, or null when Windows no longer has it.</summary>
    public static string? InstanceIdOf(string interfacePath) => DeviceInterfaces.InstanceIdOf(interfacePath);

    /// <summary>The name Windows shows for the device — "Pixel 8" — or null when it gives none.</summary>
    public static string? NameOf(string interfacePath) => DeviceInterfaces.FriendlyNameOf(interfacePath);

    /// <summary>
    /// The id of the location a devnode's portable device is: <c>wpd-</c> and its instance id, lower-cased, each character that is
    /// not a letter or digit a hyphen — so it stays the same device's while it is plugged in, and opens as <c>::{id}\</c>.
    /// </summary>
    public static string LocationIdOf(string instanceId)
        => LocationKind + "-" + new string([.. instanceId.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]).Trim('-');

    /// <summary>Tells <paramref name="changed"/> each time a portable device arrives or goes, until disposed. It is told on a system
    /// thread and must not block.</summary>
    public static IDisposable Watch(Action changed) => new DeviceInterfaceWatch(InterfaceClass, changed);
}
