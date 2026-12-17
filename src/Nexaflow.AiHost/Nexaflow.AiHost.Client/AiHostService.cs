using Nexaflow.AiHost.Contracts;

namespace Nexaflow.AiHost.Client;

/// <summary>
/// The AI host a machine runs as a service, for every app on it: whether it is installed, where its pipe is, and which process — as the
/// system's service manager says — runs it now. Where it is installed an app uses it and nothing else, and talks only to that process
/// on that pipe: something else that took the pipe's name is never spoken to.
/// </summary>
public interface IAiHostService
{
    /// <summary>The name of the pipe the service opens for its clients.</summary>
    string PipeName { get; }

    /// <summary>Whether the service is installed on this machine, running or not.</summary>
    bool IsInstalled();

    /// <summary>The process running the service now; null where it is not installed, or not running.</summary>
    int? RunningProcessId();
}

/// <summary>The AI host service as it is installed, <paramref name="serviceName"/> on <paramref name="pipeName"/>, asked of the system's
/// service manager through <paramref name="system"/>.</summary>
public sealed class AiHostService(IAiHostSystem system, string serviceName, string pipeName) : IAiHostService
{
    /// <summary>This machine's own — <see cref="AiHostProtocol.ServiceName"/>, on <see cref="AiHostProtocol.ServicePipeName"/> — as
    /// <paramref name="system"/> reaches it.</summary>
    public static AiHostService OnThisMachine(IAiHostSystem system) => new(system, AiHostProtocol.ServiceName, AiHostProtocol.ServicePipeName);

    public string PipeName => pipeName;

    public bool IsInstalled() => system.IsServiceInstalled(serviceName);

    public int? RunningProcessId() => system.RunningServiceProcessId(serviceName);
}
