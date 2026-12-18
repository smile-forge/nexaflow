using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;

using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.Hdf5.FileActions;

/// <summary>
/// Opens an HDF5 file in the viewer. The file map claims <c>.h5</c> / <c>.hdf5</c> / <c>.he5</c> for it; a dataset
/// inside a browsed file opens by its own extension, as an entry of any other container does.
/// </summary>
public sealed class ShowHdf5Action(IShellServices shell) : IFileAction, ICacheable
{
    public static string? StaticExperienceId => "/hdf5";

    public string ExperienceId => "/hdf5";
    public string ExperienceDescription => Str.Get("Hdf5.Action.OpenDescription");

    public string DisplayName => Str.Get("Hdf5.Action.AsHdf5");
    public IconRef Icon       => IconRef.Emoji("🗃");
    public string? Tooltip    => Str.Get("Hdf5.Action.OpenTooltip");

    public bool IsDestructive         => false;
    public bool SupportsMultipleFiles => false;
    public bool RequiresRefresh       => false;
    public bool CanPerformAction      => true;
    public bool OpensViewer           => true;

    /// <summary>The viewer reads through the VFS, so a file inside an archive opens too.</summary>
    public bool RequiresFullyBackedPath => false;

    public Task<bool> PerformActionAsync(string filePath, CancellationToken ct = default) => PageOpening.InTab(shell, ViewerPageFor(filePath));

    /// <inheritdoc/>
    public PageOpening? ViewerPageFor(string filePath) => Hdf5Location.HasHdf5Extension(filePath) ? new PageOpening(Hdf5TabRegistration.StaticPageKind, new() { ["path"] = filePath }) : null;

    public Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
    {
        foreach (var path in filePaths) return PerformActionAsync(path, ct);
        return Task.FromResult(false);
    }
}
