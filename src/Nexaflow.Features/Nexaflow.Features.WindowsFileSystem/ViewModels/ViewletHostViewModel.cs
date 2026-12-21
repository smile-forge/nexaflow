using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// One folder viewlet shown by the file browser: the viewlet's own view-model, the display mode it is in, and the bar
/// over it in Large and Full. It is the <see cref="IViewletController"/> the viewlet is handed, so a viewlet changes its
/// mode, or asks for the folder to be let go of, without knowing the browser's chrome.
/// </summary>
public sealed partial class ViewletHostViewModel : ObservableObject, IViewletController
{
    private readonly IFolderViewlet _viewlet;
    private readonly Func<CancellationToken, Task> _quiesceFolder;

    /// <param name="viewlet">The viewlet the open folder matched.</param>
    /// <param name="folderPath">The folder, as browsed.</param>
    /// <param name="vfs">The runtime's file system, which says where a mount really is.</param>
    /// <param name="quiesceFolder">Lets go of the folder across the browser and every viewlet on it.</param>
    public ViewletHostViewModel(IFolderViewlet viewlet, string folderPath, IVirtualFileSystem vfs,
                                Func<CancellationToken, Task> quiesceFolder)
    {
        _viewlet       = viewlet;
        _quiesceFolder = quiesceFolder;
        _mode          = viewlet.DefaultDisplayMode;

        // A viewlet that runs real tools against this path — git, dotnet — needs the folder they can actually work in, so
        // a mount is resolved to its real location once, here, and no viewlet has to know mounts exist. One that opted out
        // reads through the VFS and gets the path as browsed.
        if (viewlet.RequiresFullyBackedPath)
            folderPath = vfs.TryResolveReal(folderPath) ?? folderPath;

        Model = viewlet.CreateViewModel(folderPath, this);
    }

    /// <summary>The viewlet's own view-model, drawn by whichever view is marked as drawing it.</summary>
    public object Model { get; }

    public string DisplayName => _viewlet.DisplayName;

    /// <summary>Which viewlet this hosts: viewlets are made afresh each time a folder is matched, so one is told from another by its type.</summary>
    public Type ViewletType => _viewlet.GetType();

    /// <summary>The viewlet's AI surface, when its view-model offers one.</summary>
    public IViewletAiSurface? AiSurface => Model as IViewletAiSurface;

    /// <summary>What the viewlet holds on the folder and lets go of before it is changed, when it holds anything.</summary>
    public IViewletQuiescible? Quiescible => Model as IViewletQuiescible;

    // ── Mode ─────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFull), nameof(ShowsBanner), nameof(Height))]
    private ViewletDisplayMode _mode;

    public ViewletDisplayMode CurrentMode => Mode;

    public event Action<ViewletDisplayMode>? ModeChanged;

    public bool IsFull => Mode == ViewletDisplayMode.Full;

    /// <summary>Large and Full carry a bar naming the viewlet.</summary>
    public bool ShowsBanner => Mode is ViewletDisplayMode.Large or ViewletDisplayMode.Full;

    /// <summary>How tall the viewlet stands in the stack above the list; a full one takes what the list would have.</summary>
    public double Height => Mode switch
    {
        ViewletDisplayMode.SingleBar => 55,
        ViewletDisplayMode.DoubleBar => 110,
        ViewletDisplayMode.Large     => 220,
        _                            => double.NaN,
    };

    public void SetDisplayMode(ViewletDisplayMode mode)
    {
        if (!_viewlet.SupportedModes.Contains(mode) || Mode == mode) return;
        Mode = mode;
        ModeChanged?.Invoke(mode);
    }

    Task IViewletController.QuiesceFolderAsync(CancellationToken ct) => _quiesceFolder(ct);

    // ── The Full bar: which page is in front, and the next full viewlet ──────

    /// <summary>True while this full viewlet, rather than the file list, is in front.</summary>
    [ObservableProperty] private bool _isViewletViewActive = true;

    /// <summary>The name on the button that cycles to the next full viewlet; null when there is no other.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextFullViewlet))]
    private string? _nextFullViewletLabel;

    public bool HasNextFullViewlet => NextFullViewletLabel is not null;

    /// <summary>Raised when the bar asks for the viewlet's page, the files' page, or the next full viewlet.</summary>
    internal event Action<ViewletHostViewModel>? ViewletViewRequested, FileViewRequested, NextFullViewletRequested;

    [RelayCommand]
    private void ShowViewletView() => ViewletViewRequested?.Invoke(this);

    [RelayCommand]
    private void ShowFileView() => FileViewRequested?.Invoke(this);

    [RelayCommand]
    private void ShowNextFullViewlet() => NextFullViewletRequested?.Invoke(this);
}
