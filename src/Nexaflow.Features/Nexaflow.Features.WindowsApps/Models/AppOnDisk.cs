using System.IO;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.WindowsApps.Models;

/// <summary>
/// What the disk says about one installed app, read once: whether the folder it recorded is there, and whether the uninstaller
/// it registered can still be run. From those two follows whether the entry is a leftover — a Win32 record with neither, which
/// nothing can uninstall and only "Remove from list" clears. A Store package is never one: Windows keeps its own record.
/// </summary>
[LocalDiskOnly("an installed app's folder and uninstaller, on this computer")]
public sealed record AppOnDisk(bool HasLocation, bool UninstallerExists, bool IsLeftover)
{
    public static AppOnDisk Probe(InstalledApp app)
    {
        var hasLocation = !string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation);
        var uninstaller = UninstallerRuns(app.UninstallString);
        return new(hasLocation, uninstaller, app.Source == AppSource.Win32 && !hasLocation && !uninstaller);
    }

    /// <summary>An executable that exists, or msiexec — which removes a Windows Installer product whose files are gone.</summary>
    private static bool UninstallerRuns(string? command)
    {
        var cmd = command?.Trim();
        if (string.IsNullOrEmpty(cmd)) return false;
        if (cmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase)) return true;

        string exe;
        if (cmd.StartsWith('"'))
        {
            var end = cmd.IndexOf('"', 1);
            exe = end > 0 ? cmd[1..end] : cmd.Trim('"');
        }
        else
        {
            var space = cmd.IndexOf(' ');
            exe = space > 0 ? cmd[..space] : cmd;
        }
        return !string.IsNullOrWhiteSpace(exe) && File.Exists(exe);
    }
}
