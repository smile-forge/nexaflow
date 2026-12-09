using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Icons;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.FileActions;

/// <summary>
/// Copies files and folders of this PC into the folder of the WSL shell last looked at — "Copy to Ubuntu" in the file browser's actions,
/// on any selection — so a Windows person moves their work into Linux where they already are. Offered while a WSL shell is open, and only
/// on this PC's own places: a distro's files are already there, and the shell's Files panel copies them about.
/// </summary>
public sealed class SendToShellAction(IShellServices shell, ILocationDirectory locations) : IFileAction, IFolderAction, ICacheable
{
    public bool    IsDestructive         => false;
    public bool    SupportsMultipleFiles => true;
    public IconRef Icon                  => IconRef.Emoji("🐧");
    public bool    RequiresRefresh       => false;
    public bool    IsRibbonPinnable      => false;   // where it copies to is whichever shell is open, which a pinned button cannot know

    /// <summary>"Copy to Ubuntu", named after the shell it copies into; the page's own name while none is open.</summary>
    public string DisplayName => Target() is { } target ? Str.Format("Wsl.Action.SendToFormat", target.DistroName) : Str.Get("Wsl.Page.Title");

    public string? Tooltip => Target() is { } target ? Str.Format("Wsl.Action.SendToTipFormat", target.DistroName, target.ShownPath) : null;

    /// <summary>Only while there is a shell to copy into.</summary>
    public bool CanPerformAction => Target() is not null;

    // ── IFileAction ──────────────────────────────────────────────────────────
    // Tied to no file type, so it claims the root experience, as Copy and Zip It do: any selection of files may go.
    public static string? StaticExperienceId => "/";
    public string ExperienceId => "/";
    public string ExperienceDescription => Str.Get("Wsl.Experience.AllFiles");

    // ── IFolderAction ────────────────────────────────────────────────────────
    public bool AppliesToRoot        => false;
    public bool AppliesToDrives      => false;
    public bool AppliesInsideArchive => false;

    /// <summary>A folder of this PC, while a WSL shell is open — never one of a distro's.</summary>
    public bool AppliesToFolder(string folderPath) => !DistroPlaces.Holds(locations, folderPath) && Target() is not null;

    public Task<bool> PerformActionAsync(string path, CancellationToken ct = default) => PerformActionAsync([path], ct);

    public Task<bool> PerformActionAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        var sources = paths.Where(p => !string.IsNullOrWhiteSpace(p) && !DistroPlaces.Holds(locations, p)).ToList();
        if (sources.Count == 0 || Target() is not { } target) return Task.FromResult(false);
        target.CopyIn(sources);
        return Task.FromResult(true);
    }

    /// <summary>The open WSL shell last looked at, which a copy goes into; null while none is open.</summary>
    private WslShellViewModel? Target()
        => shell.GetOpenTabs()
                .Where(page => page.PageKind == WslShellTabRegistration.StaticPageKind)
                .Select(page => page.ViewModel)
                .OfType<WslShellViewModel>()
                .MaxBy(page => page.LastShown);
}
