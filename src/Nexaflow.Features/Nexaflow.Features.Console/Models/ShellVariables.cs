using System.IO;
using System.Text;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;

namespace Nexaflow.Features.Console.Models;

/// <summary>What became of keeping a variable for new shells.</summary>
internal enum StartupKeeping
{
    Kept,

    /// <summary>The shell reads no startup file a variable could be kept in.</summary>
    NoStartupFile,

    /// <summary>The startup file cannot hold it — its value does not fit on one line.</summary>
    CannotKeep,

    /// <summary>The file could not be read or written; the message says why.</summary>
    Failed,
}

/// <summary>
/// A shell's variables, wherever they live: the shell's own host's — a WSL distro's, live or as a new shell starts, kept in its startup
/// file through the file system so the file keeps its permissions — or this computer's for this computer's own shell. Which it is is known
/// once the shell is there (<see cref="Adopt"/>); before that nothing is listed.
/// </summary>
internal sealed class ShellVariables(TerminalShellRoute route)
{
    /// <summary>The shell's environment as its host knows it; null for this computer's own shell.</summary>
    public IShellEnvironment? Host { get; private set; }

    /// <summary>Whether whose variables they are is known yet — once the shell is there.</summary>
    public bool Known { get; private set; }

    /// <summary>The shell is there: its host's environment, or null for this computer's.</summary>
    public void Adopt(IShellEnvironment? host)
    {
        Host  = host;
        Known = true;
    }

    /// <summary>The shell's variables in <paramref name="view"/>, by name; null when they cannot be said (not known yet, or the host
    /// cannot say), so what is listed stands.</summary>
    public async Task<IReadOnlyList<EnvVar>?> ListAsync(ShellEnvironmentView view, CancellationToken ct)
    {
        if (!Known) return null;
        if (Host is not { } host) return Sorted(ThisComputer());

        try
        {
            return await host.ReadAsync(view, ct) is { } variables ? Sorted(variables) : null;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception unread) when (unread is LocationException or IOException)
        {
            System.Diagnostics.Trace.TraceWarning($"The shell's variables could not be read: {unread.Message}");
            return null;
        }
    }

    /// <summary>Whether a variable can be kept for new shells: the host names a startup file the shell reads.</summary>
    public async Task<bool> OffersStartupAsync(CancellationToken ct)
    {
        if (Host is not { } host) return false;
        try { return await host.FindStartupFileAsync(ct) is not null; }
        catch (Exception unknown) when (unknown is OperationCanceledException or LocationException or IOException) { return false; }
    }

    /// <summary>
    /// Keeps <paramref name="name"/>=<paramref name="value"/> for new shells in the shell's startup file, between Nexaflow's own marks so
    /// the user's lines stand as they are, written through the file system the shell's folders are named in.
    /// </summary>
    public async Task<(StartupKeeping Outcome, string? Message)> KeepForNewShellsAsync(string name, string value, CancellationToken ct)
    {
        if (Host is not { } host) return (StartupKeeping.NoStartupFile, null);
        try
        {
            if (await host.FindStartupFileAsync(ct) is not { } named || route.Dialect.ToFolder(named) is not { } file)
                return (StartupKeeping.NoStartupFile, null);

            var text = await route.Files.ExistsAsync(file, ct) ? await route.Files.ReadAllTextAsync(file, null, ct) : string.Empty;
            if (route.Dialect.KeepInStartupFile(text, name, value) is not { } kept) return (StartupKeeping.CannotKeep, null);

            await route.Files.WriteAllTextAsync(file, kept, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);
            return (StartupKeeping.Kept, null);
        }
        catch (OperationCanceledException) { return (StartupKeeping.Failed, null); }
        catch (Exception failed) when (failed is LocationException or IOException or UnauthorizedAccessException)
        {
            return (StartupKeeping.Failed, failed.Message);
        }
    }

    private static IEnumerable<KeyValuePair<string, string>> ThisComputer()
        => Environment.GetEnvironmentVariables()
                      .Cast<System.Collections.DictionaryEntry>()
                      .Select(entry => KeyValuePair.Create(entry.Key?.ToString() ?? string.Empty, entry.Value?.ToString() ?? string.Empty));

    private static IReadOnlyList<EnvVar> Sorted(IEnumerable<KeyValuePair<string, string>> variables)
        => [.. variables.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).ThenBy(v => v.Key, StringComparer.Ordinal)
                        .Select(v => new EnvVar { Name = v.Key, Value = v.Value })];
}
