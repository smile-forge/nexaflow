using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.Viewlets;

/// <summary>
/// The backlog viewlet for a project still in the single <c>.project</c> file of an earlier version. A viewlet's file and folder
/// globs must both match, so one viewlet cannot ask for either; <see cref="BacklogStatusViewlet"/> matches the <c>.nf</c> folder, and
/// upgrading moves the file into it, so a folder has the one or the other.
/// </summary>
public sealed class SingleFileBacklogViewlet(ProjectsConfig config, IShellServices shell) : IFolderViewlet
{
    public string DisplayName     => Str.Get("Projects.Viewlet.Backlog");
    public bool   AppliesToDrives => false;

    public string[]? ContainsFileGlobs => [ProjectStore.SingleFileName];

    public ViewletDisplayMode   DefaultDisplayMode => ViewletDisplayMode.SingleBar;
    public ViewletDisplayMode[] SupportedModes     => [ViewletDisplayMode.SingleBar];

    public object CreateViewModel(string folderPath, IViewletController controller)
        => new ViewModels.BacklogStatusViewletViewModel(config, shell, folderPath);
}
