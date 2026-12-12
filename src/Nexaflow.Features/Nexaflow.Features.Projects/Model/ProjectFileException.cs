namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A project's <c>.project</c> file is there, with something in it, but cannot be read as a project. Reading it fails rather than
/// standing an empty project in for it, so nothing saves that empty project over the file.
/// </summary>
public sealed class ProjectFileException(string path, string reason, Exception? cause = null)
    : Exception($"'{path}' cannot be read as a project: {reason}", cause)
{
    /// <summary>The file that cannot be read.</summary>
    public string FilePath { get; } = path;

    /// <summary>What is wrong with it.</summary>
    public string Reason { get; } = reason;
}
