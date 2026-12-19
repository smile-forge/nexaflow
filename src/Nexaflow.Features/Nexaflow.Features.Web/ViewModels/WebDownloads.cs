using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Shell;
using Nexaflow.Localization;

namespace Nexaflow.Features.Web.ViewModels;

/// <summary>
/// A workspace's downloads, from every one of its Web tabs, the latest first — what the Downloads button on a Web tab's toolbar lists.
/// A file goes straight to the workspace's download folder (<see cref="WebConfig.DownloadFolderPath"/>, Windows' Downloads unless
/// another is set) under a name free there, or where the person says when the workspace asks each time; a notification says when
/// one has come, or failed.
/// </summary>
[FeatureService]
[LocalDiskOnly("a download's name is made free in its folder - the workspace's download folder on this PC, or Windows' Downloads")]
public sealed partial class WebDownloads : ObservableObject
{
    private readonly WebConfig _config;
    private readonly IShellServices _shell;
    private readonly Func<string> _downloadsFolder;

    public WebDownloads(WebConfig config, IShellServices shell)
        : this(config, shell, static () => NativeBinding.KnownFolders.PathOf(KnownFolderKind.Downloads)) { }

    internal WebDownloads(WebConfig config, IShellServices shell, Func<string> downloadsFolder)
    {
        _config          = config;
        _shell           = shell;
        _downloadsFolder = downloadsFolder;
    }

    /// <summary>The workspace's downloads since it opened, the latest first.</summary>
    public ObservableCollection<WebDownload> Items { get; } = [];

    /// <summary>Whether there is a download to list.</summary>
    public bool HasAny => Items.Count > 0;

    /// <summary>Whether a download is still coming in.</summary>
    public bool AnyRunning => Items.Any(download => download.IsRunning);

    /// <summary>Where a download goes when the workspace does not ask.</summary>
    public string Folder => _config.DownloadFolderPath(_downloadsFolder);

    /// <summary>
    /// Takes <paramref name="request"/>: saved under a free name in <see cref="Folder"/> — or where the person picks, when the workspace
    /// asks each time, declined if they pick nowhere — and listed.
    /// </summary>
    public async Task StartAsync(IWebDownloadRequest request)
    {
        string? path;
        try
        {
            path = _config.AskWhereToSave
                ? await _shell.PickSaveFileAsync(DownloadFileNames.Safe(request.SuggestedName), initialPath: Folder, bytes: request.TotalBytes ?? 0)
                : FreePath(Folder, request.SuggestedName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            request.Decline();
            _shell.ShowError(Str.Format("Web.Downloads.CannotSave", ex.Message));
            return;
        }

        if (path is null)
        {
            request.Decline();
            return;
        }

        var download = new WebDownload(path, request.Source, request.SaveTo(path), _shell);
        download.Finished += Announce;
        Items.Insert(0, download);
        Refresh();
    }

    /// <summary>The downloads that have ended, taken off the list; their files stay.</summary>
    [RelayCommand]
    private void ClearFinished()
    {
        foreach (var ended in Items.Where(download => !download.IsRunning).ToList()) Items.Remove(ended);
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(HasAny));
        OnPropertyChanged(nameof(AnyRunning));
    }

    private string FreePath(string folder, string suggested)
    {
        Directory.CreateDirectory(folder);
        return DownloadFileNames.Free(folder, suggested, path =>
            File.Exists(path) || Items.Any(download => download.IsRunning && string.Equals(download.Path, path, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A download that has come, or failed, is told of; one the person cancelled is not.</summary>
    private void Announce(WebDownload download)
    {
        if (download.State == WebDownloadState.Done) _shell.ShowNotification(Str.Format("Web.Downloads.Finished", download.FileName));
        else if (download.State == WebDownloadState.Failed) _shell.ShowNotification(Str.Format("Web.Downloads.FailedFormat", download.FileName));
        Refresh();
    }
}
