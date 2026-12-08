using Nexaflow.IO.Common;

namespace Nexaflow.Features.Wsl.Models;

/// <summary>
/// What a folder sync copies, read from its rule's patterns (<see cref="Glob"/>, separated by <c>;</c>): a pattern with no <c>/</c> is a
/// name, matched against every part of a path — <c>node_modules</c> leaves out every folder of that name, wherever it is — and one with a
/// <c>/</c> is matched against the whole path from the synced folder (<c>src/**</c>). Excluded wins; with nothing to include, everything is.
/// </summary>
public sealed class SyncFilter
{
    private readonly string[] _include;
    private readonly string[] _exclude;

    public SyncFilter(string include, string exclude)
    {
        _include = Split(include);
        _exclude = Split(exclude);
    }

    /// <summary>The patterns <paramref name="text"/> lists: separated by <c>;</c>, <c>,</c> or a line, blanks dropped.</summary>
    public static string[] Split(string text)
        => text.Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Select(pattern => pattern.Replace('\\', '/'))
               .ToArray();

    /// <summary>Whether <paramref name="relativePath"/> — parts joined by <c>/</c> — is left out, a folder and all under it included.</summary>
    public bool Excludes(string relativePath) => _exclude.Any(pattern => Matches(relativePath, pattern));

    /// <summary>Whether the file at <paramref name="relativePath"/> is copied.</summary>
    public bool Copies(string relativePath)
        => !Excludes(relativePath) && (_include.Length == 0 || _include.Any(pattern => Matches(relativePath, pattern)));

    private static bool Matches(string relativePath, string pattern)
        => pattern.Contains('/')
            ? Glob.IsMatch(relativePath, pattern)
            : relativePath.Split('/').Any(part => Glob.IsMatch(part, pattern));
}
