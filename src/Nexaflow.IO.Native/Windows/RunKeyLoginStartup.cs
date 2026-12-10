using System.Runtime.Versioning;
using Microsoft.Win32;
using Nexaflow.IO.Common.Shell;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// The per-user "start with Windows" entry under <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>: when there, Nexaflow
/// launches at sign-in with <c>--prestart</c>, a windowless daemon, so the first window the user opens appears at once.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RunKeyLoginStartup : ILoginStartup
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName  = "Nexaflow";

    /// <summary>The launch command written to the Run key: the current exe plus <c>--prestart</c>.</summary>
    private static string Command => $"\"{Environment.ProcessPath}\" --prestart";

    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                return key?.GetValue(ValueName) is string;
            }
            catch { return false; }
        }
    }

    public void Set(bool enabled)
    {
        // A portable / isolated-config run (NEXAFLOW_CONFIG_DIR set, e.g. UI tests) must never touch the machine's real per-user
        // login entry.
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NEXAFLOW_CONFIG_DIR")))
            return;

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is null) return;

            if (enabled)
                key.SetValue(ValueName, Command);
            else if (key.GetValue(ValueName) is not null)
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch { /* best effort: a missing or locked Run key must never fail a settings save */ }
    }
}
