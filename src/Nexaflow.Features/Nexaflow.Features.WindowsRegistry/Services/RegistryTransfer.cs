using System.Diagnostics;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsRegistry.Model;

namespace Nexaflow.Features.WindowsRegistry.Services;

/// <summary>
/// Moves keys to and from <c>.reg</c> files through Windows' own <c>reg.exe</c>, so a file round-trips with regedit's. An
/// export reads, so it runs as the user; an import that reg.exe can't make — commonly a write into a protected hive — is
/// made again through the shell's elevation bridge.
/// </summary>
public sealed class RegistryTransfer(IShellServices shell)
{
    /// <summary>Writes <paramref name="key"/> and its subtree to <paramref name="file"/>; reg.exe's exit code, 0 when it did.</summary>
    public Task<int> ExportAsync(RegistryKeyPath key, string file, CancellationToken ct) =>
        RunRegAsync($"export \"{key.FullPath}\" \"{file}\" /y", ct);

    /// <summary>Merges <paramref name="file"/> into the registry.</summary>
    public async Task<RegistryWriteResult> ImportAsync(string file, CancellationToken ct)
    {
        if (await RunRegAsync($"import \"{file}\"", ct) == 0) return RegistryWriteResult.Done;

        return RegistryWriteResult.From(await shell.RunElevatedAsync(
            ElevatedRequest.Single(ElevatedOps.RegImport, (ElevatedArgs.RegFile, file)), ct));
    }

    private static Task<int> RunRegAsync(string arguments, CancellationToken ct) => Task.Run(() =>
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo("reg.exe", arguments)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardError = true, RedirectStandardOutput = true,
                },
            };
            proc.Start();
            proc.StandardError.ReadToEnd();
            proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch { return -1; }
    }, ct);
}
