using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;

namespace Nexaflow.Session.FileSystems;

/// <summary>
/// Restates a crumb standing for a place in the runtime's file system as the provider owning the place says it reads — a
/// drive's path, a distro's <c>wsl://</c> address, a phone's storage — ahead of every other display filter. Every other kind
/// of crumb is left to the filters the features publish.
/// </summary>
public sealed class FileSystemPlaceDisplay(IFileSystems fileSystems) : IBreadcrumbDisplayFilter
{
    /// <summary>First, so a feature's filter can still restate what it knows better.</summary>
    public int Order => int.MinValue;

    public void Apply(BreadcrumbSegment crumb, BreadcrumbDisplay display)
    {
        if (crumb.Content is PlaceContent place) fileSystems.ProviderFor(place.Path).DescribePlace(place, display);
    }
}
