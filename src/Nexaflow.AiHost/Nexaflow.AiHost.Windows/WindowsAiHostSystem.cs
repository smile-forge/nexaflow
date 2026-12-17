using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Nexaflow.AiHost.Contracts;

[assembly: SupportedOSPlatform("windows")]

namespace Nexaflow.AiHost.Windows;

/// <summary>
/// What the AI host and its apps need of Windows: named sections of the paging file guarded by a security descriptor
/// (<see cref="SharedSection"/>), the kill-on-close job every host a process starts is bound to (<see cref="HostProcessJob"/>), the
/// service manager's word on the AI host service, and where the machine installed the host.
/// </summary>
public sealed class WindowsAiHostSystem : IAiHostSystem
{
    private const uint ConnectAccess = 0x0001;
    private const uint QueryStatusAccess = 0x0004;
    private const int ProcessInfo = 0;
    private const uint Running = 4;

    /// <summary>Where aihostSetup records the folder it installed the host into.</summary>
    private const string InstallKey = @"SOFTWARE\Smile-forge\AiHost";
    private const string InstallFolderValue = "InstallFolder";
    private const string HostExecutableName = "Nexaflow.AiHost.exe";

    public MemoryManager<byte> CreateSection(string name, int length, string access)
    {
        try { return SharedSection.Create(name, length, access); }
        catch (Win32Exception ex) { throw new IOException(ex.Message, ex); }
    }

    public MemoryManager<byte> OpenSection(string name, int length)
    {
        try { return SharedSection.Open(name, length); }
        catch (Win32Exception ex) { throw new IOException(ex.Message, ex); }
    }

    public bool EndWithThisProcess(Process process) => HostProcessJob.Assign(process.Handle);

    public bool IsServiceInstalled(string serviceName)
    {
        var manager = OpenSCManager(null, null, ConnectAccess);
        if (manager == IntPtr.Zero) return false;
        try
        {
            var service = OpenService(manager, serviceName, QueryStatusAccess);
            if (service == IntPtr.Zero) return false;
            CloseServiceHandle(service);
            return true;
        }
        finally { CloseServiceHandle(manager); }
    }

    public int? RunningServiceProcessId(string serviceName)
    {
        var manager = OpenSCManager(null, null, ConnectAccess);
        if (manager == IntPtr.Zero) return null;
        try
        {
            var service = OpenService(manager, serviceName, QueryStatusAccess);
            if (service == IntPtr.Zero) return null;   // not installed
            try
            {
                if (!QueryServiceStatusEx(service, ProcessInfo, out var status, Marshal.SizeOf<ServiceStatusProcess>(), out _))
                    throw new IOException($"The service manager would not say how {serviceName} is.", new Win32Exception());
                return status.CurrentState == Running && status.ProcessId != 0 ? (int)status.ProcessId : null;
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    public NamedPipeClientStream ServicePipe(string pipeName)
        => new(".", pipeName, PipeAccessRights.ReadWrite, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);

    public int ServerProcessIdOf(NamedPipeClientStream pipe)
        => GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint id)
            ? (int)id
            : throw new IOException("Windows would not say which process answers on the pipe.", new Win32Exception());

    public string? InstalledHostExecutable()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var install = machine.OpenSubKey(InstallKey);
        if (install?.GetValue(InstallFolderValue) is not string folder) return null;
        string executable = Path.Combine(folder, HostExecutableName);
        return File.Exists(executable) ? executable : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(IntPtr service, int infoLevel, out ServiceStatusProcess status, int bufferSize, out int bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}
