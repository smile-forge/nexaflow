namespace Nexaflow.Icons;

/// <summary>
/// Where a cloud file's sync provider is asked for its word on the file: answered at once when it has been read before, otherwise
/// handed back later on the asking thread. A request never waits on the provider.
/// </summary>
public interface IShellCloudStatuses
{
    /// <summary>
    /// The provider's word on <paramref name="query"/> if it is in hand; otherwise it is read and handed to <paramref name="arrived"/>
    /// on <paramref name="thread"/>, unless the returned ticket is disposed first. A provider with nothing to say answers no one.
    /// </summary>
    CloudStatusLookup Request(CloudStatusQuery query, IAnswerThread thread, Action<CloudFileStatus> arrived);
}
