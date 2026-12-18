using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Nexaflow.IO.Location.Wsl;

/// <summary>
/// The distros WSL is running now, as <c>wsl.exe --list --running --quiet</c> lists them — which starts none. This PC asks for every
/// distro's row at the same moment, so one answer is shared for a second rather than asked of WSL again.
/// </summary>
internal static class WslRunningDistros
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(1);

    /// <summary>How long WSL is given to answer before it is taken to have no answer.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly Lock Gate = new();
    private static Task<IReadOnlyList<string>?>? _last;
    private static long _lastAt;

    /// <summary>The running distros' names, or null when WSL could not say.</summary>
    public static Task<IReadOnlyList<string>?> ListAsync(CancellationToken ct)
    {
        Task<IReadOnlyList<string>?> asking;
        lock (Gate)
        {
            if (_last is null || (_last.IsCompleted && Environment.TickCount64 - _lastAt > FreshFor.TotalMilliseconds))
            {
                _last   = Task.Run(AskAsync);
                _lastAt = Environment.TickCount64;
            }
            asking = _last;
        }
        return asking.WaitAsync(ct);
    }

    /// <summary>The names <c>--quiet</c> printed, one a line — none when nothing is running.</summary>
    internal static IReadOnlyList<string> Parse(string output)
        => [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static async Task<IReadOnlyList<string>?> AskAsync()
    {
        var start = new ProcessStartInfo(WslHelperDeployment.WslExecutable)
        {
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        // wsl.exe writes its own lists in UTF-16 unless asked for UTF-8.
        start.Environment["WSL_UTF8"] = "1";
        foreach (var argument in (string[])["--list", "--running", "--quiet"]) start.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var patience = new CancellationTokenSource(Patience);
            try { await process.WaitForExitAsync(patience.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                return null;
            }
            await errors.ConfigureAwait(false);
            return process.ExitCode == 0 ? Parse(await output.ConfigureAwait(false)) : null;
        }
        catch (Exception failure) when (failure is Win32Exception or IOException)
        {
            return null;
        }
    }
}
