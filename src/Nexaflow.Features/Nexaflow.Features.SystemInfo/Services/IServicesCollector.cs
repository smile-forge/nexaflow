using Nexaflow.Features.SystemInfo.Models;

namespace Nexaflow.Features.SystemInfo.Services;

/// <summary>Reads the Windows services the Services page lists (<see cref="ServicesCollector"/>). Synchronous: call off the UI
/// thread.</summary>
public interface IServicesCollector
{
    /// <summary>Every service, in the order the page lists them.</summary>
    IReadOnlyList<ServiceRow> Collect();

    /// <summary>The live status and startup mode of one service, or null if there is no such service.</summary>
    (string Status, string StartMode)? ReadState(string name);
}
