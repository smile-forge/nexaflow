using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.VirtualDisk.Models;
using Nexaflow.Features.VirtualDisk.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;

namespace Nexaflow.Features.VirtualDisk.ViewModels;

/// <summary>
/// The "As Disk" inspector: disk/partition/volume metadata on the left, a <b>lazily-expanded</b> contents
/// tree in the middle, and an action bar (Extract-all, Mount). Everything it shows is read through
/// <see cref="DiskImageContents"/> — the metadata from the image's superblocks, the tree one directory at a
/// time as folders are opened — and no disk handle is held between operations, so switching away from and
/// back to the tab leaks nothing.
/// </summary>
public sealed partial class VirtualDiskViewModel : ObservableObject, IPageViewModel
{
    private readonly IShellServices _shell;
    private readonly DiskImageContents _contents;

    [ObservableProperty] private string _fileName;
    [ObservableProperty] private string _format = "…";
    [ObservableProperty] private string _capacityText = string.Empty;
    [ObservableProperty] private string _partitionScheme = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _isBusy;

    /// <summary>False until the initial superblock read finishes (success OR failure). Gates the AI send so
    /// the model is never handed the "unrecognised" fallback for a disk that is simply still loading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractCommand))]
    private bool _isRecognised;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MountCommand))]
    private bool _canMount;

    /// <summary>The contents row the keyboard and the selection are on, which Right and Left open and close.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExpandSelectedCommand), nameof(CollapseSelectedCommand))]
    private DiskNode? _selectedRow;

    /// <summary>Formatted volume rows for the metadata pane.</summary>
    public ObservableCollection<DiskVolumeRow> Volumes { get; } = [];

    /// <summary>The contents tree as the rows on screen: every root entry, and under each opened folder its entries, in order.
    /// A folder opened or closed inserts or removes only its own rows, so the list keeps its place and its selection.</summary>
    public RangeObservableCollection<DiskNode> VisibleRows { get; } = [];

    private readonly List<DiskNode> _roots = [];

    /// <summary>How each folder's entries are listed — by name until a column asks otherwise.</summary>
    private DiskEntryOrder _order = DiskEntryOrder.ByName;

    /// <summary>The image's facts as read — invariant values the AI tools report. The bound <c>Format</c>,
    /// <c>PartitionScheme</c> and <see cref="Volumes"/> are their labels in the person's language.</summary>
    private DiskInfo? _info;

    /// <summary>The initial-load task — awaited by tests; not part of the UI flow.</summary>
    internal Task WhenLoaded { get; }

    public VirtualDiskViewModel(string path, IShellServices shell, IVirtualFileSystem vfs)
    {
        _shell = shell;
        _contents = new DiskImageContents(vfs, path);
        _fileName = _contents.HasImage ? _contents.DisplayName : Str.Get("VirtualDisk.Info.UntitledImage");
        CanMount = _contents.HasImage && MountSupport.CanMount(_contents.ImagePath);
        WhenLoaded = LoadAsync();
    }

    // ── Loading ──────────────────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        // IsLoaded flips true on every exit path (incl. the early returns below), so the readiness gate
        // always releases and GetContext can tell "still loading" apart from "genuinely unreadable".
        try
        {
            if (!await _contents.IsImageFileAsync())
            {
                IsRecognised = false;
                Format = Str.Get("VirtualDisk.Info.NoFile");
                StatusText = Str.Get("VirtualDisk.Status.NoImage");
                return;
            }

            DiskInfo? info = null;
            string? error = null;
            await RunBusyAsync(Str.Get("VirtualDisk.Status.ReadingDisk"), async () =>
            {
                try { info = await _contents.DescribeAsync(); }
                catch (Exception ex) { error = ex.Message; }
            });

            if (info is null || info.Volumes.Count == 0)
            {
                IsRecognised = false;
                Format = info is null ? Str.Get("VirtualDisk.Info.Unrecognised") : FormatLabel(info.Format);
                StatusText = error is null
                    ? Str.Get("VirtualDisk.Status.NoFileSystem")
                    : Str.Format("VirtualDisk.Status.ReadFailedFormat", error);
                return;
            }

            _info = info;
            IsRecognised = true;
            Format = FormatLabel(info.Format);
            CapacityText = info.Capacity > 0 ? SizeFormatter.FormatBytes(info.Capacity) : "—";
            PartitionScheme = PartitionSchemeLabel(info.PartitionScheme);
            Volumes.Clear();
            foreach (var v in info.Volumes) Volumes.Add(DiskVolumeRow.From(v));

            await LoadRootAsync();
            StatusText = info.Volumes.Count == 1
                ? Str.Get("VirtualDisk.Status.OneVolume")
                : Str.Format("VirtualDisk.Status.VolumesFormat", info.Volumes.Count);
        }
        finally { IsLoaded = true; }
    }

    /// <summary>The format as the metadata pane shows it. Container and filesystem names are technical
    /// notation and read the same in every language; only the raw-image name is a phrase.</summary>
    private static string FormatLabel(string format) =>
        format == DiskInfo.RawDiskFormat ? Str.Get("VirtualDisk.Info.RawDisk") : format;

    /// <summary>The partition scheme as the metadata pane shows it: GPT and MBR are names, the other two are words.</summary>
    private static string PartitionSchemeLabel(string scheme) => scheme switch
    {
        DiskInfo.NoPartitionScheme    => Str.Get("VirtualDisk.Info.NoPartitionScheme"),
        DiskInfo.OtherPartitionScheme => Str.Get("VirtualDisk.Info.OtherPartitionScheme"),
        _                             => scheme,
    };

    /// <summary>Reads the image root afresh and shows it as the whole tree, every folder closed.</summary>
    private async Task LoadRootAsync()
    {
        IReadOnlyList<DiskEntry> entries = [];
        await RunBusyAsync(Str.Get("VirtualDisk.Status.Reading"), async () => entries = await _contents.ListAsync(string.Empty, _order));
        _roots.Clear();
        foreach (var e in entries) _roots.Add(new DiskNode(e, parent: null));
        ShowTree();
    }

    // ── Opening and closing folders ──────────────────────────────────────────

    /// <summary>A row activated — its chevron, a double-click, Enter: a folder opens or closes. A file does nothing at all.</summary>
    [RelayCommand]
    private async Task ActivateRow(DiskNode? node)
    {
        // The "As Disk" tab is a read-only display of the image itself — it NEVER opens or launches a file
        // (no internal viewer, no external shell). Content is opened by browsing the disk in the file
        // explorer (double-click the image there). Folders still expand so the on-disk structure can be
        // inspected here.
        if (node is null || !node.IsFolder) return;

        if (node.IsExpanded) Collapse(node);
        else await ExpandAsync(node);
    }

    /// <summary>Right on the selected row: a closed folder opens; an open one hands the selection to its first entry.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedRow))]
    private async Task ExpandSelected()
    {
        if (SelectedRow is not { IsFolder: true } node) return;

        if (!node.IsExpanded) await ExpandAsync(node);
        else if (node.Children.Count > 0) SelectedRow = node.Children[0];
    }

    /// <summary>Left on the selected row: an open folder closes; anything else hands the selection to the folder it is in.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedRow))]
    private void CollapseSelected()
    {
        if (SelectedRow is not { } node) return;

        if (node.IsExpanded) Collapse(node);
        else if (node.Parent is { } parent) SelectedRow = parent;
    }

    private bool HasSelectedRow() => SelectedRow is not null;

    /// <summary>Opens a folder — read from the image the first time — and puts its rows under it.</summary>
    private async Task ExpandAsync(DiskNode node)
    {
        await EnsureChildrenAsync(node);
        if (node.IsExpanded) return;

        node.IsExpanded = true;
        var at = VisibleRows.IndexOf(node);
        if (at < 0) return;
        foreach (var row in Shown(node.Children)) VisibleRows.Insert(++at, row);
    }

    /// <summary>Closes a folder: its rows, and those of every folder open under it, leave the list. They stay read.</summary>
    private void Collapse(DiskNode node)
    {
        var at = VisibleRows.IndexOf(node);
        var count = Shown(node.Children).Count();
        var selectionGoes = SelectedRow is { } selected && IsInside(selected, node);
        node.IsExpanded = false;
        if (at < 0) return;

        // From the end of the run, so no row still to go is shifted by one already gone.
        for (var i = at + count; i > at; i--) VisibleRows.RemoveAt(i);

        // The selection was on a row that has gone: the folder that held it takes it, as the keyboard was on its way out of it.
        if (selectionGoes) SelectedRow = node;
    }

    private static bool IsInside(DiskNode node, DiskNode folder)
    {
        for (var above = node.Parent; above is not null; above = above.Parent)
            if (ReferenceEquals(above, folder)) return true;
        return false;
    }

    private async Task EnsureChildrenAsync(DiskNode node)
    {
        if (node.Loaded) return;
        IReadOnlyList<DiskEntry> entries = [];
        await RunBusyAsync(Str.Get("VirtualDisk.Status.Reading"), async () => entries = await _contents.ListAsync(node.InnerPath, _order));
        node.Children.Clear();
        foreach (var e in entries) node.Children.Add(new DiskNode(e, node));
        node.Loaded = true;
    }

    /// <summary>The rows <paramref name="nodes"/> show: each, and under each open folder its own, in order.</summary>
    private static IEnumerable<DiskNode> Shown(IEnumerable<DiskNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            if (node.IsFolder && node.IsExpanded)
                foreach (var below in Shown(node.Children)) yield return below;
        }
    }

    /// <summary>Shows the tree held as a new list of rows, read from its top.</summary>
    private void ShowTree()
    {
        SelectedRow = null;
        VisibleRows.ReplaceAll(Shown(_roots));
    }

    // ── Ordering ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Orders every folder's entries — the root's, and each folder already read — by <paramref name="key"/>, the way asked, or by
    /// name for no key. Folders stay before files, and an entry never leaves its folder, so the tree keeps its shape; the rows
    /// move rather than being replaced, so the selection and the place scrolled to are kept. Folders read later are listed the
    /// same way.
    /// </summary>
    public void SortContents(string? key, bool ascending)
    {
        _order = key is null ? DiskEntryOrder.ByName : DiskEntryOrder.For(key, ascending);
        OrderTree(_roots);
        VisibleRows.MatchTo(Shown(_roots).ToList(), node => node, EqualityComparer<DiskNode>.Default, (_, _) => true);
    }

    private void OrderTree(List<DiskNode> nodes)
    {
        nodes.Sort((a, b) => _order.Compare(a.Entry, b.Entry));
        foreach (var node in nodes) OrderTree(node.Children);
    }

    // ── Actions ──────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(IsRecognised))]
    private async Task Extract()
    {
        var dest = await _shell.PickFolderAsync(Path.GetDirectoryName(_contents.ImagePath));
        if (string.IsNullOrEmpty(dest)) return;
        await RunBusyAsync(Str.Get("VirtualDisk.Status.Extracting"), () => _contents.ExtractAllAsync(dest));
        StatusText = Str.Format("VirtualDisk.Status.ExtractedToFormat", dest);
    }

    [RelayCommand(CanExecute = nameof(CanMount))]
    private Task Mount() => DiskMountService.MountAsync(_shell, _contents.ImagePath);

    /// <summary>Runs <paramref name="work"/> off the UI thread with the status saying what it is doing. Done, the status goes back to
    /// what it said before, so a folder read leaves the line as it was; failed, it carries the reason.</summary>
    private async Task RunBusyAsync(string status, Func<Task> work)
    {
        var resting = StatusText;
        IsBusy = true;
        StatusText = status;
        try
        {
            await Task.Run(work);
            StatusText = resting;
        }
        catch (Exception ex) { StatusText = ex.Message; }
        finally { IsBusy = false; }
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────

    /// <summary>Held until the superblock read finishes, so the AI never sees a mid-load state.</summary>
    public bool IsContextReady => IsLoaded;

    /// <summary>The image's name as the model reads it. <see cref="FileName"/> is the person's label, which for a
    /// tab with no file is a phrase in their language.</summary>
    private string ContextFileName => _contents.HasImage ? _contents.DisplayName : "Disk image";

    public string GetContext()
    {
        if (!IsLoaded)
            return $"Virtual disk image '{ContextFileName}' — still reading…";
        // The image's own facts, not the bound display labels: the model reads English whatever the UI language.
        if (!IsRecognised || _info is not { } info)
            return $"Virtual disk image '{ContextFileName}' — unrecognised or unreadable.";
        return $"Virtual disk image '{ContextFileName}' ({info.Format}, {info.PartitionScheme}) — " +
               $"{Volumes.Count} volume{(Volumes.Count == 1 ? "" : "s")}, capacity {CapacityText}.\n" +
               "(Use list_volumes for the volume table, list_files to browse an in-disk folder, " +
               "or read_file to read one file's text — all read the image without extracting.)";
    }

    /// <summary>The disk-image file path — the scope this page's tools act within (aspect-4 disambiguation).</summary>
    public string? GetSecurityContext() => _contents.HasImage ? _contents.ImagePath : null;

    /// <summary>The disk image this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(_contents.ImagePath);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Read / explore (auto-run) — the disk's structure and file contents, without extracting ──
        new DelegateClientTool(
            "list_volumes",
            "List the disk image's volumes — partition scheme, filesystem, label, and used/total size — the "
          + "metadata the one-line summary only counts.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(
                IsRecognised && _info is { } info ? DiskToolAnswers.Volumes(info) : NothingLoaded())),

        new DelegateClientTool(
            "list_files",
            "List the entries directly under an in-disk folder (a volume or directory) — name, type, size. "
          + "Give the path forward-slash separated (e.g. \"docs\" or \"Volume 1/Windows\"); omit it for the "
          + "disk root. Reads one directory at a time through the image without extracting.",
            [new ClientToolParameter("path", "In-disk folder path, forward-slash separated. Empty = disk root.", Required: false)],
            ToolSafety.SafeOperation,
            async (args, _) => IsRecognised
                ? await DiskToolAnswers.FolderAsync(_contents, ToolArgs.Str(args, "path", "dir", "folder"))
                : NothingLoaded()),

        new DelegateClientTool(
            "read_file",
            "Read the text content of one file inside the disk image by its path (e.g. \"readme.txt\" or "
          + "\"docs/guide.txt\"). Reads through the image without extracting to disk; binary, oversized, or "
          + "unreadable files are refused.",
            [new ClientToolParameter("path", "The file's full in-disk path, forward-slash separated.")],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                if (!IsRecognised) return NothingLoaded();
                var inner = ToolArgs.Str(args, "path", "file", "name");
                return string.IsNullOrEmpty(inner)
                    ? ToolResult.Error("No 'path' provided.")
                    : await DiskToolAnswers.FileTextAsync(_contents, inner);
            }),
    ];

    private static ToolResult NothingLoaded() => ToolResult.Error("No readable disk image is loaded.");
}
