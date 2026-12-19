using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.Web.ViewModels;

/// <summary>One download in a workspace's list: the file, how far it has come, and what can be done with it.</summary>
public sealed partial class WebDownload : ObservableObject
{
    private readonly IWebDownloadTransfer _transfer;
    private readonly IShellServices _shell;

    public WebDownload(string path, Uri source, IWebDownloadTransfer transfer, IShellServices shell)
    {
        Path      = path;
        FileName  = System.IO.Path.GetFileName(path);
        Source    = source;
        _transfer = transfer;
        _shell    = shell;
        _transfer.Changed += Refresh;
        Refresh();
    }

    /// <summary>Where the file is saved.</summary>
    public string Path { get; }

    public string FileName { get; }

    /// <summary>Where it came from.</summary>
    public Uri Source { get; }

    /// <summary>Raised once, as the download ends — done, failed or cancelled.</summary>
    public event Action<WebDownload>? Finished;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(IsDone))]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(CancelCommand))]
    private WebDownloadState _state = WebDownloadState.Running;

    /// <summary>How much has come, from 0 to 1; 0 while the size is not known.</summary>
    [ObservableProperty] private double _progress;

    /// <summary>Whether the size is known, so the progress can be drawn as a share of it.</summary>
    [ObservableProperty] private bool _sizeKnown;

    /// <summary>A line on how it stands: how much has come, or how it ended.</summary>
    [ObservableProperty] private string _status = string.Empty;

    public bool IsRunning => State == WebDownloadState.Running;
    public bool IsDone    => State == WebDownloadState.Done;

    /// <summary>Opens the file, as Nexaflow opens a file of its kind.</summary>
    [RelayCommand(CanExecute = nameof(IsDone))]
    private void Open() => _shell.HandleObject(Path);

    /// <summary>Opens the folder it was saved in.</summary>
    [RelayCommand]
    private void ShowInFolder()
    {
        if (System.IO.Path.GetDirectoryName(Path) is { Length: > 0 } folder) _shell.HandleObject(folder);
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Cancel() => _transfer.Cancel();

    private void Refresh()
    {
        var was      = State;
        var received = _transfer.Received;
        var total    = _transfer.Total;

        State     = _transfer.State;
        SizeKnown = total is > 0;
        Progress  = total is > 0 and var size ? Math.Clamp((double)received / size, 0, 1) : 0;
        Status    = State switch
        {
            WebDownloadState.Running when total is > 0 => Str.Format("Web.Downloads.Progress", SizeFormatter.FormatBytes(received), SizeFormatter.FormatBytes(total.Value)),
            WebDownloadState.Running   => SizeFormatter.FormatBytes(received),
            WebDownloadState.Done      => SizeFormatter.FormatBytes(received),
            WebDownloadState.Failed    => Str.Get("Web.Downloads.Failed"),
            _                          => Str.Get("Web.Downloads.Cancelled"),
        };

        if (was == WebDownloadState.Running && State != WebDownloadState.Running)
        {
            _transfer.Changed -= Refresh;
            Finished?.Invoke(this);
        }
    }
}
