using Nexaflow.AiHost.Contracts;

namespace Nexaflow.AiHost.Client;

/// <summary>
/// Where the AI host is: <c>AiHost\</c> beside whatever runs it, where that carries one — a development build of the app, or a test
/// suite, each copying it there as a helper (<c>HelperFolder="AiHost"</c> on its project reference) — else the host the machine has
/// installed for every app (<see cref="IAiHostSystem.InstalledHostExecutable"/>), which an installed Nexaflow starts rather than
/// carrying a copy of its own.
/// </summary>
public static class AiHostInstall
{
    /// <summary>The host's executable, as the launcher starts it: the copy beside this app, else the machine's, as
    /// <paramref name="system"/> finds it. Where there is neither, the path beside this app, which the failure to start it names.</summary>
    public static string ExecutablePath(IAiHostSystem? system)
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "AiHost", "Nexaflow.AiHost.exe");
        return File.Exists(beside) ? beside : system?.InstalledHostExecutable() ?? beside;
    }
}
