namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// One of a project's files is there, with something in it, but cannot be read as what it should hold, or cannot be written.
/// Reading it fails rather than standing something empty in for it, so nothing saves that over the file.
/// </summary>
public sealed class ProjectFileException(string path, string reason, Exception? cause = null)
    : Exception($"'{path}' cannot be read as a project: {reason}", cause)
{
    /// <summary>The file that cannot be read.</summary>
    public string FilePath { get; } = path;

    /// <summary>What is wrong with it.</summary>
    public string Reason { get; } = reason;
}
