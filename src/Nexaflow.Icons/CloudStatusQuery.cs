namespace Nexaflow.Icons;

/// <summary>What a row asks its sync provider about.</summary>
/// <param name="Listed">What the folder's listing already said of it; a different listing is a different question.</param>
/// <param name="Revision">Moved on by the row's list whenever the shell says the file changed in ways a listing cannot show.</param>
public readonly record struct CloudStatusQuery(string Path, CloudFileState Listed, long Revision);

/// <summary>What a request gives back at once: the provider's word if it was already read, and the ticket while it is being read.</summary>
public readonly record struct CloudStatusLookup(CloudFileStatus? Status, IDisposable? Pending);
