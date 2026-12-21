using Nexaflow.Features.Common.ThisPc;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl;

/// <summary>Every WSL distro the runtime has mounted, in This PC: a Linux beside Windows, each row opening the distro at its root, and
/// saying whether WSL is running it or why Nexaflow could not reach it.</summary>
public sealed class WslThisPcProvider : IThisPcItemProvider
{
    private readonly ILocationDirectory _locations;

    public WslThisPcProvider(ILocationDirectory locations)
    {
        _locations = locations;
        _locations.Changed += () => Changed?.Invoke();
        _locations.ConditionChanged += id =>
        {
            if (_locations.Mounted.Any(m => m.Kind == DistroPlaces.Kind && string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)))
                DetailChanged?.Invoke(id);
        };
    }

    public string ProviderId => "wsl-distros";

    /// <summary>After the volumes, the cloud folders and the phones, before the other locations: a Linux on this computer.</summary>
    public int SortOrder => 35;

    public event Action? Changed;

    /// <summary>A distro started, stopped or failed to connect: its row is probed again.</summary>
    public event Action<string>? DetailChanged;

    /// <summary>In the order the runtime mounted them — the default distro first.</summary>
    public IReadOnlyList<ThisPcItem> GetItems()
        => [.. _locations.Mounted.Where(l => l.Kind == DistroPlaces.Kind).Select((distro, order) => new ThisPcItem
        {
            Id         = distro.Id,
            Label      = distro.Label,
            TargetPath = distro.Root,
            TypeLabel  = Str.Get("Wsl.ThisPc.TypeLabel"),
            Icon       = ThisPcItemIcon.Linux,
            Backing    = ThisPcItemBacking.Virtual,
            SortOrder  = order,
        })];

    /// <summary>A mounted distro is there and opens as a folder — stopped when WSL is not running it, which opening it starts, and
    /// out of reach, saying why, when Nexaflow's last connect to it failed. A running one says what its root's file system is and how
    /// full, as a volume's row does. Nothing here starts it.</summary>
    public async Task<ThisPcItemDetail> GetDetailAsync(ThisPcItem item, CancellationToken ct = default)
    {
        if (!_locations.Mounted.Any(m => string.Equals(m.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
            return new ThisPcItemDetail { Available = false };

        var condition = await _locations.ConditionAsync(item.Id, ct).ConfigureAwait(false);
        switch (condition.Readiness)
        {
            case LocationReadiness.Failed:
                return new ThisPcItemDetail { Available = false, Note = condition.Reason };
            case LocationReadiness.Stopped:
                return new ThisPcItemDetail { Available = true, HasChildren = true, Stopped = true, Note = Str.Get("Wsl.ThisPc.Stopped") };
        }

        var space = await _locations.SpaceAsync(item.Id, ct).ConfigureAwait(false);
        return new ThisPcItemDetail
        {
            Available   = true,
            HasChildren = true,
            FileSystem  = space?.FileSystem is { Length: > 0 } fileSystem ? fileSystem : null,
            UsedBytes   = space?.UsedBytes ?? 0,
            TotalBytes  = space?.TotalBytes ?? 0,
        };
    }
}
