using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Wsl.Models;

/// <summary>
/// Where a distro mounts this PC's drives — <c>/mnt/</c> unless its <c>/etc/wsl.conf</c> says otherwise — read once from the distro's own
/// <c>wslpath</c>, so a path of this PC can be named as Linux reaches it (<c>C:\work</c> → <c>/mnt/c/work</c>) without asking again.
/// </summary>
public sealed class WindowsDrives
{
    /// <summary>Where the drives are mounted, ending in <c>/</c>; null until the distro has said, or when it cannot.</summary>
    public string? MountRoot { get; private set; }

    /// <summary>Asks the distro where it mounts the drives. What it cannot say leaves paths of this PC as they are.</summary>
    public async Task LearnAsync(IProgramHost host, string folder, CancellationToken ct)
    {
        try
        {
            var exit = await host.RunProgramAsync(new ProgramRun("wslpath", ["-u", @"C:\"], folder), null, ct);
            var root = exit.Output.Trim();
            // wslpath names C:\ as <root>c/ — or <root>c — whatever the root is.
            if (exit.Succeeded && root.TrimEnd('/') is { Length: > 1 } drive && drive.EndsWith('c'))
                MountRoot = drive[..^1];
        }
        catch (OperationCanceledException) { }
        catch (Exception unread) when (unread is LocationException or ArgumentException) { }
    }

    /// <summary><paramref name="path"/>, a folder or file of this PC on a lettered drive, as the distro reaches it; null for any other path,
    /// or before the distro has said where the drives are.</summary>
    public string? ToLinux(string path)
    {
        if (MountRoot is not { } root || path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/'))
            return null;
        var rest = path[3..].Replace('\\', '/').TrimEnd('/');
        return $"{root}{char.ToLowerInvariant(path[0])}" + (rest.Length > 0 ? "/" + rest : string.Empty);
    }
}
