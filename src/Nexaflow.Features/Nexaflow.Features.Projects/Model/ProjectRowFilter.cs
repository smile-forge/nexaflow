using Nexaflow.Search;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// What the project list is narrowed to: nothing, a search from the AI bar, or the exact projects an assistant chose. A
/// search matches a project's name, its folder name and its description — the description because that is where what a
/// project is about gets written, and "the one about the invoice importer" is how people look for one.
/// </summary>
public sealed class ProjectRowFilter
{
    private readonly SearchRequest? _request;
    private readonly IReadOnlySet<string>? _folders;

    private ProjectRowFilter(SearchRequest? request, IReadOnlySet<string>? folders)
    {
        _request = request;
        _folders = folders;
    }

    /// <summary>Every project shown.</summary>
    public static ProjectRowFilter None { get; } = new(null, null);

    /// <summary>The projects <paramref name="request"/> matches.</summary>
    public static ProjectRowFilter Searched(SearchRequest request) => new(request, null);

    /// <summary>Exactly the projects in <paramref name="folders"/>, ignoring case.</summary>
    public static ProjectRowFilter Pinned(IEnumerable<string> folders) =>
        new(null, folders.ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>False only for <see cref="None"/>.</summary>
    public bool NarrowsAnything => _request is not null || _folders is not null;

    public bool Matches(ProjectSummary project)
    {
        if (_folders is not null) return _folders.Contains(project.FolderName);
        return _request is null || Matches(_request, project);
    }

    /// <summary>Whether <paramref name="request"/> finds <paramref name="project"/>: by name, folder name or description.</summary>
    public static bool Matches(SearchRequest request, ProjectSummary project) =>
        request.Matches(project.DisplayName) || request.Matches(project.FolderName) || request.Matches(project.Description);
}
