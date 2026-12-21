using System.Text.Json;

namespace Nexaflow.Session.Services;

/// <summary>
/// The files a workspace's setup check read the last time it found nothing to ask, each with its size and when it was written,
/// kept beside them in the workspace's folder. While every one is as it was, a launch's check has its answer without loading a
/// provider or opening any of them: whatever changes what the check read — in the app or by hand — writes one of those files.
/// </summary>
internal static class SetupStamp
{
    private const string FileName = "setup-checked.json";

    private sealed record Seen(string Path, long Length, DateTime Written);

    /// <summary>Whether every file the last check that found nothing to ask read is as it was then; false when there was none.</summary>
    public static bool Holds(string workspaceDir)
    {
        try
        {
            var stamp = Path.Combine(workspaceDir, FileName);
            if (!File.Exists(stamp)) return false;
            var seen = JsonSerializer.Deserialize<List<Seen>>(File.ReadAllText(stamp));
            return seen is { Count: > 0 } && seen.All(file => Of(file.Path) == file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;   // the check reads them again, and records them anew
        }
    }

    /// <summary>Records <paramref name="files"/> as a check that found nothing to ask read them — one it could not see is
    /// recorded as missing, so its appearing is a change too.</summary>
    public static void Record(string workspaceDir, IEnumerable<string> files)
    {
        try
        {
            var seen = files.Distinct(StringComparer.OrdinalIgnoreCase).Select(Of).ToList();
            File.WriteAllText(Path.Combine(workspaceDir, FileName), JsonSerializer.Serialize(seen));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not recorded: the next launch's check reads them again.
        }
    }

    private static Seen Of(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new Seen(path, info.Length, info.LastWriteTimeUtc) : new Seen(path, -1, default);
    }
}
