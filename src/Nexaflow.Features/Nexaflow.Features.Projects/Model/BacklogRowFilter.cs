using Nexaflow.Search;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// What a project's backlog board is narrowed to: nothing, a search from the AI bar over each item's title and markdown
/// detail, or the exact items an assistant chose, by id.
/// </summary>
public sealed class BacklogRowFilter
{
    private readonly SearchRequest? _request;
    private readonly IReadOnlySet<Guid>? _ids;

    private BacklogRowFilter(SearchRequest? request, IReadOnlySet<Guid>? ids)
    {
        _request = request;
        _ids     = ids;
    }

    /// <summary>Every item shown.</summary>
    public static BacklogRowFilter None { get; } = new(null, null);

    /// <summary>The items <paramref name="request"/> matches.</summary>
    public static BacklogRowFilter Searched(SearchRequest request) => new(request, null);

    /// <summary>Exactly the items with these ids.</summary>
    public static BacklogRowFilter Pinned(IEnumerable<Guid> ids) => new(null, ids.ToHashSet());

    /// <summary>False only for <see cref="None"/>: the board may be showing fewer items than the backlog holds.</summary>
    public bool NarrowsAnything => _request is not null || _ids is not null;

    public bool Matches(Guid id, string title, string description)
    {
        if (_ids is not null) return _ids.Contains(id);
        return _request is null || Matches(_request, title, description);
    }

    /// <summary>Whether <paramref name="request"/> finds an item: by its title or its detail.</summary>
    public static bool Matches(SearchRequest request, string title, string description) =>
        request.Matches(title) || request.Matches(description);
}
