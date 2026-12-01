using System.ComponentModel;

namespace Nexaflow.Features.Common;

/// <summary>
/// The models some work runs on, offered as one until they are here (<see cref="IShellServices.OfferModels"/>): what fetching the
/// rest costs, how far their download has come, or why it stopped — for the page that offers the work to say beside it, and to
/// go on with the work once they are <see cref="IsReady"/>. Says what changed on the UI thread. Disposed, it stops listening.
/// </summary>
public interface IModelsOffer : INotifyPropertyChanged, IDisposable
{
    /// <summary>Whether this machine can run them at all.</summary>
    bool CanRun { get; }

    /// <summary>Every one is here.</summary>
    bool IsReady { get; }

    /// <summary>Some can be fetched now: not here, and not coming already.</summary>
    bool CanDownload { get; }

    /// <summary>Some are coming.</summary>
    bool IsDownloading { get; }

    /// <summary>What fetching the rest still costs, in bytes.</summary>
    long MissingBytes { get; }

    /// <summary>How far the rest has come, 0…100.</summary>
    int DownloadPercent { get; }

    /// <summary>Why the last download stopped short, while some are still to fetch; null when none has.</summary>
    string? DownloadFailure { get; }

    /// <summary>Fetches every one not here yet.</summary>
    void Download();

    /// <summary>Raised on the UI thread once every one is here.</summary>
    event EventHandler? Ready;
}
