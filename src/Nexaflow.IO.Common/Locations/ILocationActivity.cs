namespace Nexaflow.IO.Common.Locations;

/// <summary>
/// A backend whose locations run apart from Nexaflow — a WSL distro, which WSL starts and stops — and that can say, without starting
/// one, whether it is running now. A location whose backend lacks it is taken to be running whenever it is there.
/// </summary>
public interface ILocationActivity
{
    /// <summary>Whether <paramref name="connection"/>'s location is running now, or null when the backend cannot tell. Asked off the UI
    /// thread; it must never start the location.</summary>
    ValueTask<bool?> IsRunningAsync(ConnectionProfile connection, CancellationToken ct);
}
