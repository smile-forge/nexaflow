namespace Nexaflow.Features.Web.Model;

/// <summary>Where a download stands.</summary>
public enum WebDownloadState
{
    Running,
    Done,
    Failed,
    Cancelled,
}

/// <summary>
/// A download a page has begun, held by the browser until it is told where the file goes (<see cref="SaveTo"/>) or that it is not
/// wanted (<see cref="Decline"/>) — so the browser's own download window never opens.
/// </summary>
public interface IWebDownloadRequest
{
    /// <summary>Where the file comes from.</summary>
    Uri Source { get; }

    /// <summary>The file's name as the site gives it.</summary>
    string SuggestedName { get; }

    /// <summary>How large the file is, where the site says.</summary>
    long? TotalBytes { get; }

    /// <summary>Lets the download start, saving to <paramref name="path"/>; what comes of it is the transfer returned.</summary>
    IWebDownloadTransfer SaveTo(string path);

    /// <summary>The download is not wanted: the browser drops it.</summary>
    void Decline();
}

/// <summary>A download under way: how much has come, and how it ended.</summary>
public interface IWebDownloadTransfer
{
    long Received { get; }

    long? Total { get; }

    WebDownloadState State { get; }

    /// <summary>Raised on the UI thread as more arrives and as the download ends.</summary>
    event Action? Changed;

    void Cancel();
}
