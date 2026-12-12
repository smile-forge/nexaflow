using Nexaflow.Features.SystemInfo.Models;

namespace Nexaflow.Features.SystemInfo.Services;

/// <summary>Reads the environment variables the Environment Variables page lists (<see cref="EnvVarsCollector"/>). Synchronous:
/// call off the UI thread.</summary>
public interface IEnvVarsCollector
{
    EnvVarsBundle CollectAll();
}
