namespace Nexaflow.Features.Projects.Model;

/// <summary>How a project's pages say when it was last written.</summary>
public static class ProjectTimes
{
    /// <summary>Local time to the minute, or a dash for a project never written.</summary>
    public static string Shown(DateTime? lastUpdate) =>
        lastUpdate.HasValue ? lastUpdate.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "—";
}
