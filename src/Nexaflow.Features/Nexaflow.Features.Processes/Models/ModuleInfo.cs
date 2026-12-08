namespace Nexaflow.Features.Processes.Models;

/// <summary>One loaded module (DLL / the EXE), for the details view's Modules section.</summary>
public sealed record ModuleInfo
{
    public required string Name { get; init; }
    public string Path { get; init; } = "";
    public string Version { get; init; } = "";
    public string Company { get; init; } = "";
    public long Size { get; init; }

    /// <summary>The size as the list shows it — <c>1.2 MB</c>.</summary>
    public string SizeText => ProcessWords.Bytes(Size);

    /// <summary>
    /// Modules ordered by <paramref name="column"/> — <see cref="Name"/>, <see cref="Version"/>, <see cref="Size"/> or
    /// <see cref="Path"/> — words case-blind, the path breaking ties so two copies of one DLL keep their places.
    /// </summary>
    public static Comparison<ModuleInfo> Ordering(string column, bool ascending) => (a, b) =>
    {
        var c = column switch
        {
            nameof(Size)    => a.Size.CompareTo(b.Size),
            nameof(Version) => string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase),
            nameof(Path)    => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase),
            _               => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
        };
        if (c == 0) c = string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
        return ascending ? c : -c;
    };
}
