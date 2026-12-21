using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.Model;

/// <summary>How a project's pages say when it was last written.</summary>
public static class ProjectTimes
{
    /// <summary>Local time to the minute, or a dash for a project never written.</summary>
    public static string Shown(DateTime? lastUpdate) =>
        lastUpdate.HasValue ? lastUpdate.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "—";

    /// <summary>When an item was added, last changed and closed, in the user's language; empty for one with no dates kept.</summary>
    public static string DatesOf(BacklogItem item) => string.Join("  ·  ", new[]
    {
        item.Created is null ? null : Str.Format("Projects.Detail.AddedFormat", Shown(item.Created)),
        item.Changed is null || item.Changed == item.Created ? null : Str.Format("Projects.Detail.ChangedFormat", Shown(item.Changed)),
        item.Closed is null ? null : Str.Format("Projects.Detail.ClosedFormat", Shown(item.Closed)),
    }.OfType<string>());
}
