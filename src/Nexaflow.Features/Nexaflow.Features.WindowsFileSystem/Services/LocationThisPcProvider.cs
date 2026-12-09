using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// The runtime's locations in This PC that no other feature lists: each mounted location this computer's provider answers for — a
/// server, a share — a row that opens it, and each connection that could not be mounted, a row saying why. A location whose places have
/// a file-system provider of their own — a WSL distro, a phone — is that feature's to list, with what it knows of it.
/// </summary>
public sealed class LocationThisPcProvider : IThisPcItemProvider
{
    private readonly ILocationDirectory _locations;
    private readonly IShellServices _shell;

    public LocationThisPcProvider(ILocationDirectory locations, IShellServices shell)
    {
        _locations = locations;
        _shell     = shell;
        _locations.Changed += () => Changed?.Invoke();
    }

    public string ProviderId => "locations";

    /// <summary>After the volumes, the cloud folders and the places with features of their own.</summary>
    public int SortOrder => 40;

    public event Action? Changed;

    public IReadOnlyList<ThisPcItem> GetItems()
    {
        var items = new List<ThisPcItem>();
        // Grouped by kind, each kind's rows in the order the runtime mounted them.
        foreach (var location in _locations.Mounted.Where(l => IsThisComputers(l.Root)).OrderBy(l => l.Kind, StringComparer.Ordinal))
            items.Add(Row(location.Id, location.Label, location.Root, location.Kind, location.Capabilities, items.Count));
        foreach (var unreachable in _locations.Unreachable)
        {
            var connection = unreachable.Connection;
            items.Add(Row(connection.Id, connection.Label, VirtualMount.RootFor(connection.Id), connection.Kind,
                          LocationCapabilities.None, items.Count));
        }
        return items;
    }

    /// <summary>Whether this computer's provider answers for <paramref name="root"/>, rather than one a feature brings for its kind.</summary>
    private bool IsThisComputers(string root) => _shell.FileSystems.ProviderFor(root).Id == WindowsFileSystemProvider.WindowsId;

    private static ThisPcItem Row(string id, string label, string root, string kind, LocationCapabilities capabilities, int order)
        => new()
        {
            Id         = id,
            Label      = label,
            TargetPath = root,
            TypeLabel  = Str.Format("WindowsFileSystem.Locations.KindFormat", kind.ToUpperInvariant()),
            Icon       = (capabilities & LocationCapabilities.SameMachine) != 0 ? ThisPcItemIcon.Disk : ThisPcItemIcon.Network,
            Backing    = ThisPcItemBacking.Virtual,
            SortOrder  = order,
        };

    /// <summary>A mounted location is there and opens as a folder; one that could not be mounted says why.</summary>
    public Task<ThisPcItemDetail> GetDetailAsync(ThisPcItem item, CancellationToken ct = default)
    {
        var unreachable = _locations.Unreachable.FirstOrDefault(u => string.Equals(u.Connection.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(unreachable is null
            ? new ThisPcItemDetail
            {
                Available   = _locations.Mounted.Any(m => string.Equals(m.Id, item.Id, StringComparison.OrdinalIgnoreCase)),
                HasChildren = true,
            }
            : new ThisPcItemDetail
            {
                Available = false,
                Label     = Str.Format("WindowsFileSystem.Locations.UnreachableFormat", item.Label, unreachable.Reason),
            });
    }
}
