using System.Buffers;
using System.Diagnostics;
using System.IO.Pipes;

namespace Nexaflow.AiHost.Contracts;

/// <summary>
/// What the AI host and the apps that use it need of the operating system beyond .NET: the shared sections large blocks of bytes
/// cross in (<see cref="SharedBytes"/>), the tie that ends a started host with the process that started it, and the machine's AI host —
/// where it is installed, and as its service whether it is there, the process it runs in, its pipe, and who answers on that pipe. Windows' is
/// <c>Nexaflow.AiHost.Windows</c>; an app on a system with none has no AI host, and says so.
/// </summary>
public interface IAiHostSystem
{
    /// <summary>A new section <paramref name="name"/> of <paramref name="length"/> bytes, mapped whole, open to the accounts
    /// <paramref name="access"/> grants (on Windows a security descriptor, in SDDL).</summary>
    /// <exception cref="IOException">It could not be made, or a section of that name was already there.</exception>
    MemoryManager<byte> CreateSection(string name, int length, string access);

    /// <summary>Section <paramref name="name"/>, which another process made, mapped for its first <paramref name="length"/> bytes.</summary>
    /// <exception cref="IOException">It is not there, or not open to this account.</exception>
    MemoryManager<byte> OpenSection(string name, int length);

    /// <summary>
    /// Ties <paramref name="process"/>, just started, to this process: it ends when this one does, however this one ends — a crash, a
    /// debugger's stop, a kill — where no managed cleanup runs. False when it could not be tied, and outlives an abnormal end of this one.
    /// </summary>
    bool EndWithThisProcess(Process process);

    /// <summary>Whether service <paramref name="serviceName"/> is installed on this machine, running or not.</summary>
    bool IsServiceInstalled(string serviceName);

    /// <summary>The process service <paramref name="serviceName"/> runs in now; null where it is not installed, or not running.</summary>
    /// <exception cref="IOException">The system could not say.</exception>
    int? RunningServiceProcessId(string serviceName);

    /// <summary>A client of the service's pipe <paramref name="pipeName"/>, not yet connected: it asks to read and write and no more, and
    /// lets the service identify this app's account and do nothing else as it.</summary>
    NamedPipeClientStream ServicePipe(string pipeName);

    /// <summary>The process that opened the pipe <paramref name="pipe"/> is connected to.</summary>
    /// <exception cref="IOException">The system could not say.</exception>
    int ServerProcessIdOf(NamedPipeClientStream pipe);

    /// <summary>The executable of the AI host this machine has installed for every app to start — the one its service runs, where it
    /// has one — or null where none is installed.</summary>
    string? InstalledHostExecutable();
}
