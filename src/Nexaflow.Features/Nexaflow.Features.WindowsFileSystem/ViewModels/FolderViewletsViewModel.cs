using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// The folder viewlets of the open folder and how they share the browser's right pane: the ones in a bar mode stacked
/// above the file list, and a full one in its place — unless the reader has asked for the files, when the full one keeps
/// only its bar's toggle. With several full viewlets one is in front and the bar cycles to the next.
/// <para>
/// Rebuilt whenever the folder changes, and again after a change to the folder finishes, since that may change which
/// viewlets apply. Each active viewlet's AI surface is handed on so its context and tools join the browser's.
/// </para>
/// </summary>
public sealed partial class FolderViewletsViewModel : ObservableObject
{
    private readonly FileSystemFeatureRegistry _registry;
    private readonly IVirtualFileSystem _vfs;
    private readonly Action<IReadOnlyList<IViewletAiSurface>> _publishSurfaces;
    private readonly Action _stopFolderReads;

    private readonly List<ViewletHostViewModel> _active = [];
    private bool _fileViewActive;
    private int _fullIndex;

    /// <param name="registry">Finds the viewlets a folder matches.</param>
    /// <param name="vfs">The runtime's file system the folder is browsed through.</param>
    /// <param name="publishSurfaces">Told the AI surfaces of the viewlets now shown.</param>
    /// <param name="stopFolderReads">Lets go of the browser's own reads of the folder before it is changed.</param>
    public FolderViewletsViewModel(FileSystemFeatureRegistry registry, IVirtualFileSystem vfs,
                                   Action<IReadOnlyList<IViewletAiSurface>> publishSurfaces, Action stopFolderReads)
    {
        _registry        = registry;
        _vfs             = vfs;
        _publishSurfaces = publishSurfaces;
        _stopFolderReads = stopFolderReads;
    }

    /// <summary>The viewlets in a bar mode, top to bottom, above the file list.</summary>
    public ObservableCollection<ViewletHostViewModel> Stacked { get; } = [];

    /// <summary>The full viewlet in front of the file list; null while the files are.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsFullViewlet), nameof(ShowsFiles))]
    private ViewletHostViewModel? _inFront;

    public bool ShowsFullViewlet => InFront is not null;

    /// <summary>True while the file list and the action strip are in front.</summary>
    public bool ShowsFiles => InFront is null;

    /// <summary>The viewlets shown for the folder now, whatever their mode.</summary>
    public IReadOnlyList<ViewletHostViewModel> Active => _active;

    /// <summary>Shows the viewlets <paramref name="folderPath"/> matches — none on This PC.</summary>
    public void ShowFor(string folderPath, bool isThisPc)
    {
        foreach (var host in _active) Unhook(host);
        _active.Clear();
        _fileViewActive = false;
        _fullIndex      = 0;

        if (!isThisPc && !string.IsNullOrEmpty(folderPath))
            foreach (var viewlet in FolderViewletRegistry.GetMatchingViewlets(folderPath, _registry))
                _active.Add(Hook(new ViewletHostViewModel(viewlet, folderPath, _vfs, QuiesceAsync)));

        _publishSurfaces([.. _active.Select(h => h.AiSurface).OfType<IViewletAiSurface>()]);
        Arrange();
    }

    /// <summary>Shows the folder's viewlets again when one that has arrived since — its feature loaded after the page — matches it,
    /// and leaves those shown alone otherwise: arrivals only ever add, so the same count is the same viewlets.</summary>
    public void ShowArrivedFor(string folderPath, bool isThisPc)
    {
        if (isThisPc || string.IsNullOrEmpty(folderPath)) return;
        if (FolderViewletRegistry.GetMatchingViewlets(folderPath, _registry).Count == _active.Count) return;
        ShowFor(folderPath, isThisPc);
    }

    /// <summary>
    /// The folder shown, read again where it stands: what it holds may have changed — made into a product, a repository cloned into it — so
    /// the viewlets that match it are shown afresh, but only when which they are has changed, so one in use is not taken down by every file
    /// that comes and goes.
    /// </summary>
    public void MatchAgain(string folderPath, bool isThisPc)
    {
        IReadOnlyList<IFolderViewlet> matching = isThisPc || string.IsNullOrEmpty(folderPath)
            ? []
            : FolderViewletRegistry.GetMatchingViewlets(folderPath, _registry);
        if (matching.Select(viewlet => viewlet.GetType()).SequenceEqual(_active.Select(host => host.ViewletType))) return;

        ShowFor(folderPath, isThisPc);
    }

    /// <summary>
    /// Lets go of the folder before something changes it — a viewlet removing a worktree: the browser's own read is
    /// stopped, then each viewlet holding a handle or running a process against the folder is asked to release it.
    /// Best-effort and awaited, so on return nothing here holds the folder.
    /// </summary>
    public async Task QuiesceAsync(CancellationToken ct)
    {
        _stopFolderReads();

        foreach (var quiescible in _active.Select(h => h.Quiescible).OfType<IViewletQuiescible>())
        {
            try { await quiescible.QuiesceAsync(ct); }
            catch { /* best-effort — a viewlet's own failure must not block the change */ }
        }
    }

    private ViewletHostViewModel Hook(ViewletHostViewModel host)
    {
        host.ModeChanged              += OnModeChanged;
        host.ViewletViewRequested     += OnViewletViewRequested;
        host.FileViewRequested        += OnFileViewRequested;
        host.NextFullViewletRequested += OnNextFullViewletRequested;
        return host;
    }

    private void Unhook(ViewletHostViewModel host)
    {
        host.ModeChanged              -= OnModeChanged;
        host.ViewletViewRequested     -= OnViewletViewRequested;
        host.FileViewRequested        -= OnFileViewRequested;
        host.NextFullViewletRequested -= OnNextFullViewletRequested;
    }

    private void OnModeChanged(ViewletDisplayMode _) => Arrange();

    private void OnViewletViewRequested(ViewletHostViewModel _)
    {
        _fileViewActive = false;
        Arrange();
    }

    private void OnFileViewRequested(ViewletHostViewModel _)
    {
        _fileViewActive = true;
        Arrange();
    }

    private void OnNextFullViewletRequested(ViewletHostViewModel _)
    {
        var full = _active.Count(h => h.IsFull);
        if (full > 1) _fullIndex = (_fullIndex + 1) % full;
        Arrange();
    }

    /// <summary>Puts each viewlet where its mode and the reader's choice of page say it goes.</summary>
    private void Arrange()
    {
        var full = _active.Where(h => h.IsFull).ToList();
        if (_fullIndex >= full.Count) _fullIndex = 0;

        Stacked.Clear();

        if (full.Count > 0)
        {
            var current = full[_fullIndex];
            current.NextFullViewletLabel = full.Count > 1 ? full[(_fullIndex + 1) % full.Count].CurrentMode.ToString() : null;
            current.IsViewletViewActive  = !_fileViewActive;
        }

        if (full.Count > 0 && !_fileViewActive)
        {
            InFront = full[_fullIndex];
            return;
        }

        InFront = null;
        foreach (var host in _active.Where(h => !h.IsFull))
            Stacked.Add(host);
    }
}
