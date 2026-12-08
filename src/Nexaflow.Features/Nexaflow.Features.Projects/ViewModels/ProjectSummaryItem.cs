using Nexaflow.Features.Projects.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>One row of the project list, and what the summary pane shows of it: the <see cref="ProjectSummary"/> with
/// its backlog count and its last-modified time put in the user's words.</summary>
public sealed class ProjectSummaryItem(ProjectSummary summary)
{
    /// <summary>The project as its bucket's listing read it.</summary>
    public ProjectSummary Summary { get; } = summary;

    public string FolderName         => Summary.FolderName;
    public string FolderPath         => Summary.FolderPath;
    public string DisplayName        => Summary.DisplayName;
    public string DescriptionPreview => Summary.DescriptionPreview;
    public string DetailMarkdown     => Summary.DetailMarkdown;

    /// <summary>The backlog count under the row's name: "No backlog items", or how many.</summary>
    public string CountsText => Summary.BacklogCount == 0
        ? Str.Get("Projects.Backlog.None")
        : Str.Format("Projects.List.BacklogCountFormat", Summary.BacklogCount);

    /// <summary>When the project was last written, as the summary pane shows it.</summary>
    public string LastModified => ProjectTimes.Shown(Summary.LastUpdate);
}
