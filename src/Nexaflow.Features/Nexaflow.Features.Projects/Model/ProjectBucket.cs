namespace Nexaflow.Features.Projects.Model;

/// <summary>Which of a workspace's three project folders a project stands in: the active one, the shelf, or the archive.</summary>
public enum ProjectBucket { Projects, Shelf, Archive }

/// <summary>Where each <see cref="ProjectBucket"/>'s projects live, as the workspace's Projects settings say.</summary>
public static class ProjectBuckets
{
    /// <summary>The folder <paramref name="bucket"/>'s projects are read from, and a project put in it is moved to.</summary>
    public static string RootOf(this ProjectsConfig config, ProjectBucket bucket) => bucket switch
    {
        ProjectBucket.Shelf   => config.ShelfDirectory,
        ProjectBucket.Archive => config.ArchiveDirectory,
        _                     => config.ProjectDirectory,
    };

    /// <summary>Whether a project in <paramref name="bucket"/> is active — one that can be archived or shelved, where one
    /// put away can only be reactivated.</summary>
    public static bool IsActive(this ProjectBucket bucket) => bucket == ProjectBucket.Projects;
}
