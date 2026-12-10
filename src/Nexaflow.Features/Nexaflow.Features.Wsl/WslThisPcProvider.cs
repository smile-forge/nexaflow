using Nexaflow.Features.Common.ThisPc;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl;

/// <summary>Every WSL distro the runtime has mounted, in This PC: a Linux beside Windows, each row opening the distro at its root.</summary>
public sealed class WslThisPcProvider : IThisPcItemProvider
{
    private readonly ILocationDirectory _locations;

    public WslThisPcProvider(ILocationDirectory locations)
    {
        _locations = locations;
        _locations.Changed += () => Changed?.Invoke();
    }

    public string ProviderId => "wsl-distros";

    /// <summary>After the volumes, the cloud folders and the phones, before the other locations: a Linux on this computer.</summary>
    public int SortOrder => 35;

    public event Action? Changed;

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

    /// <summary>A mounted distro is there and opens as a folder, without the distro being asked.</summary>
    public Task<ThisPcItemDetail> GetDetailAsync(ThisPcItem item, CancellationToken ct = default)
        => Task.FromResult(new ThisPcItemDetail
        {
            Available   = _locations.Mounted.Any(m => string.Equals(m.Id, item.Id, StringComparison.OrdinalIgnoreCase)),
            HasChildren = true,
        });
}
