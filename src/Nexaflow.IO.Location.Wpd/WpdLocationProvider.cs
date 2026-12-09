using System.Runtime.Versioning;

using Nexaflow.IO.Common.Hardware;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.IO.Location.Wpd;

/// <summary>
/// Every phone and camera plugged into this computer as a location, through Windows Portable Devices: found as Windows lists them
/// rather than saved (<see cref="PortableDevices"/>), each the location <see cref="PortableDevices.LocationIdOf"/> names, reached by
/// opening the device itself. Windows reaches none of its files as a path, so a program that needs one is handed a copy.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WpdLocationProvider : ILocationProvider, ILocationDiscovery
{
    private readonly Lock _gate = new();
    private IDisposable? _watch;
    private Action? _changed;

    public string Kind => PortableDevices.LocationKind;

    /// <summary>A device says when anything on it changes. Its names are matched as Windows shows them, whatever their case.</summary>
    public LocationCapabilities Capabilities => LocationCapabilities.Watch;

    /// <summary>Opens the device: nothing to sign in to — a phone asks its owner itself, on its own screen.</summary>
    public async ValueTask<ILocationSession> ConnectAsync(ConnectionProfile profile, ICredentialSource credentials, CancellationToken ct)
        => await WpdSession.OpenAsync(profile.Host, ct).ConfigureAwait(false);

    public ValueTask<IReadOnlyList<ConnectionProfile>> DiscoverAsync(CancellationToken ct)
        => new(Task.Run<IReadOnlyList<ConnectionProfile>>(() => [.. PortableDevices.Interfaces().Select(ConnectionFor)], ct));

    /// <summary>Raised when a device arrives or goes. Windows is watched from the first subscriber on.</summary>
    public event Action? Changed
    {
        add
        {
            lock (_gate)
            {
                _changed += value;
                _watch ??= PortableDevices.Watch(() => Volatile.Read(ref _changed)?.Invoke());
            }
        }
        remove
        {
            lock (_gate) _changed -= value;
        }
    }

    /// <summary>The connection a device is: the location its devnode's id names, labelled with the name Windows gives it and
    /// reached by its interface path.</summary>
    internal static ConnectionProfile ConnectionFor(string interfacePath)
        => new(PortableDevices.LocationIdOf(PortableDevices.InstanceIdOf(interfacePath) ?? interfacePath), PortableDevices.LocationKind,
               PortableDevices.NameOf(interfacePath) ?? "Portable device", interfacePath);
}
