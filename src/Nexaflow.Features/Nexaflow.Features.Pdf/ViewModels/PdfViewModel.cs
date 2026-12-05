using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Features.Pdf.Images;
using Nexaflow.Features.Pdf.Models;
using Nexaflow.Features.Pdf.Reading;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Features.Pdf.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;

using Nexaflow.Features.Common.Conversion;
using System.ComponentModel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using UglyToad.PdfPig;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Features.Pdf.ViewModels;

/// <summary>
/// Drives the PDF reader tab: the document's pages, the text of the <c>pdf</c> language the text surface shows; the document's
/// properties and table of contents in the side panel; finding text; and a tool surface that lets the AI read the text, look at a
/// page, and pull out a figure.
/// <para>
/// The document is a <see cref="PdfDocumentSession"/>: the file read as that text, which every page edit edits and a save writes.
/// </para>
/// </summary>
public sealed partial class PdfViewModel : ObservableObject, IPageViewModel, IDisposable
{
    /// <summary>Characters of page text a single read returns unless the caller asks for fewer.</summary>
    private const int DefaultReadChars = 40_000;

    /// <summary>Pages a read covers when the caller names a start but no end.</summary>
    private const int DefaultPageSpan = 10;

    /// <summary>
    /// Fraction of the page an image must cover for the page to count as "this page IS this picture" — the
    /// signature of a scan. Below it, an embedded image is an illustration on a page that also has text.
    /// </summary>
    private const double ScannedPageCoverage = 0.90;

    /// <summary>How wide, in pixels, a page is drawn when the AI asks to look at it.</summary>
    private const int PagePictureWidth = 1600;

    private readonly IShellServices _shell;
    private readonly PdfConfig _config;
    private readonly CancellationTokenSource _cts = new();
    private string _path;          // as opened, then as last saved as — may be virtual (inside an archive)          // as opened — may be virtual (inside an archive)
    private string? _tempCopy;              // materialised copy to delete on dispose, if we made one

    /// <summary>The runtime's file system the document is read and saved through.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>The file as the file system last described it — its size for the properties, its version for the
    /// readings kept of its pages.</summary>
    private LocationEntry? _entry;

    private readonly PdfDocumentSession _session;
    private bool _disposed;

    /// <summary>The image editor's page kind — the Images feature's Artist, named by its kind as one feature opens another's page.</summary>
    private const string ImageEditorPageKind = "Artist";

    /// <summary>Where the document's images are published; null where they are not.</summary>
    private readonly ILocationPublisher? _publisher;

    /// <summary>The document's images as files, while they are published.</summary>
    private PdfImageFiles? _images;

    /// <summary>The location the images are published as, while they are.</summary>
    private PdfImageLocation? _imagesLocation;

    /// <summary>The image files opened in the image editor, whose breadcrumbs lead back here while they are published.</summary>
    private readonly List<string> _imagesOpened = [];

    /// <summary>The root the images are published at, <c>::{id}</c>, while they are.</summary>
    private string? _imagesRoot;

    /// <summary>The publication of the images: disposed, they are withdrawn.</summary>
    private IDisposable? _imagesPublished;

    /// <summary>
    /// The document as a file on this disk, for the default PDF application, which cannot open one inside an archive: the
    /// file itself, or a copy of one in an archive — deleted with the tab.
    /// </summary>
    public async Task<string> ExternalPathAsync()
    {
        var real = await RealizeLocalFileAsync(_path);
        if (!string.Equals(real, _path, StringComparison.OrdinalIgnoreCase)) _tempCopy = real;
        return real;
    }

    /// <summary>
    /// Opens the file in the default PDF application — the file as saved, so with unsaved page edits the reader is asked
    /// first.
    /// </summary>
    public async Task OpenExternalAsync()
    {
        if (IsDirty
            && !await _shell.ConfirmAsync(Str.Get("Pdf.OpenExternal.UnsavedTitle"), Str.Get("Pdf.OpenExternal.UnsavedMessage")))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(await ExternalPathAsync()) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Pdf.Error.OpenExternalFormat", ex.Message));
        }
    }

    /// <summary>Says printing the document failed, and why.</summary>
    public void ShowPrintFailure(string why) => _shell.ShowError(Str.Format("Pdf.Error.PrintFormat", why));

    /// <summary>Reads what the file system says of the file now — after it is opened, saved or moved.</summary>
    private async Task DescribeFileAsync()
    {
        try { _entry = await _vfs.GetEntryAsync(_path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { _entry = null; }
    }

    public string FileName { get; private set; }

    // ── Panel state ───────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isMetadataLoading = true;

    /// <summary>What the panel says while it has nothing else to show — loading, or why it never will.</summary>
    [ObservableProperty] private string _panelStatus = Str.Get("Pdf.Panel.Reading");

    [ObservableProperty] private bool _isPanelOpen = true;

    public ObservableCollection<PdfInfoRow>     Properties { get; } = [];
    public ObservableCollection<PdfOutlineItem> Contents   { get; } = [];

    [ObservableProperty] private bool _hasProperties;
    [ObservableProperty] private bool _hasContents;

    /// <summary>The document's scanned pages, by number: no text on them, one picture over each.</summary>
    private IReadOnlyList<int> _scans = [];
    /// <summary>The document has scanned pages, and this machine can read them — the notice above it says so.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsScansNotice))]
    private bool _hasScans;

    /// <summary>The reader has put the scans notice away for this document.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsScansNotice))]
    private bool _scansNoticeDismissed;

    /// <summary>
    /// The notice above the document that its scanned pages have no text, and can be converted — put away while a conversion asked
    /// for waits on its download, which the page offers in its place, so the two are never shown together.
    /// </summary>
    public bool ShowsScansNotice => HasScans && !ScansNoticeDismissed && ConversionOffer is null;

    /// <summary>The tab showing the document: what opens beside it opens in its window.</summary>
    private readonly Page? _tab;

    /// <summary>How many of the document's pages are scans, for the notice above it.</summary>
    [ObservableProperty] private string _scansSummary = string.Empty;

    /// <summary>What the document's pages convert into here — Markdown, read by page reading — offered by Convert.</summary>
    public IReadOnlyList<IContentConversion> Conversions { get; }

    /// <summary>Whether the document converts into anything here: Convert shows only then.</summary>
    public bool CanConvert => Conversions.Count > 0;

    /// <summary>The text page reading read off the pages, for the assistant — read now, or kept by a conversion; none where the app cannot read pages.</summary>
    private readonly IPageTexts? _texts;

    /// <summary>Convert's list of what the document converts into is open.</summary>
    [ObservableProperty] private bool _isConvertOpen;

    /// <summary>
    /// What the conversion asked for still needs fetched, offered above the document until it is here — when the conversion begins —
    /// or put away; null while nothing waits.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsScansNotice), nameof(ShowsConversionOffer), nameof(ConversionNotice))]
    private IModelsOffer? _conversionOffer;

    /// <summary>The conversion waiting on <see cref="ConversionOffer"/>.</summary>
    private IContentConversion? _waiting;

    /// <summary>A conversion asked for waits on its download, offered above the document.</summary>
    public bool ShowsConversionOffer => ConversionOffer is not null;

    /// <summary>What the offer says: what the download costs, how far it has come, or why it stopped.</summary>
    public string? ConversionNotice => ConversionOffer is not { } offer || _waiting is null ? null
        : offer.IsDownloading ? Str.Format("Pdf.Convert.Downloading", _waiting.Title, offer.DownloadPercent)
        : offer.DownloadFailure is { Length: > 0 } failure ? Str.Format("Pdf.Convert.DownloadStopped", failure)
        : Str.Format("Pdf.Convert.Needs", _waiting.Title, SizeFormatter.FormatBytes(offer.MissingBytes));

    /// <summary>
    /// The contents row the user last picked. Kept so the panel keeps showing where they are in the document
    /// instead of losing the place the moment the click finishes — a table of contents that forgets what you
    /// just chose makes you re-find it on every jump.
    /// </summary>
    [ObservableProperty] private PdfOutlineItem? _selectedOutlineItem;

    /// <summary>Shown in the Contents tab when the document simply has no outline — the common case.</summary>
    public string ContentsEmptyMessage => IsMetadataLoading
        ? Str.Get("Pdf.Panel.Reading")
        : Str.Get("Pdf.Panel.NoContents");

    // ── Pages ─────────────────────────────────────────────────────────────

    /// <summary>The document: its text as it now stands, what the text surface shows and edits.</summary>
    public EditedDocument Text => _session.Text;

    /// <summary>What serves the pages what their text names and does not carry — pictures, fonts — once the file is open.</summary>
    [ObservableProperty] private IPdfResources? _pdfResources;

    /// <summary>Whether the document is open: its text read, its pages shown.</summary>
    private bool _opened;

    /// <summary>How many pages the document has; zero until it is read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageCountText))]
    [NotifyCanExecuteChangedFor(nameof(SaveAsCommand), nameof(ExtractImagesCommand))]
    private int _pageCount;

    /// <summary>"of N", beside the page being read.</summary>
    public string PageCountText => Str.Format("Pdf.Toolbar.PageCountFormat", PageCount);

    /// <summary>The page being read, 1-based, as the text surface reports it.</summary>
    [ObservableProperty] private int _currentPage = 1;

    /// <summary>True when the document could not be read at all — damaged past recovery, or locked with a password.</summary>
    [ObservableProperty] private bool _isUnreadable;

    [ObservableProperty] private string _failureMessage = string.Empty;


    // ── Finding text ──────────────────────────────────────────────────────

    /// <summary>What the reader is looking for.</summary>
    [ObservableProperty] private string _findText = string.Empty;

    /// <summary>Where a search stands: how many hits, and which is looked at, or none.</summary>
    [ObservableProperty] private string _findStatus = string.Empty;

    /// <summary>What was last looked for, found again as the document changes.</summary>
    private string _foundFor = string.Empty;

    /// <summary>How many places the last search found.</summary>
    private int _foundCount;

    // ── View-supplied hooks ───────────────────────────────────────────────

    /// <summary>
    /// Set by the view: brings a 1-based page into view, optionally a position measured down from the top of it in points — false
    /// where the view cannot show it yet.
    /// </summary>
    public Func<int, double?, bool>? NavigateToPage { get; set; }

    /// <summary>
    /// Set by the view: looks for a phrase in the pages as they are drawn, going to the first place it is on or after the page being
    /// read — how many places it is, and which of them is looked at.
    /// </summary>
    internal Func<string, (int Count, int At)>? FindInPages { get; set; }

    /// <summary>Set by the view: steps on (1) or back (-1) through the places found, coming round at either end — which is looked at.</summary>
    internal Func<int, int>? StepFound { get; set; }

    /// <summary>Set by the view: stops showing the places found.</summary>
    internal Action? StopFinding { get; set; }

    /// <param name="conversions">What the features convert content into: the document's pages are offered to those that take pages.</param>
    /// <param name="texts">The text page reading reads off pages, for the assistant to read the scanned pages; none where the app cannot read pages.</param>
    /// <param name="publisher">Where the document's images are published for the image editor; none, and Edit image is not offered.</param>
    /// <param name="tab">The tab showing the document, which what opens beside it — what it is converted into — opens beside.</param>
    public PdfViewModel(string path, IShellServices shell, IVirtualFileSystem vfs, PdfConfig config, IContentConversions? conversions = null,
                        IPageTexts? texts = null, ILocationPublisher? publisher = null, Page? tab = null, IPrinting? printing = null)
    {
        _path    = path;
        _tab     = tab;
        _shell   = shell;
        _vfs     = vfs;
        _config  = config;
        _publisher = publisher;
        _printing = printing;
        _texts   = texts;
        FileName = vfs.GetDisplayName(path);
        Conversions = conversions?.For(typeof(PagePictures)) ?? [];

        _session  = new PdfDocumentSession(path, vfs);
        PagesPanel = new PdfPagesPanel(_session, shell, page => GoToPage(page));
        _session.Text.Changed    += OnTextChanged;
        _session.Opened          += OnOpened;
        _session.DocumentChanged += () => _ = _shell.RunOnUiAsync(() => _ = RefreshDocumentPanelAsync());
        _session.DirtyChanged    += OnDirtyChanged;
        _session.Moved           += OnMoved;
    }

    private async Task<string> RealizeLocalFileAsync(string filePath)
    {
        try { return await _vfs.MaterializeFileAsync(filePath); }
        catch { return filePath; }
    }

    // ── Panel load ────────────────────────────────────────────────────────

    /// <summary>The document's own metadata once read — what <see cref="GetContext"/> describes, independent of the translated property rows.</summary>
    private PdfDocumentInfo? _info;

    /// <summary>
    /// Reads the document as its text, for the pages to be shown, and everything cheap about it for the panel. Runs off the UI
    /// thread; the pages appear as soon as the text is read, before the panel is filled.
    /// </summary>
    public async Task LoadAsync()
    {
        var opened = false;
        await DescribeFileAsync();
        try
        {
            opened = await _session.OpenAsync(_cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch { /* falls through to the unreadable state */ }

        if (_disposed) return;

        if (!opened)
        {
            IsUnreadable   = true;
            FailureMessage = Str.Get("Pdf.Fallback.Unreadable");
        }
        else
        {
            _opened = true;
            await ShowPagesAsync();
            PublishImages();
            OpenPendingPage();

            try
            {
                PagesPanel.CanEdit = !await ReadScopeAsync(scope => PdfDocumentFacts.HasXfa(scope.Document), _cts.Token);
            }
            catch (OperationCanceledException) { return; }
        }

        await RefreshDocumentPanelAsync();
    }

    /// <summary>The panel's reading of the document under way, superseded by the next.</summary>
    private CancellationTokenSource? _refreshing;

    /// <summary>
    /// Reads, off the UI thread, what the panel shows about the document as it now stands — its properties and outline —
    /// and then its scans: once the document opens, and again each time an edit changes it.
    /// </summary>
    private async Task RefreshDocumentPanelAsync()
    {
        _refreshing?.Cancel();
        var refreshing = _refreshing = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var ct = refreshing.Token;

        var oversize = OversizeMessage();
        if (oversize is not null)
        {
            PanelStatus       = oversize;
            IsMetadataLoading = false;
            OnPropertyChanged(nameof(ContentsEmptyMessage));
            return;
        }

        IsMetadataLoading = true;
        OnPropertyChanged(nameof(ContentsEmptyMessage));

        PdfDocumentInfo? info = null;
        try
        {
            info = await WithDocumentAsync(doc => PdfMetadataReader.Read(doc, ct), ct);
        }
        catch (OperationCanceledException) { return; }
        catch { /* falls through to the unreadable message */ }

        if (_disposed || refreshing != _refreshing) return;

        _info = info;
        Properties.Clear();
        Contents.Clear();

        if (info is null)
        {
            PanelStatus       = Str.Get("Pdf.Panel.Unreadable");
            HasProperties     = false;
            HasContents       = false;
            IsMetadataLoading = false;
            OnPropertyChanged(nameof(ContentsEmptyMessage));
            return;
        }

        foreach (var row in BuildPropertyRows(info)) Properties.Add(row);
        foreach (var entry in info.Outline)
            Contents.Add(new PdfOutlineItem(entry.Title, entry.Level, entry.PageNumber, entry.OffsetFromTop)
            {
                CanJump = entry.PageNumber is not null && _opened,
            });

        HasProperties     = Properties.Count > 0;
        HasContents       = Contents.Count > 0;
        PanelStatus       = string.Empty;
        IsMetadataLoading = false;
        OnPropertyChanged(nameof(ContentsEmptyMessage));
        await FindScansAsync(ct);
    }

    /// <summary>Finds the document's scanned pages, once its metadata is shown: a page at a time, so a long document's
    /// search waits behind whatever else reads it.</summary>
    private async Task FindScansAsync(CancellationToken ct)
    {
        _scans   = [];
        HasScans = false;
        if (!CanConvert) return;
        IReadOnlyList<int> scans;
        try
        {
            scans = await WithDocumentAsync(doc => PdfScans.Find(doc, ScannedPageCoverage, ct), ct) ?? [];
        }
        catch (OperationCanceledException) { return; }
        catch { return; }   // a document whose pages will not parse has no scans to offer
        if (_disposed || ct.IsCancellationRequested || scans.Count == 0) return;
        _scans       = scans;
        ScansSummary = Str.Format("Pdf.Scans.Notice", _scans.Count, _info?.PageCount ?? _scans.Count);
        HasScans     = true;
    }

    // ── Page edits ────────────────────────────────────────────────────────

    /// <summary>The Pages tab: every page's thumbnail, and the page edits.</summary>
    public PdfPagesPanel PagesPanel { get; }

    /// <summary>Whether the pages are not as the file has them: there is something to save.</summary>
    public bool IsDirty => _session.IsDirty;

    /// <summary>A save under way.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(SaveAsCommand))]
    private bool _isSaving;

    /// <summary><see cref="IsDirty"/> changed: the tab marks its title.</summary>
    public event Action<bool>? DirtyChanged;

    /// <summary>The document was saved as another file, which the tab now shows.</summary>
    public event Action<string>? Moved;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => _session.Undo();

    private bool CanUndo() => _session.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => _session.Redo();

    private bool CanRedo() => _session.CanRedo;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task Save() => SaveToAsync(null);

    private bool CanSave() => IsDirty && !IsSaving;

    [RelayCommand(CanExecute = nameof(CanSaveAs))]
    private async Task SaveAs()
    {
        var target = await _shell.PickSaveFileAsync(FileName, [".pdf"], Path.GetDirectoryName(_path));
        if (target is not null) await SaveToAsync(target);
    }

    private bool CanSaveAs() => PageCount > 0 && !IsSaving;

    /// <summary>
    /// Writes the document's images into a folder the reader picks, as the file browser's Extract images does — of the
    /// document as it now stands. With edits unsaved, a copy of it is written for the extraction, which runs on after
    /// the tab is closed and deletes the copy once read; otherwise the file itself is read.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExtractImages))]
    private async Task ExtractImages()
    {
        var target = await _shell.PickFolderAsync(Path.GetDirectoryName(_path));
        if (string.IsNullOrEmpty(target)) return;

        var source = new PdfImageSource(_path, FileName);
        if (IsDirty)
        {
            var copy = DraftLocation.NewFile(FileName);
            try
            {
                await _session.WriteCopyAsync(copy, _cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or PdfEditRefusedException)
            {
                TryDeleteDraft(copy);
                if (ex is not OperationCanceledException) _shell.ShowError(Str.Get("Pdf.Extract.Failed"));
                return;
            }

            source = new PdfImageSource(copy, FileName, Draft: true);
        }

        PdfImageExport.Queue(_shell, _vfs, [source], target);
    }

    private bool CanExtractImages() => PageCount > 0;

    [LocalDiskOnly("a copy written for an extraction, in a folder of its own under the temp folder")]
    private static void TryDeleteDraft(string draft)
    {
        try
        {
            if (Path.GetDirectoryName(draft) is { } folder && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Saves the document over its file, or as <paramref name="target"/>: once the reader has agreed to what a save
    /// changes beyond the pages — an encrypted file written plain, a signed one's signatures invalidated.
    /// </summary>
    private async Task SaveToAsync(string? target)
    {
        IsSaving = true;
        try
        {
            var warnings = await _session.WarningsAsync(_cts.Token);
            if (warnings.HasFlag(PdfSaveWarnings.Encrypted)
                && !await _shell.ConfirmAsync(Str.Get("Pdf.Save.EncryptedTitle"), Str.Get("Pdf.Save.EncryptedMessage"), _cts.Token))
                return;
            if (warnings.HasFlag(PdfSaveWarnings.Signed)
                && !await _shell.ConfirmAsync(Str.Get("Pdf.Save.SignedTitle"), Str.Get("Pdf.Save.SignedMessage"), _cts.Token))
                return;

            await _session.SaveAsync(target, _cts.Token);
            await DescribeFileAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _shell.ShowError(Str.Format("Pdf.Save.FailedFormat", FileName, ex.Message));
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>
    /// The document's text changed — opened, edited, an edit undone, saved and read again: the thumbnails follow the pages, and a
    /// search is run again over them as they now are. The text surface keeps the reader's place itself.
    /// </summary>
    private void OnTextChanged(object? sender, ContentSourceChange change)
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        if (_opened) _ = ShowPagesAsync();
    }

    /// <summary>
    /// Brings the page count and the thumbnails into line with the pages as they now stand — what each page is drawn from worked out
    /// off this thread first, since a long document's pages are each read for it.
    /// </summary>
    private async Task ShowPagesAsync()
    {
        var pages = _session.Pages;

        // Told at once, so what asks how many pages there are after an edit is answered by the edit, not by the pictures it waits on.
        PageCount = pages.Count;
        await Task.Run(() =>
        {
            for (var index = 0; index < pages.Count; index++) pages.Look(index);
        });

        if (_disposed || !ReferenceEquals(pages.Document, _session.Text.Current)) return;

        PagesPanel.Show(pages);
        PagesPanel.MarkCurrent(CurrentPage);
        if (_foundFor.Length > 0) FindAll(_foundFor);
    }

    /// <summary>
    /// The file was read — on opening, or again after a save: the surface draws its pages with what the file serves. A save makes the
    /// document's images other objects, so they are published afresh, and a name handed out before never comes to mean another image.
    /// </summary>
    private void OnOpened()
    {
        PdfResources = _session.Resources;
        if (_images is not null) PublishImages();
    }

    private void OnDirtyChanged(bool dirty)
    {
        OnPropertyChanged(nameof(IsDirty));
        SaveCommand.NotifyCanExecuteChanged();
        DirtyChanged?.Invoke(dirty);
    }

    private void OnMoved(string path)
    {
        _path    = path;
        FileName = _vfs.GetDisplayName(path);
        _ = DescribeFileAsync();
        OnPropertyChanged(nameof(FileName));
        Moved?.Invoke(path);
    }

    // ── Images ────────────────────────────────────────────────────────────

    /// <summary>
    /// Publishes the document's images as a location of their own, in place of any published before — which is withdrawn
    /// first, so a tab holding one of its files hears that it is gone.
    /// </summary>
    private void PublishImages()
    {
        _imagesPublished?.Dispose();
        _imagesLocation?.Withdrawn();
        _images?.Dispose();
        lock (_imagesOpened)
        {
            foreach (var opened in _imagesOpened) OriginBreadcrumbs.Clear(opened);
            _imagesOpened.Clear();
        }
        _imagesPublished = null;
        _imagesLocation = null;
        _images = null;
        _imagesRoot = null;
        if (_disposed || _publisher is null || !_opened) return;

        var files = new PdfImageFiles(_session, work => _shell.RunOnUiAsync(async () =>
        {
            await work();
            return true;
        }));
        var location = new PdfImageLocation(files);
        var mount = location.Mount("pdf-" + Guid.NewGuid().ToString("N"), FileName);
        _imagesPublished = _publisher.Publish(mount);
        _imagesLocation = location;
        _images = files;
        _imagesRoot = mount.Root;
    }

    /// <summary>
    /// The image the document draws at <paramref name="point"/>, in points, on <paramref name="page"/> — the page as the reader's surface worked it
    /// over, pressed there — that can be edited: the last drawn there, so the one on top; null where none is, or the document can't be edited.
    /// </summary>
    internal PdfPlacedPicture? EditableImageAt(ISourcePart page, LayoutPoint point)
    {
        if (_images is null || !PagesPanel.CanEdit || page is not ContentPart worked) return null;

        PdfPlacedPicture? under = null;
        foreach (var picture in PdfPlacedPicture.On(worked))
            if (picture.Bounds.Contains(point)) under = picture;
        return under;
    }

    /// <summary>Opens an image in the image editor, as the pages' menu offers it: <see cref="EditImageAsync"/>.</summary>
    internal IAsyncRelayCommand<PdfPlacedPicture?> EditImageCommand => _editImage ??= new AsyncRelayCommand<PdfPlacedPicture?>(EditImageAsync);

    private IAsyncRelayCommand<PdfPlacedPicture?>? _editImage;

    /// <summary>The image editor opened on <paramref name="image"/>, as the pages' menu asks — the reader told where it cannot be.</summary>
    private async Task EditImageAsync(PdfPlacedPicture? image)
    {
        if (image is not { } picture) return;
        try
        {
            if (await OpenImageInEditorAsync(picture.Image, _cts.Token) is null) _shell.ShowError(Str.Get("Pdf.EditImage.Unreadable"));
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Opens <paramref name="image"/> in the image editor, as a file of the document's published images: the editor's save
    /// puts the picture in the image's place — an edit of the document, undone and saved with the rest. Its breadcrumb leads
    /// back to the document. Gives the file's name and the file opened; null when the document cannot read the image, or its
    /// images are not published.
    /// </summary>
    private async Task<(string Name, PdfImageFile File)?> OpenImageInEditorAsync(long image, CancellationToken ct)
    {
        if (_images is not { } files || _imagesRoot is not { } root) return null;

        PdfImageFile? file;
        try
        {
            file = await files.FileAsync(image, ct);
        }
        catch (InvalidOperationException)
        {
            file = null;   // the document can no longer be read
        }

        if (file is null) return null;

        var name = files.NameOf(image, file.Extension);
        var path = root + "\\" + name;
        OriginBreadcrumbs.Register(path, PdfTabRegistration.StaticPageKind, new Dictionary<string, string> { ["path"] = _path }, FileName);
        lock (_imagesOpened) _imagesOpened.Add(path);
        await _shell.RunOnUiAsync(() => _shell.OpenTab(ImageEditorPageKind, new Dictionary<string, string> { ["path"] = path }));
        return (name, file);
    }

    partial void OnCurrentPageChanged(int value) => PagesPanel.MarkCurrent(value);

    /// <summary>Opens Convert's list of what the document converts into.</summary>
    [RelayCommand]
    private void OpenConvert() => IsConvertOpen = CanConvert && PageCount > 0;

    /// <summary>
    /// Converts the whole document — every page, whether its text is its own or a scan's — with <paramref name="conversion"/>: at once
    /// where what it runs on is here; otherwise its download is offered above the document, and the conversion begins once it has come.
    /// </summary>
    [RelayCommand]
    private void Convert(IContentConversion conversion)
    {
        IsConvertOpen = false;
        DropConversionOffer();
        if (PageCount == 0) return;

        var offer = _shell.OfferModels(conversion.Models);
        if (offer.IsReady)
        {
            offer.Dispose();
            Begin(conversion);
            return;
        }
        _waiting = conversion;
        offer.PropertyChanged += OnConversionOfferChanged;
        offer.Ready           += OnConversionReady;
        ConversionOffer = offer;
    }

    /// <summary>Fetches what the conversion asked for runs on.</summary>
    [RelayCommand]
    private void DownloadForConversion() => ConversionOffer?.Download();

    /// <summary>Puts the offer away, and the conversion that waited on it with it.</summary>
    [RelayCommand]
    private void DismissConversionOffer() => DropConversionOffer();

    private void OnConversionOfferChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(ConversionNotice));

    private void OnConversionReady(object? sender, EventArgs e)
    {
        if (_waiting is not { } conversion) return;
        DropConversionOffer();
        Begin(conversion);
    }

    private void DropConversionOffer()
    {
        if (ConversionOffer is { } offer)
        {
            offer.PropertyChanged -= OnConversionOfferChanged;
            offer.Ready           -= OnConversionReady;
            offer.Dispose();
        }
        _waiting = null;
        ConversionOffer = null;
    }

    /// <summary>
    /// Hands the conversion of the whole document to the workspace, the page's no longer: it reads the pages as they stand now — later
    /// edits move none of them — and holds the document open, past this tab's close, until it is done with them.
    /// </summary>
    private void Begin(IContentConversion conversion)
    {
        if (!_opened) return;
        var held = _session.Hold();
        try
        {
            var pages = _session.Pages;
            var content = PagesToRead(Enumerable.Range(1, pages.Count).ToList(), "pages", new PdfPagePictures(_session, pages, _session.Document, _scans)) with { Holding = held };
            _shell.StartWorkspaceJob(conversion.Convert(content, _tab));
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    [RelayCommand]
    private void DismissScansNotice() => ScansNoticeDismissed = true;

    /// <summary>
    /// The pages numbered <paramref name="numbers"/> as pictures to read, drawn by <paramref name="pictures"/> when the reading reaches
    /// each. They are named by this file, by the version of it they are (<see cref="VersionKey"/>) and by <paramref name="what"/> of it
    /// they are — the whole document, or its scans — so a reading kept for them is found again, and only for them.
    /// </summary>
    private PagePictures PagesToRead(IReadOnlyList<int> numbers, string what, PdfPagePictures pictures)
    {
        string key = $"{_path}|{_entry?.Size ?? 0}|{_entry?.Modified.ToUniversalTime().Ticks ?? 0}|{VersionKey()}|{what}";
        return new PagePictures(key, _path, numbers.Count, (at, ct) => pictures.PictureAsync(numbers[at], ct),
                                PdfTabRegistration.StaticPageKind, new Dictionary<string, string> { ["path"] = _path });
    }

    /// <summary>The version <see cref="VersionKey"/> last named, and its name.</summary>
    private (ContentDocument Version, string Key)? _versionKey;

    /// <summary>
    /// Which version of the file the document now is: the file as it was saved, or its text as edited since, named by what it says —
    /// so the same edits, made again, name the same version, and a reading of them kept is found again.
    /// </summary>
    private string VersionKey()
    {
        if (!_session.IsDirty) return "saved";

        var current = _session.Text.Current;
        if (_versionKey is { } kept && ReferenceEquals(kept.Version, current)) return kept.Key;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var chunk in current.Chunks())
            hash.AppendData(MemoryMarshal.AsBytes(chunk.Span));
        var key = System.Convert.ToHexString(hash.GetHashAndReset());

        _versionKey = (current, key);
        return key;
    }

    /// <summary>The scanned pages as pictures to read, drawn as the tab shows them; null until the document is open.</summary>
    private PagePictures? ScanPages() =>
        _opened ? PagesToRead(_scans, "scans", new PdfPagePictures(_session, _session.Pages, _session.Document, _scans)) : null;

    /// <summary>Every page as pictures to read, drawn as the tab shows them; null until the document is open.</summary>
    private PagePictures? DocumentPages() =>
        _opened && _session.Pages is var pages
            ? PagesToRead([.. Enumerable.Range(1, pages.Count)], "pages", new PdfPagePictures(_session, pages, _session.Document, _scans))
            : null;

    /// <summary>
    /// One row per fact the document actually states. Empty fields are omitted rather than rendered as a
    /// column of dashes — a panel of blanks reads as broken, and the absence is not information.
    /// </summary>
    private IEnumerable<PdfInfoRow> BuildPropertyRows(PdfDocumentInfo info)
    {
        yield return new PdfInfoRow(Str.Get("Pdf.Property.File"), FileName);

        var size = TryFileSize();
        if (size is long bytes) yield return new PdfInfoRow(Str.Get("Pdf.Property.Size"), SizeFormatter.FormatBytes(bytes));

        yield return new PdfInfoRow(Str.Get("Pdf.Property.Pages"), info.PageCount.ToString());
        yield return new PdfInfoRow(Str.Get("Pdf.Property.PdfVersion"), info.PdfVersion);

        if (info.IsEncrypted)
            // Worth saying plainly: the document IS encrypted, and it opened anyway because it only carries
            // an owner password (a "no copying" flag any reader ignores). Claiming it isn't protected would
            // be wrong; claiming we broke a password would be worse.
            yield return new PdfInfoRow(Str.Get("Pdf.Property.Protection"), Str.Get("Pdf.Property.Protected"));

        if (info.HasForm)
            yield return new PdfInfoRow(Str.Get("Pdf.Property.Form"), info.FormFieldCount == 1 ? Str.Format("Pdf.Property.FieldsOneFormat", info.FormFieldCount) : Str.Format("Pdf.Property.FieldsManyFormat", info.FormFieldCount));

        if (info.Title      is { } t) yield return new PdfInfoRow(Str.Get("Pdf.Property.Title"), t);
        if (info.Author     is { } a) yield return new PdfInfoRow(Str.Get("Pdf.Property.Author"), a);
        if (info.Subject    is { } s) yield return new PdfInfoRow(Str.Get("Pdf.Property.Subject"), s);
        if (info.Keywords   is { } k) yield return new PdfInfoRow(Str.Get("Pdf.Property.Keywords"), k);
        if (info.Creator    is { } c) yield return new PdfInfoRow(Str.Get("Pdf.Property.Creator"), c);
        if (info.Producer   is { } p) yield return new PdfInfoRow(Str.Get("Pdf.Property.Producer"), p);
        if (info.CreationDate is { } cd) yield return new PdfInfoRow(Str.Get("Pdf.Property.Created"), cd);
        if (info.ModifiedDate is { } md) yield return new PdfInfoRow(Str.Get("Pdf.Property.Modified"), md);
    }

    private long? TryFileSize() => _entry is { IsDirectory: false } file ? file.Size : null;

    /// <summary>
    /// Declines to parse a document past the viewer's own ceiling. Deliberately not the search ceiling: a
    /// sweep is sequential, so one huge file there stalls every candidate behind it, whereas a document the
    /// user just double-clicked has nothing queued behind it and deserves a far more generous limit.
    /// </summary>
    private string? OversizeMessage()
    {
        var size = TryFileSize();
        if (size is not long bytes) return null;

        var max = (long)_config.ViewerMaxFileSizeMb * 1024 * 1024;
        return bytes > max
            ? Str.Format("Pdf.Panel.OversizeFormat", SizeFormatter.FormatBytes(bytes), _config.ViewerMaxFileSizeMb)
            : null;
    }

    // ── Document access ───────────────────────────────────────────────────

    /// <summary>
    /// Runs <paramref name="read"/> against the open document on a background thread, opening it first if
    /// needed. Returns default when the document can't be opened at all — every caller has to be able to
    /// say so honestly rather than reporting an empty document.
    /// </summary>
    private Task<T?> WithDocumentAsync<T>(Func<PdfDocument, T> read, CancellationToken ct) =>
        ReadScopeAsync(scope => read(scope.Document), ct);

    /// <summary>
    /// Runs <paramref name="read"/> against the document as it now stands, off the UI thread and under its lock; default
    /// when it cannot be opened at all.
    /// </summary>
    private async Task<T?> ReadScopeAsync<T>(Func<PdfDocumentScope, T> read, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        return await _session.Document.ReadAsync(read, linked.Token).ConfigureAwait(false);
    }

    // ── Page navigation ───────────────────────────────────────────────────

    /// <summary>Scrolls the reader to a 1-based page, optionally to a position that many points down it.</summary>
    /// <returns>False when the page is not one of the document's, or nothing can show it yet.</returns>
    public bool GoToPage(int page, double? offsetFromTop = null) =>
        NavigateToPage is { } navigate && page >= 1 && page <= PageCount && navigate(page, offsetFromTop);

    /// <summary>
    /// A link on a page that leads out of the document, opened as an address — a web page or a mail. A link to a place in the
    /// document is the text surface's to follow, and never comes here.
    /// </summary>
    public void OpenLink(string href)
    {
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto"))
            return;

        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { _shell.ShowError(Str.Format("Pdf.Error.OpenLinkFormat", ex.Message)); }
    }

    /// <summary>Where page <paramref name="index"/> (from 0) starts in the document's text; null where there is no such page.</summary>
    internal int? PageStart(int index) => _opened && _session.Pages is var pages && index >= 0 && index < pages.Count ? pages.Start(index) : null;

    /// <summary>The page (from 0) the place <paramref name="offset"/> in the document's text is written on; null before the document is open.</summary>
    internal int? PageIndexAt(int offset) => _opened ? _session.Pages.IndexAt(offset) : null;

    /// <summary>How large page <paramref name="index"/> (from 0) is shown, in points; null where there is no such page.</summary>
    internal LayoutSize? PageSizeAt(int index) => _opened && _session.Pages is var pages && index >= 0 && index < pages.Count ? pages.Size(index) : null;

    /// <summary>A page asked for before the pages were ready (an initial "page" param), gone to once they are.</summary>
    private int? _pendingPage;

    /// <summary>Sets the page the document should open at, once its pages are read.</summary>
    public void OpenAtPage(int page)
    {
        _pendingPage = page > 0 ? page : null;
        OpenPendingPage();
    }

    /// <summary>Goes to the page asked for before the pages were ready, once the view can show them.</summary>
    public void OpenPendingPage()
    {
        if (_pendingPage is int page && GoToPage(page)) _pendingPage = null;
    }

    /// <summary>Showing the tab again with a "page" param jumps to it rather than opening a second tab.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (!pageParams.TryGetValue("page", out var raw) || !int.TryParse(raw, out var page) || page < 1)
            return;

        OpenAtPage(page);
    }

    [RelayCommand]
    private void TogglePanel() => IsPanelOpen = !IsPanelOpen;

    /// <summary>Everything the Properties tab shows, as plain lines — the panel's most-wanted action.</summary>
    [RelayCommand]
    private async Task CopyAllProperties()
    {
        if (Properties.Count == 0) return;
        await CopyOrSayAsync(string.Join(Environment.NewLine, Properties));
    }

    /// <summary>Copies the whole table of contents, indentation and page numbers included.</summary>
    [RelayCommand]
    private async Task CopyOutline()
    {
        if (Contents.Count == 0) return;
        var text = string.Join(Environment.NewLine,
            Contents.Select(c => new string(' ', c.Level * 2) + c.CopyWithPage));
        await CopyOrSayAsync(text);
    }

    [RelayCommand]
    private async Task CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        await CopyOrSayAsync(text);
    }

    /// <summary>Puts <paramref name="text"/> on the clipboard, or says it could not while another application holds it.</summary>
    private async Task CopyOrSayAsync(string text)
    {
        if (!await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(text))) _shell.ShowError(Str.Get("Pdf.Error.Clipboard"));
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    /// <summary>Ready once the panel load has finished — succeeded <em>or</em> failed. Waiting forever on a
    /// document that will never parse would block the send with no prospect of unblocking.</summary>
    public bool IsContextReady => !IsMetadataLoading;

    public string GetContext()
    {
        var sb = new StringBuilder();
        sb.Append($"PDF reader: '{FileName}'");

        if (_info is { } info)
        {
            sb.Append($", {info.PageCount} page(s)");
            if (info.Title is { } title) sb.Append($", titled \"{title}\"");
            if (info.Author is { } author) sb.Append($", by {author}");
        }

        if (_session.IsDirty) sb.Append(" with unsaved page edits");
        sb.Append('.');

        if (PageCount > 0) sb.Append($" The reader is showing page {CurrentPage} of {PageCount}.");

        sb.Append(Contents.Count > 0
            ? $" It has a table of contents with {Contents.Count} entries."
            : " It has no table of contents.");

        if (!string.IsNullOrEmpty(PanelStatus))
            sb.Append($" ({PanelStatus})");

        sb.Append(" The document's text is not included here — use the pdf_ tools to read it.");
        return sb.ToString();
    }

    /// <summary>
    /// The boundary these tools act within is this one document. Per-path rather than per-feature so two PDF
    /// tabs pinned into one conversation stay distinguishable instead of collapsing first-wins.
    /// </summary>
    public string? GetSecurityContext() => $"pdf:{_path}";

    /// <summary>The document this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(_path);

    /// <summary>A single local document the user opened themselves — tightly scoped by construction.</summary>
    public ContextSecurityRisk GetContextSecurityRisk() => ContextSecurityRisk.Low;

    public string? GetAiSystemPromptGuidance()
        => "This is a PDF reader. The document's text is NOT in your context — call pdf_read_text with a page "
         + "range to read it. A scanned PDF has no text at all: when pdf_read_text returns nothing for a page, "
         + "call pdf_page_image and read the picture instead. pdf_outline gives the table of contents with page "
         + "numbers, so you can go straight to the section that matters rather than reading the whole document. "
         + "Page text comes back in reading order, so a multi-column page reads down each column in turn - "
         + "but an unusual layout can still defeat that, so if a page reads like nonsense, look at its image. "
         + "You can edit the document as the user can: pdf_split_pages cuts sheets printed several to a page into their pages "
         + "and puts them in reading order, pdf_merge_pages puts pages several to a sheet or folds them into a booklet, "
         + "pdf_set_margins gives pages even margins and centres their content, and pdf_edit_image opens a page's image in the "
         + "image editor. Each is an edit the user can undo, kept when they save the PDF.";

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool(
            "pdf_get_info",
            "Report what this PDF says about itself: page count, PDF version, whether it's protected or "
            + "carries a form, and its title/author/subject/keywords/creator/producer/dates. Cheap — call it "
            + "first to know what you're dealing with.",
            [],
            ToolSafety.SafeOperation,
            (_, ct) => GetInfoToolAsync(ct),
            parallelizable: true),

        new DelegateClientTool(
            "pdf_outline",
            "Return the document's table of contents — each entry's title, its nesting level, and the page it "
            + "starts on. Use it to jump straight to the relevant section instead of reading every page.",
            [],
            ToolSafety.SafeOperation,
            (_, ct) => GetOutlineToolAsync(ct),
            parallelizable: true),

        new DelegateClientTool(
            "pdf_read_text",
            "Read the text of a range of pages, with an explicit marker before each page. This is how you read "
            + "the document — its text is not in your context. If a page comes back with no text it is probably "
            + "a scan; call pdf_page_image for that page instead.",
            [
                new ClientToolParameter("page_from", "First page to read, 1-based. Defaults to 1.", Required: false, Type: "number"),
                new ClientToolParameter("page_to",   "Last page to read, 1-based, inclusive. Defaults to nine pages after page_from.", Required: false, Type: "number"),
                new ClientToolParameter("max_chars", "Cap on characters returned. Defaults to 40000.", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            ReadTextToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_find_text",
            "Search the whole document for a phrase and report which pages it appears on, with a short snippet "
            + "around each hit. Far cheaper than paging through a long document to find where something is "
            + "discussed. Finds nothing in a scanned PDF, which has no text to search.",
            [
                new ClientToolParameter("query",    "The text to look for. Case-insensitive."),
                new ClientToolParameter("max_hits", "Most hits to report. Defaults to 20.", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            FindTextToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_read_scans",
            "Read the document's scanned pages — pages that are pictures, with no text in them — with page reading on "
            + "this machine, and return their text as Markdown, page by page: columns as one text, formulas as LaTeX, "
            + "tables. A few seconds a page; once read, pdf_read_text and pdf_find_text include their text too.",
            [],
            ToolSafety.SafeOperation,
            ReadScansToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_list_images",
            "List the images embedded in the document — page, position on the page, pixel size, format, byte "
            + "size, and whether it repeats an earlier one. Returns no image data, so it's the cheap way to "
            + "decide which image is worth fetching with pdf_get_image.",
            [new ClientToolParameter("page", "Restrict to one page, 1-based. Omit for the whole document.", Required: false, Type: "number")],
            ToolSafety.SafeOperation,
            ListImagesToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_get_image",
            "Fetch one embedded image so you can look at it — a figure, chart, photo or diagram on a page.",
            [
                new ClientToolParameter("page",  "Page the image is on, 1-based.", Type: "number"),
                new ClientToolParameter("index", "Which image on that page, 1-based. Defaults to the first.", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            GetImageToolAsync,
            parallelizable: false) { Needs = [AiAbility.ImageRecognition] },

        new DelegateClientTool(
            "pdf_page_image",
            "Look at a whole page as a picture. Use this for a scanned page (one that pdf_read_text returns no "
            + "text for), and for any page whose layout, chart or table you need to see rather than read.",
            [new ClientToolParameter("page", "Page to look at, 1-based.", Type: "number")],
            ToolSafety.SafeOperation,
            PageImageToolAsync,
            parallelizable: false) { Needs = [AiAbility.ImageRecognition] },

        new DelegateClientTool(
            "pdf_split_pages",
            "Cut pages printed several to a sheet into pages of their own, as the Pages tab's Split does: each into two, three or "
            + "four equal parts, side by side, one above another, across the longer side, or four two by two — and put them in "
            + "reading order: as they lie; a stapled booklet's halves unfolded; or sheets printed double-sided and then cut into "
            + "leaves, each leaf's front followed by its back (the front holding 1, 3, 5, 7 and the back 4, 2, 8, 6). Look at the "
            + "pages first (pdf_page_image) to tell how they are printed. One edit the user can undo, kept when they save the PDF.",
            [
                new ClientToolParameter("parts", "How many pages each sheet holds: 2, 3 or 4.", Type: "number"),
                new ClientToolParameter("direction", "How they sit on the sheet. Defaults to auto, across its longer side; grid is for four, two by two.",
                    Required: false, Choices: ["auto", "across", "down", "grid"]),
                new ClientToolParameter("order", "What order the pages are put in. Defaults to as_they_lie; folded_booklet is for halves only.",
                    Required: false, Choices: ["as_they_lie", "folded_booklet", "double_sided_cut"]),
                new ClientToolParameter("pages", "The sheets to split, 1-based. Omit for every page.", Required: false, Type: "array", ItemType: "number"),
            ],
            ToolSafety.SafeOperation,
            SplitPagesToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_merge_pages",
            "Put pages several to a sheet, as the Pages tab's Merge does: two, three or four to a sheet, side by side or one above "
            + "another; or, with booklet, fold them in reading order into a stapled booklet's sheets, two to a side, to print "
            + "double-sided and fold. Each sheet can be as large as its pages together, on the pages' own paper, or on a named "
            + "paper, the pages scaled to share it. One edit the user can undo, kept when they save the PDF.",
            [
                new ClientToolParameter("per_sheet", "How many pages go on each sheet: 2, 3 or 4. A booklet is two to a side.", Type: "number"),
                new ClientToolParameter("direction", "How they sit on the sheet. Defaults to auto, side by side for upright pages.",
                    Required: false, Choices: ["auto", "across", "down"]),
                new ClientToolParameter("booklet", "Fold the pages into a stapled booklet's sheets. Defaults to false.", Required: false, Type: "boolean"),
                new ClientToolParameter("cut", "With booklet, for a booklet half the paper's size (A6 pages from A4): two of its sheets printed to each paper, "
                    + "one above the other, the printed pile then cut across. one_booklet puts them so the top halves laid on the bottom halves "
                    + "make one booklet; two_copies prints each sheet twice, for two booklets. Set paper to the paper printed on. Defaults to none.",
                    Required: false, Choices: ["none", "one_booklet", "two_copies"]),
                new ClientToolParameter("paper", "What each sheet is made as large as. Defaults to none: the pages side by side, nothing scaled.",
                    Required: false, Choices: ["none", "pages_own", "A3", "A4", "A5", "Letter", "Legal", "Tabloid"]),
                new ClientToolParameter("pages", "The pages to merge, 1-based. Omit for every page.", Required: false, Type: "array", ItemType: "number"),
            ],
            ToolSafety.SafeOperation,
            MergePagesToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_set_margins",
            "Give pages margins of a size you choose and put their content within them, as the Pages tab's Margins does: each "
            + "page's content — everything on it that is not the paper's colour — is moved as one block into the room the margins "
            + "leave, centred across or against the left margin, against the top or centred down, and made smaller only where it "
            + "would not otherwise fit. Nothing is reflowed and the paper keeps its size; a blank page stays as it is. One edit, "
            + "which the user can undo, kept when they save the PDF. Use it to give a document — often a generated one — even "
            + "margins and centred content.",
            [
                new ClientToolParameter("top",    "Top margin, in 'unit'. Defaults to 20 mm.", Required: false, Type: "number"),
                new ClientToolParameter("bottom", "Bottom margin, in 'unit'. Defaults to 20 mm.", Required: false, Type: "number"),
                new ClientToolParameter("left",   "Left margin, in 'unit'. Defaults to 20 mm.", Required: false, Type: "number"),
                new ClientToolParameter("right",  "Right margin, in 'unit'. Defaults to 20 mm.", Required: false, Type: "number"),
                new ClientToolParameter("unit",   "What the margins are given in. Defaults to mm.", Required: false, Choices: ["mm", "in", "pt"]),
                new ClientToolParameter("across", "Where the content sits across the page. Defaults to centre.", Required: false, Choices: ["centre", "left"]),
                new ClientToolParameter("down",   "Where the content sits down the page. Defaults to top, so a short last page starts where the others do.",
                    Required: false, Choices: ["top", "centre"]),
                new ClientToolParameter("same_scale", "Make every page's content as small as the one that must shrink most, so the text stays "
                    + "one size throughout. Defaults to true.", Required: false, Type: "boolean"),
                new ClientToolParameter("pages",  "The pages to set, 1-based. Omit for every page.", Required: false, Type: "array", ItemType: "number"),
            ],
            ToolSafety.SafeOperation,
            SetMarginsToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_edit_image",
            "Open one of a page's images in the image editor, as the user's right-click Edit image does, so it can be edited there "
            + "with the image editor's own tools. When the user saves it in the image editor, the picture goes back into the PDF in "
            + "the image's place, on every page that draws it — an edit of the PDF they can undo, kept when they save the PDF. An "
            + "image written inline in the page's instructions, or used only as a mask, cannot be edited this way.",
            [
                new ClientToolParameter("page",  "Page the image is on, 1-based.", Type: "number"),
                new ClientToolParameter("index", "Which of the page's editable images, 1-based, in the order the page draws them. Leave it out "
                    + "when the page has one; with several, the answer lists them to choose from.", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            EditImageToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_view_page",
            "Scroll the on-screen reader to a page so the user is looking at what you're talking about. This "
            + "changes what they see; it does not return the page's content.",
            [new ClientToolParameter("page", "Page to show, 1-based.", Type: "number")],
            ToolSafety.SafeOperation,
            ViewPageToolAsync,
            parallelizable: false),
    ];

    // ── Tools ─────────────────────────────────────────────────────────────

    private async Task<ToolResult> GetInfoToolAsync(CancellationToken ct)
    {
        var info = await WithDocumentAsync(doc => PdfMetadataReader.Read(doc, ct), ct);
        if (info is null) return Unreadable();

        var sb = new StringBuilder();
        sb.AppendLine($"{FileName} — {info.PageCount} page(s), PDF {info.PdfVersion}.");
        if (info.IsEncrypted) sb.AppendLine("Protected (opened read-only).");
        if (info.HasForm)     sb.AppendLine($"Carries a form with {info.FormFieldCount} field(s).");

        Append(sb, "Title", info.Title);
        Append(sb, "Author", info.Author);
        Append(sb, "Subject", info.Subject);
        Append(sb, "Keywords", info.Keywords);
        Append(sb, "Creator", info.Creator);
        Append(sb, "Producer", info.Producer);
        Append(sb, "Created", info.CreationDate);
        Append(sb, "Modified", info.ModifiedDate);

        sb.Append(info.Outline.Count > 0
            ? $"Has a table of contents with {info.Outline.Count} entries (call pdf_outline)."
            : "Has no table of contents.");

        return ToolResult.Ok($"Read {FileName}'s properties.", sb.ToString());

        static void Append(StringBuilder sb, string label, string? value)
        {
            if (value is not null) sb.AppendLine($"{label}: {value}");
        }
    }

    private async Task<ToolResult> GetOutlineToolAsync(CancellationToken ct)
    {
        var outline = await WithDocumentAsync(doc => PdfMetadataReader.ReadOutline(doc, ct), ct);
        if (outline is null) return Unreadable();
        if (outline.Count == 0)
            return ToolResult.Ok("No table of contents.",
                "This document has no table of contents. Use pdf_read_text to read it page by page.");

        var sb = new StringBuilder();
        sb.AppendLine($"Table of contents for {FileName}:");
        foreach (var entry in outline)
        {
            sb.Append(new string(' ', entry.Level * 2)).Append(entry.Title);
            if (entry.PageNumber is int p) sb.Append($"  — p.{p}");
            sb.AppendLine();
        }

        return ToolResult.Ok($"Read the table of contents ({outline.Count} entries).", sb.ToString());
    }

    private async Task<ToolResult> ReadTextToolAsync(JsonObject args, CancellationToken ct)
    {
        // Nullable on purpose: an unconstrained T? is still int for a value type, so a failed open would
        // otherwise arrive as a perfectly plausible zero-page document.
        var pageCount = await WithDocumentAsync(doc => (int?)doc.NumberOfPages, ct);
        if (pageCount is not int total) return Unreadable();

        var from = ReadInt(args, "page_from") ?? 1;
        var to   = ReadInt(args, "page_to")   ?? from + DefaultPageSpan - 1;
        var cap  = Math.Max(1, ReadInt(args, "max_chars") ?? DefaultReadChars);

        // An out-of-range page is an error, not a silent clamp: quietly reading page 1 when the model asked
        // for page 500 would have it draw conclusions about the wrong part of the document.
        if (from < 1 || from > total)
            return ToolResult.Error($"Page {from} doesn't exist — this document has {total} page(s).");
        if (to < from)
            return ToolResult.Error($"page_to ({to}) is before page_from ({from}).");

        to = Math.Min(to, total);

        var pages = await WithDocumentAsync(
            doc => PdfTextReader.ReadPages(doc, from, to, cap * 2L, PdfReadingOrder.Layout, ct).ToList(), ct);
        if (pages is null) return Unreadable();
        var scanned = ScanTexts();

        var sb        = new StringBuilder();
        var truncated = false;
        var lastRead  = from - 1;
        var anyText   = false;

        foreach (var page in pages)
        {
            lastRead = page.PageNumber;
            sb.AppendLine($"--- page {page.PageNumber} ---");
            if (string.IsNullOrWhiteSpace(page.Text) && scanned.GetValueOrDefault(page.PageNumber) is { } read)
            {
                anyText = true;
                sb.AppendLine("(a scan: its text as page reading read it)");
                sb.AppendLine(read.Trim());
            }
            else if (string.IsNullOrWhiteSpace(page.Text))
                sb.AppendLine(_scans.Contains(page.PageNumber) && _texts is not null
                    ? "(no text on this page — it is a scan; read it with pdf_read_scans, or look at it with pdf_page_image)"
                    : "(no text on this page — it may be a scan; try pdf_page_image)");
            else
            {
                anyText = true;
                sb.AppendLine(page.Text.Trim());
            }
            if (page.Truncated) { truncated = true; break; }
        }

        if (truncated)
            sb.AppendLine($"[Stopped at the {cap}-character limit part-way through page {lastRead}. "
                        + $"Call pdf_read_text again from page {lastRead} for the rest.]");
        else if (to < total)
            sb.AppendLine($"[Pages {from}–{to} of {total}. Call again from page {to + 1} to continue.]");

        var summary = anyText
            ? $"Read pages {from}–{lastRead} of {FileName}."
            : $"Pages {from}–{lastRead} of {FileName} have no text (probably scanned).";
        return ToolResult.Ok(summary, sb.ToString());
    }

    private async Task<ToolResult> FindTextToolAsync(JsonObject args, CancellationToken ct)
    {
        var query = args["query"]?.GetValue<string>()?.Trim();
        if (string.IsNullOrEmpty(query)) return ToolResult.Error("No search text was given.");

        var maxHits = Math.Max(1, ReadInt(args, "max_hits") ?? 20);

        var hits = await WithDocumentAsync(doc => FindHits(doc, query, maxHits, ct), ct);
        if (hits is null) return Unreadable();
        hits = [.. hits, .. ScanHits(query, maxHits - hits.Count)];

        if (hits.Count == 0)
            return ToolResult.Ok($"No match for \"{query}\".",
                $"\"{query}\" doesn't appear in this document's text. If it's a scanned PDF there is no text "
                + "to search — look at the pages with pdf_page_image instead.");

        var sb = new StringBuilder();
        sb.AppendLine($"\"{query}\" appears on {hits.Select(h => h.Page).Distinct().Count()} page(s):");
        foreach (var (page, snippet) in hits) sb.AppendLine($"p.{page}: …{snippet}…");
        if (hits.Count >= maxHits) sb.AppendLine($"[Stopped after {maxHits} hits; there may be more.]");

        return ToolResult.Ok($"Found \"{query}\" in {FileName}.", sb.ToString());
    }

    /// <summary>
    /// What page reading read on the scanned pages, by page: from a reading of the scans kept before, or else of the whole document —
    /// a conversion's — and none where neither is kept.
    /// </summary>
    private Dictionary<int, string> ScanTexts()
    {
        var texts = new Dictionary<int, string>();
        if (_texts is null) return texts;
        if (ScanPages() is { } scans && _texts.Kept(scans) is { } read)
        {
            for (int at = 0; at < _scans.Count && at < read.Count; at++) texts[_scans[at]] = read[at];
        }
        else if (DocumentPages() is { } pages && _texts.Kept(pages) is { } all)
        {
            for (int at = 0; at < all.Count; at++) texts[at + 1] = all[at];
        }
        return texts;
    }

    /// <summary>Where <paramref name="query"/> stands in the scanned pages' read text, each with a little around it.</summary>
    private IEnumerable<(int Page, string Snippet)> ScanHits(string query, int most)
    {
        var scanned = ScanTexts();
        foreach (int page in _scans)
        {
            if (most <= 0 || !scanned.TryGetValue(page, out var text)) continue;
            for (int at = text.IndexOf(query, StringComparison.OrdinalIgnoreCase); at >= 0 && most > 0;
                 at = text.IndexOf(query, at + query.Length, StringComparison.OrdinalIgnoreCase), most--)
            {
                int from = Math.Max(0, at - 40), to = Math.Min(text.Length, at + query.Length + 40);
                yield return (page, text[from..to].ReplaceLineEndings(" "));
            }
        }
    }

    /// <summary>Reads the scanned pages with page reading — or finds them read before — and gives their text, page by page.</summary>
    private async Task<ToolResult> ReadScansToolAsync(JsonObject args, CancellationToken ct)
    {
        if (_scans.Count == 0) return ToolResult.Ok($"{FileName} has no scanned pages.", "Every page has text of its own: read it with pdf_read_text.");
        if (_texts is null || ScanPages() is not { } scans) return ToolResult.Error("Page reading cannot run on this machine.");

        IReadOnlyList<string> texts;
        try
        {
            texts = (await _texts.ReadAsync(scans, ct)).Pages;
        }
        catch (InvalidOperationException ex)
        {
            return ToolResult.Error(ex.Message);
        }

        var sb = new StringBuilder();
        for (int i = 0; i < _scans.Count && i < texts.Count; i++)
        {
            sb.AppendLine($"--- page {_scans[i]} ---");
            sb.AppendLine(texts[i].Trim().Length > 0 ? texts[i].Trim() : "(nothing read)");
        }
        return ToolResult.Ok($"Read {_scans.Count} scanned page(s) of {FileName}.", sb.ToString());
    }

    /// <summary>Page-by-page scan with a small window of context around each hit.</summary>
    private static List<(int Page, string Snippet)> FindHits(
        PdfDocument document, string query, int maxHits, CancellationToken ct)
    {
        const int Context = 80;
        var hits = new List<(int, string)>();

        // Content-stream order on purpose. This walks every page of the document to locate a phrase, and
        // layout analysis would put a clustering pass on all of them; finding WHICH pages mention something
        // does not need them read in order. The model then calls pdf_read_text on those pages, which does.
        foreach (var page in PdfTextReader.ReadPages(
            document, 1, document.NumberOfPages, long.MaxValue, PdfReadingOrder.ContentStream, ct))
        {
            var text  = page.Text;
            var start = 0;
            while (hits.Count < maxHits)
            {
                var at = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (at < 0) break;

                var s = Math.Max(0, at - Context);
                var e = Math.Min(text.Length, at + query.Length + Context);
                hits.Add((page.PageNumber, text[s..e].Replace('\n', ' ').Trim()));
                start = at + query.Length;
            }
            if (hits.Count >= maxHits) break;
        }

        return hits;
    }

    private async Task<ToolResult> ListImagesToolAsync(JsonObject args, CancellationToken ct)
    {
        var page = ReadInt(args, "page");

        var all = await WithDocumentAsync(doc => PdfImageReader.Inventory(doc, ct).ToList(), ct);
        if (all is null) return Unreadable();

        var rows = page is int p ? all.Where(i => i.PageNumber == p).ToList() : all;
        var where = page is int q ? $"page {q}" : "this document";

        if (rows.Count == 0)
            return ToolResult.Ok($"No images on {where}.", $"There are no embedded images on {where}.");

        var sb = new StringBuilder();
        sb.AppendLine($"{rows.Count} image(s) on {where}, {rows.Count(r => !r.IsRepeat)} distinct:");
        foreach (var r in rows)
            sb.AppendLine($"p.{r.PageNumber} #{r.IndexOnPage}: {r.WidthInSamples}×{r.HeightInSamples} "
                        + $"{r.Extension.TrimStart('.')}, {SizeFormatter.FormatBytes(r.ByteLength)}, "
                        + $"covers ~{r.PageCoverage:P0} of the page{(r.IsRepeat ? ", repeat of an earlier image" : "")}");

        return ToolResult.Ok($"Listed {rows.Count} image(s) on {where}.", sb.ToString());
    }

    private async Task<ToolResult> GetImageToolAsync(JsonObject args, CancellationToken ct)
    {
        if (ReadInt(args, "page") is not int page)
            return ToolResult.Error("No page number was given.");
        var index = Math.Max(1, ReadInt(args, "index") ?? 1);

        var images = await WithDocumentAsync(doc => PdfImageReader.ReadPage(doc, page, ct), ct);
        if (images is null) return Unreadable();

        if (images.Count == 0)
            return ToolResult.Error($"Page {page} has no embedded image. "
                                  + "If you want to see how the page looks, call pdf_page_image.");
        if (index > images.Count)
            return ToolResult.Error($"Page {page} has {images.Count} image(s); there is no #{index}.");

        var image = images[index - 1];
        var label = $"{FileName} page {page}, image {index}";
        return ToolResult.Ok(
            $"Fetched image {index} from page {page}.",
            $"Image {index} of {images.Count} on page {page} of {FileName} is attached "
            + $"({SizeFormatter.FormatBytes(image.Bytes.Length)}, {image.Extension.TrimStart('.')}).")
            with { Images = [new ContextImage(image.Bytes.ToArray(), MimeFor(image.Extension), label)] };
    }

    /// <summary>
    /// A whole page as a picture, by whichever route actually works for that page.
    /// <para>
    /// A scanned page <em>is</em> one full-page image, so lifting it straight out of the PDF is free, needs
    /// no browser, and gives the source resolution rather than however many pixels the viewport happened to
    /// have. Anything else — vector text, a chart, a form — has no such image, and the only way to see it is
    /// to photograph what the renderer drew.
    /// </para>
    /// </summary>
    private async Task<ToolResult> PageImageToolAsync(JsonObject args, CancellationToken ct)
    {
        if (ReadInt(args, "page") is not int page)
            return ToolResult.Error("No page number was given.");

        var embedded = await WithDocumentAsync(doc => ReadPageWithCoverage(doc, page, ct), ct);

        if (embedded is { Count: 1 } && embedded[0].Coverage >= ScannedPageCoverage)
        {
            var only = embedded[0];
            return ToolResult.Ok(
                $"Read page {page} as a scanned image.",
                $"Page {page} of {FileName} is a single full-page image — a scan, with no text to extract. "
                + "It is attached for you to read.")
                with { Images = [new ContextImage(only.Data.Bytes.ToArray(), MimeFor(only.Data.Extension),
                                                  $"{FileName} page {page}")] };
        }

        if (_opened && _session.Pages is var pages && page >= 1 && page <= pages.Count)
        {
            var png = await PdfPagePainter.PngAsync(_session, pages, page - 1, PagePictureWidth, ct);
            if (png is { Length: > 0 })
                return ToolResult.Ok(
                    $"Drew page {page} as the reader shows it.",
                    $"A picture of page {page} of {FileName}, drawn as the reader shows it, is attached.")
                    with { Images = [new ContextImage(png, "image/png", $"{FileName} page {page}")] };
        }

        if (embedded is { Count: > 0 })
        {
            var take = embedded.Take(3).ToList();
            return ToolResult.Ok(
                $"Returned {take.Count} image(s) embedded on page {page}.",
                $"The page couldn't be drawn, so here is what page {page} of {FileName} embeds "
                + $"({take.Count} of {embedded.Count} image(s)) — this is what the page contains, not how it looks.")
                with
            {
                Images = [.. take.Select((e, i) => new ContextImage(
                    e.Data.Bytes.ToArray(), MimeFor(e.Data.Extension), $"{FileName} page {page}, image {i + 1}"))],
            };
        }

        return ToolResult.Error(
            $"Page {page} has no embedded image and couldn't be drawn. "
            + "Try pdf_read_text for this page instead.");
    }

    private static List<(PdfImageData Data, double Coverage)> ReadPageWithCoverage(
        PdfDocument document, int pageNumber, CancellationToken ct)
    {
        var images = PdfImageReader.ReadPage(document, pageNumber, ct);
        if (images.Count == 0) return [];

        double pageArea;
        try
        {
            var page = document.GetPage(pageNumber);
            pageArea = page.Width * page.Height;
        }
        catch { pageArea = 0; }

        // Coverage needs the live IPdfImage geometry, which ReadPage doesn't carry. Re-walk the page's images
        // in the same order to line them up — the page is already parsed and cached, so this is cheap.
        var geometry = new List<double>();
        try
        {
            foreach (var image in document.GetPage(pageNumber).GetImages())
                geometry.Add(PdfImageReader.PageCoverage(image, pageArea));
        }
        catch { }

        var result = new List<(PdfImageData, double)>();
        foreach (var data in images)
        {
            var coverage = data.IndexOnPage - 1 < geometry.Count ? geometry[data.IndexOnPage - 1] : 0;

            // A page that yields exactly one image and no words at all is a scan even when its geometry is
            // unreadable — the fallback exists because a degenerate bounding box must not send a scanned
            // document down the "photograph the renderer" path, which needs a live browser.
            if (coverage == 0 && images.Count == 1 && PageHasNoWords(document, pageNumber))
                coverage = 1.0;

            result.Add((data, coverage));
        }
        return result;
    }

    private static bool PageHasNoWords(PdfDocument document, int pageNumber)
    {
        try
        {
            foreach (var _ in document.GetPage(pageNumber).GetWords()) return false;
            return true;
        }
        catch { return false; }
    }

    private Task<ToolResult> ViewPageToolAsync(JsonObject args, CancellationToken ct)
    {
        if (ReadInt(args, "page") is not int page)
            return Task.FromResult(ToolResult.Error("No page number was given."));

        if (NavigateToPage is null)
            return Task.FromResult(ToolResult.Error("The on-screen reader isn't showing the document, so it can't be moved."));

        return Task.FromResult(GoToPage(page)
            ? ToolResult.Ok($"Showed page {page}.", $"The reader is now showing page {page} of {FileName}.")
            : ToolResult.Error($"{FileName} has no page {page}; it has {PageCount}."));
    }

    /// <summary>
    /// <c>pdf_set_margins</c>: the pages' content found and moved within the margins asked for, as one edit — refused when the
    /// pages change while their content is being found, so the edit is never made to pages other than those measured.
    /// </summary>
    private async Task<ToolResult> SetMarginsToolAsync(JsonObject args, CancellationToken ct)
    {
        if (!_opened) return Unreadable();
        if (!PagesPanel.CanEdit) return ToolResult.Error("This document's pages can't be edited: an XFA form lays the whole document out itself.");

        var unit = ReadText(args, "unit") ?? "mm";
        double perPoint;
        switch (unit)
        {
            case "mm": perPoint = 1 / PdfMargins.PointsPerMillimetre; break;
            case "in": perPoint = 1.0 / 72; break;
            case "pt": perPoint = 1; break;
            default: return ToolResult.Error($"'{unit}' is not a unit margins are given in: use mm, in or pt.");
        }

        var given = new double[4];
        string[] edges = ["left", "top", "right", "bottom"];
        for (var at = 0; at < edges.Length; at++)
        {
            var margin = ReadNumber(args, edges[at]) is { } value ? value / perPoint : PdfMargins.DefaultMillimetres * PdfMargins.PointsPerMillimetre;
            if (margin < 0 || !double.IsFinite(margin)) return ToolResult.Error($"The {edges[at]} margin must be a length of 0 or more.");
            given[at] = margin;
        }

        var across = (ReadText(args, "across") ?? "centre") switch
        {
            "centre" => PdfMarginAcross.Centre,
            "left"   => PdfMarginAcross.Left,
            _        => (PdfMarginAcross?)null,
        };
        var down = (ReadText(args, "down") ?? "top") switch
        {
            "top"    => PdfMarginDown.Top,
            "centre" => PdfMarginDown.Centre,
            _        => (PdfMarginDown?)null,
        };
        if (across is null) return ToolResult.Error("'across' is centre or left.");
        if (down is null) return ToolResult.Error("'down' is top or centre.");
        var margins = new PdfMargins(given[0], given[1], given[2], given[3], across.Value, down.Value);
        var sameScale = ReadFlag(args, "same_scale") ?? true;

        // The version measured: the edit is made to it, or not at all.
        var pages = _session.Pages;
        var numbers = ReadNumbers(args, "pages") is { Count: > 0 } asked ? asked.Distinct().Order().ToList() : Enumerable.Range(1, pages.Count).ToList();
        if (numbers.FirstOrDefault(number => number < 1 || number > pages.Count) is var stray and not 0)
            return ToolResult.Error($"{FileName} has no page {stray}; it has {pages.Count}.");

        var noRoom = numbers.Where(number => margins.Room(pages.Size(number - 1)) is null).ToList();
        if (noRoom.Count > 0) return ToolResult.Error($"Those margins leave no room on page {string.Join(", ", noRoom)}.");

        var content = new Dictionary<int, LayoutRect>();
        var blank = new List<int>();
        foreach (var number in numbers)
        {
            if (await PdfPageContent.FindAsync(_session, pages, number - 1, ct) is { } box) content[number - 1] = box;
            else blank.Add(number);
        }

        if (content.Count == 0) return ToolResult.Ok("nothing to move", $"The pages asked for have nothing on them; {FileName} is as it was.");

        if (await EditPagesAsync(() => ReferenceEquals(_session.Text.Current, pages.Document)
                ? _session.SetMarginsAsync(content, margins, sameScale)
                : throw new PdfEditRefusedException(_path, PdfEditRefusal.Superseded)) is { } refused)
            return ToolResult.Error(refused);

        var said = string.Create(CultureInfo.InvariantCulture,
            $"Set margins on {content.Count} page(s) of {FileName}: top {given[1] * perPoint:0.#}, bottom {given[3] * perPoint:0.#}, "
            + $"left {given[0] * perPoint:0.#}, right {given[2] * perPoint:0.#} {unit}; the content {(across == PdfMarginAcross.Centre ? "centred across" : "against the left margin")}, "
            + $"{(down == PdfMarginDown.Top ? "against the top" : "centred down")}{(sameScale ? ", one scale for every page" : string.Empty)}.");
        if (blank.Count > 0) said += $" Pages with nothing on them were left as they are: {string.Join(", ", blank)}.";
        return ToolResult.Ok($"set margins on {content.Count} page(s)", said + " The user can undo it, and keeps it by saving the PDF.");
    }

    /// <summary><c>pdf_edit_image</c>: one of a page's editable images opened in the image editor.</summary>
    private async Task<ToolResult> EditImageToolAsync(JsonObject args, CancellationToken ct)
    {
        if (ReadInt(args, "page") is not int page) return ToolResult.Error("No page number was given.");
        if (!_opened) return Unreadable();
        if (_images is null) return ToolResult.Error("This document's images can't be opened in the image editor here.");
        if (!PagesPanel.CanEdit) return ToolResult.Error("This document can't be edited: an XFA form lays the whole document out itself.");

        var pages = _session.Pages;
        if (page < 1 || page > pages.Count) return ToolResult.Error($"{FileName} has no page {page}; it has {pages.Count}.");

        var drawn = (await _session.PicturesAsync(pages, page - 1, ct)).DistinctBy(image => image.Image).ToList();

        if (drawn.Count == 0)
            return ToolResult.Ok($"page {page} has no image to edit",
                $"Page {page} of {FileName} draws no image that can be edited: none at all, or only images written inline or used as masks.");

        var index = ReadInt(args, "index");
        if ((index is null && drawn.Count > 1) || index < 1 || index > drawn.Count)
            return ToolResult.Error($"Page {page} draws {drawn.Count} images that can be edited; say which with 'index' (1–{drawn.Count}):\n" + Described(drawn));

        var image = drawn[(index ?? 1) - 1];
        if (await OpenImageInEditorAsync(image.Image, ct) is not var (name, file))
            return ToolResult.Error("That image can't be read from the document, so it can't be edited.");

        return ToolResult.Ok($"opened {name} in the image editor",
            $"'{name}' — image {(index ?? 1)} of page {page}, {Placement(image)}, a {file.Extension.TrimStart('.').ToUpperInvariant()} — is open in the "
            + $"image editor, whose tools now act on it. When the user saves it there, the picture goes back into {FileName} in the image's "
            + "place on every page that draws it, as an edit of the PDF they can undo and keep by saving the PDF. Nothing has changed yet.");
    }

    /// <summary><c>pdf_split_pages</c>: the sheets asked for cut into their pages and put in the order asked for, as one edit.</summary>
    private async Task<ToolResult> SplitPagesToolAsync(JsonObject args, CancellationToken ct)
    {
        if (!_opened) return Unreadable();
        if (!PagesPanel.CanEdit) return ToolResult.Error("This document's pages can't be edited: an XFA form lays the whole document out itself.");
        if (ReadInt(args, "parts") is not { } parts || parts is not (2 or 3 or 4)) return ToolResult.Error("'parts' is 2, 3 or 4: how many pages each sheet holds.");

        var direction = (ReadText(args, "direction") ?? "auto") switch
        {
            "auto"   => PdfSplitDirection.Auto,
            "across" => PdfSplitDirection.Across,
            "down"   => PdfSplitDirection.Down,
            "grid"   => PdfSplitDirection.Grid,
            _        => (PdfSplitDirection?)null,
        };
        var order = (ReadText(args, "order") ?? "as_they_lie") switch
        {
            "as_they_lie"      => PdfSplitOrder.AsTheyLie,
            "folded_booklet"   => PdfSplitOrder.FoldedBooklet,
            "double_sided_cut" => PdfSplitOrder.DoubleSidedCut,
            _                  => (PdfSplitOrder?)null,
        };
        if (direction is null) return ToolResult.Error("'direction' is auto, across, down or grid.");
        if (order is null) return ToolResult.Error("'order' is as_they_lie, folded_booklet or double_sided_cut.");
        if (direction == PdfSplitDirection.Grid && parts != 4) return ToolResult.Error("Only four parts make a grid, two by two.");
        if (order == PdfSplitOrder.FoldedBooklet && (parts != 2 || direction == PdfSplitDirection.Grid))
            return ToolResult.Error("A folded booklet unfolds from halves only: parts 2.");

        if (Targets(args) is not { } targets) return ToolResult.Error(NoSuchPage(args));
        var before = _session.PageCount;
        if (await EditPagesAsync(() => _session.SplitAsync(targets, parts, direction.Value, order.Value)) is { } refused) return ToolResult.Error(refused);

        var now = _session.PageCount;
        return ToolResult.Ok($"split {targets.Count} page(s) into {now - before + targets.Count}",
            $"Split {targets.Count} page(s) of {FileName} into {now - before + targets.Count} pages, {Said(order.Value)}; the document now has {now} pages. "
            + "The user can undo it, and keeps it by saving the PDF.");

        static string Said(PdfSplitOrder order) => order switch
        {
            PdfSplitOrder.FoldedBooklet  => "the booklet's halves unfolded into reading order",
            PdfSplitOrder.DoubleSidedCut => "each leaf's front followed by its back",
            _                            => "as they lay on each sheet",
        };
    }

    /// <summary><c>pdf_merge_pages</c>: the pages asked for put several to a sheet, or folded into a booklet, as one edit.</summary>
    private async Task<ToolResult> MergePagesToolAsync(JsonObject args, CancellationToken ct)
    {
        if (!_opened) return Unreadable();
        if (!PagesPanel.CanEdit) return ToolResult.Error("This document's pages can't be edited: an XFA form lays the whole document out itself.");
        if (ReadInt(args, "per_sheet") is not { } perSheet || perSheet is not (2 or 3 or 4)) return ToolResult.Error("'per_sheet' is 2, 3 or 4: how many pages go on each sheet.");

        var direction = (ReadText(args, "direction") ?? "auto") switch
        {
            "auto"   => PdfSplitDirection.Auto,
            "across" => PdfSplitDirection.Across,
            "down"   => PdfSplitDirection.Down,
            _        => (PdfSplitDirection?)null,
        };
        if (direction is null) return ToolResult.Error("'direction' is auto, across or down.");

        var booklet = ReadFlag(args, "booklet") ?? false;
        if (booklet && perSheet != 2) return ToolResult.Error("A booklet is folded two pages to a side: per_sheet 2.");

        var cut = (ReadText(args, "cut") ?? "none") switch
        {
            "none"        => PdfBookletCut.Uncut,
            "one_booklet" => PdfBookletCut.Stacked,
            "two_copies"  => PdfBookletCut.Copies,
            _             => (PdfBookletCut?)null,
        };
        if (cut is null) return ToolResult.Error("'cut' is none, one_booklet or two_copies.");
        if (!booklet && cut != PdfBookletCut.Uncut) return ToolResult.Error("Only a booklet's sheets are printed two to a paper and cut: booklet true.");

        var asked = args.TryGetPropertyValue("paper", out var node) && node is not null ? node.ToString().Trim() : "none";
        PdfMergePaper? paper = asked.ToLowerInvariant() switch
        {
            "none"      => PdfMergePaper.None,
            "pages_own" => PdfMergePaper.ThePagesOwn,
            _           => PdfPaper.Named.FirstOrDefault(named => string.Equals(named.Key, asked, StringComparison.OrdinalIgnoreCase)) is { } named
                               ? PdfMergePaper.Of(named.Size)
                               : null,
        };
        if (paper is null) return ToolResult.Error("'paper' is none, pages_own, or one of A3, A4, A5, Letter, Legal, Tabloid.");

        if (Targets(args) is not { } targets) return ToolResult.Error(NoSuchPage(args));
        if (targets.Count < 2) return ToolResult.Error("Pages are merged two or more at a time.");
        if (await EditPagesAsync(() => _session.MergeAsync(targets, perSheet, direction.Value, booklet, paper.Value, cut.Value)) is { } refused) return ToolResult.Error(refused);

        var now = _session.PageCount;
        var onPaper = asked.ToLowerInvariant() switch { "none" => string.Empty, "pages_own" => ", each on the pages' own paper", _ => $", on {asked}" };
        var done = booklet
            ? $"Folded {targets.Count} page(s) of {FileName} into a stapled booklet's sheets{onPaper}, {Printed(cut.Value)}"
            : $"Put {targets.Count} page(s) of {FileName} {perSheet} to a sheet{onPaper}";
        return ToolResult.Ok(booklet ? $"folded {targets.Count} page(s) into a booklet" : $"merged {targets.Count} page(s), {perSheet} to a sheet",
            $"{done}. The document now has {now} pages. The user can undo it, and keeps it by saving the PDF.");

        static string Printed(PdfBookletCut cut) => cut switch
        {
            PdfBookletCut.Stacked => "two to each paper, one above the other. Print them double-sided, flipping on the long edge, cut the pile across, lay the top half on the bottom half, and fold: one booklet",
            PdfBookletCut.Copies  => "each printed twice to a paper, one above the other. Print them double-sided, flipping on the long edge, and cut the pile across: each half folds into a booklet",
            _                     => "two pages to a side. Print them double-sided, flipping on the short edge, and fold",
        };
    }

    /// <summary>
    /// The pages a sheet tool is asked to edit, as indices: those its <c>pages</c> names, or every page when it names none;
    /// null when it names one the document does not have.
    /// </summary>
    private IReadOnlyCollection<int>? Targets(JsonObject args)
    {
        var count = _session.PageCount;
        if (ReadNumbers(args, "pages") is not { Count: > 0 } asked) return Enumerable.Range(0, count).ToList();
        return asked.All(number => number >= 1 && number <= count) ? asked.Distinct().Order().Select(number => number - 1).ToList() : null;
    }

    private string NoSuchPage(JsonObject args) =>
        $"{FileName} has no page {ReadNumbers(args, "pages")!.First(number => number < 1 || number > _session.PageCount)}; it has {_session.PageCount}.";

    /// <summary>A page edit made on the thread edits are made on; why it was refused, or null when it was made.</summary>
    private async Task<string?> EditPagesAsync(Func<Task> edit)
    {
        try
        {
            await _shell.RunOnUiAsync(async () =>
            {
                await edit();
                return true;
            });
            return null;
        }
        catch (PdfEditRefusedException refusal)
        {
            return PdfPagesPanel.Refusal(refusal);
        }
        catch (ArgumentException wrong)
        {
            return wrong.Message;
        }
    }

    /// <summary>Where an image is drawn on its page, in points from the page's top left, as the assistant is told it.</summary>
    private static string Placement(PdfPlacedPicture image) => string.Create(CultureInfo.InvariantCulture,
        $"drawn {image.Bounds.Width:0}×{image.Bounds.Height:0} pt at {image.Bounds.X:0}, {image.Bounds.Y:0} pt from the page's top left");

    /// <summary>A page's editable images, one to a line, numbered as <c>pdf_edit_image</c> takes them.</summary>
    private static string Described(IReadOnlyList<PdfPlacedPicture> drawn) =>
        string.Join("\n", drawn.Select((image, at) => $"{at + 1}: {Placement(image)}"));

    private static double? ReadNumber(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is null) return null;
        try { return node.GetValue<double>(); }
        catch
        {
            return double.TryParse(node.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        }
    }

    private static string? ReadText(JsonObject args, string name) =>
        args.TryGetPropertyValue(name, out var node) && node is not null ? node.ToString().Trim().ToLowerInvariant() : null;

    private static bool? ReadFlag(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is null) return null;
        try { return node.GetValue<bool>(); }
        catch
        {
            return bool.TryParse(node.ToString(), out var parsed) ? parsed : null;
        }
    }

    private static IReadOnlyList<int>? ReadNumbers(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is not JsonArray items) return null;
        var numbers = new List<int>();
        foreach (var item in items)
            if (item is not null && double.TryParse(item.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                numbers.Add((int)number);
        return numbers;
    }

    private ToolResult Unreadable()
        => ToolResult.Error($"Nexaflow couldn't read {FileName} — it may be damaged, or protected with a "
                          + "password. The on-screen view may still render it.");

    private static int? ReadInt(JsonObject args, string name)
    {
        if (!args.TryGetPropertyValue(name, out var node) || node is null) return null;
        try { return (int)node.GetValue<double>(); }
        catch
        {
            return int.TryParse(node.ToString(), out var parsed) ? parsed : null;
        }
    }

    private static string MimeFor(string extension) => extension switch
    {
        ".jpg" => "image/jpeg",
        ".jp2" => "image/jp2",
        _      => "image/png",
    };

    // ── Teardown ──────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _cts.Cancel(); } catch { }
        DropConversionOffer();
        PagesPanel.Dispose();
        PublishImages();   // withdrawn, now the tab is closing: published again it is not
        _session.Dispose();
        _cts.Dispose();

        DeleteTempCopy();
    }

    /// <summary>Only a copy we made ourselves — never the user's file.</summary>
    [LocalDiskOnly("the copy of a PDF in an archive made for the default PDF application")]
    private void DeleteTempCopy()
    {
        if (_tempCopy is not null)
            try { File.Delete(_tempCopy); } catch { }
    }

    // ── Finding text ──────────────────────────────────────────────────────

    /// <summary>The next hit of <see cref="FindText"/>, searching the document first when the text changed.</summary>
    [RelayCommand]
    private void FindNext() => FindStep(forward: true);

    /// <summary>The previous hit of <see cref="FindText"/>, searching the document first when the text changed.</summary>
    [RelayCommand]
    private void FindPrevious() => FindStep(forward: false);

    private void FindStep(bool forward)
    {
        var query = FindText.Trim();
        if (query.Length == 0 || !_opened || FindInPages is null)
        {
            ClearFind();
            return;
        }

        if (!string.Equals(query, _foundFor, StringComparison.Ordinal))
        {
            FindAll(query);
            return;
        }

        if (_foundCount == 0 || StepFound is not { } step) return;
        FindStatus = Str.Format("Pdf.Find.ResultFormat", step(forward ? 1 : -1) + 1, _foundCount);
    }

    /// <summary>
    /// Every place the pages say <paramref name="query"/> — where it is drawn, as the reader reads it — found by the text surface, the
    /// one looked at the nearest on or after the page being read.
    /// </summary>
    private void FindAll(string query)
    {
        if (FindInPages is not { } find) return;

        _foundFor = query;
        var (count, at) = find(query);
        _foundCount = count;
        FindStatus = count == 0 ? Str.Get("Pdf.Find.None") : Str.Format("Pdf.Find.ResultFormat", at + 1, count);
    }

    /// <summary>Drops the search and its hits.</summary>
    [RelayCommand]
    private void ClearFind()
    {
        _foundFor = string.Empty;
        _foundCount = 0;
        StopFinding?.Invoke();
        FindStatus = string.Empty;
    }

    // ── Printing ──────────────────────────────────────────────────────────

    /// <summary>The platform's printer; none where the page is made without one, when there is nothing to print with.</summary>
    private readonly IPrinting? _printing;

    /// <summary>Whether there is a printer to print with.</summary>
    public bool CanPrint => _printing is not null;

    /// <summary>
    /// The document as its page shows it, as something to print — handed in by the view, whose surface the engine lays it for paper through, a
    /// page to a sheet; null where nothing shows it.
    /// </summary>
    public Func<IPrintable>? Printable { get; set; }

    /// <summary>
    /// The document through the printer, as its page shows it: each page laid by the engine as the reader's are, centred on its sheet as large as
    /// fits; a print still going when the tab closes is abandoned with it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPrint))]
    private async Task PrintAsync()
    {
        if (_printing is null || !_opened || Printable is not { } printable) return;

        var outcome = await _printing.PrintAsync(printable(), _cts.Token);
        if (outcome is { End: PrintEnd.Failed, Why: { } why }) ShowPrintFailure(why);
    }
}
