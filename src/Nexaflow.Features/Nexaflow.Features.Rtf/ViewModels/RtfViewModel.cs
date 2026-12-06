using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Rtf.ClientTools;
using Nexaflow.Features.Rtf.Model;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Rtf.ViewModels;

/// <summary>
/// The rich-text page's view-model. Stands over the <see cref="RtfDocument"/> the file was last read as — read off the UI thread — and says
/// what the page shows of it: the RTF the surface draws, the counts in the footer, or why there is nothing to draw. A change to the file on
/// disk is read again, so the page shows the document as it now stands.
/// </summary>
public sealed partial class RtfViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IShellServices _shell;

    /// <summary>The runtime's file system the document is read through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>Where the document is printed; none where the app has no printing to offer.</summary>
    private readonly IPrinting? _printing;

    private IFileWatch? _watch;
    private bool _disposed;

    public RtfViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs, IPrinting? printing = null)
    {
        FilePath = filePath;
        _shell = shell;
        _vfs   = vfs;
        _printing = printing;
        Pictures = new DocumentPictures(vfs, BaseDirectory);
    }

    public string FilePath { get; }
    public string FileName => _vfs.GetDisplayName(FilePath);

    /// <summary>The language the surface reads the document in.</summary>
    public string Language => RtfParser.Language;

    /// <summary>Where a link written relative to the document leads from.</summary>
    public string? BaseDirectory => Path.GetDirectoryName(FilePath) is { Length: > 0 } folder ? folder : null;

    /// <summary>The pictures the document links to, read beside it.</summary>
    public IContentPictures Pictures { get; }

    /// <summary>This tab's zoom over the shell's text size; the document's own sizes are in proportion to it.</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>The document as it was last read — nothing, until it has been.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Document), nameof(Words), nameof(WordCount), nameof(ParagraphCount))]
    private RtfDocument _content = RtfDocument.Empty;

    /// <summary>The document as RTF, exactly as the file holds it — what the surface draws. Empty while there is none to draw.</summary>
    public string Document => HasError ? string.Empty : Content.Source;

    /// <summary>The words the document draws, a paragraph to a line and a table's cells a tab apart.</summary>
    public string Words => Content.Words;

    public int WordCount => Content.WordCount;
    public int ParagraphCount => Content.ParagraphCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    [NotifyCanExecuteChangedFor(nameof(PrintCommand))]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Document))]
    [NotifyCanExecuteChangedFor(nameof(PrintCommand))]
    private bool _hasError;

    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _fileSizeText = string.Empty;

    // ── Loading ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads the document, then watches its file — once: every call is answered by the one load, so the view's Loaded handler can ask for
    /// it each time the page is shown, and a caller can await the read the page started. The continuation runs on the caller's thread.
    /// </summary>
    public Task LoadAsync() => _loading ??= LoadOnceAsync();

    /// <summary>The one load <see cref="LoadAsync"/> answers with, once asked for.</summary>
    private Task? _loading;

    private async Task LoadOnceAsync()
    {
        try
        {
            await ReadAsync().ConfigureAwait(true);
        }
        finally
        {
            IsLoaded = true;   // releases the AI send gate even on failure
        }

        await WatchAsync();
    }

    /// <summary>Reads the document again, as it now stands on disk. A search shown over the old one is dropped with it.</summary>
    internal async Task ReloadAsync()
    {
        if (IsSearchActive) ClearSearch();
        await ReadAsync().ConfigureAwait(true);
    }

    private async Task ReadAsync()
    {
        try
        {
            var read = await Task.Run(() => RtfDocument.ReadAsync(_vfs, FilePath)).ConfigureAwait(true);

            FileSizeText = SizeFormatter.FormatBytes(read.Bytes);

            if (!read.IsRtf)
            {
                Content = RtfDocument.Empty;
                Fail(Str.Get("Rtf.Error.NotRtf"));
                return;
            }

            ErrorMessage = string.Empty;
            HasError = false;
            Content = read;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fail(Str.Format("Rtf.Error.UnreadableFormat", e.Message));
        }
    }

    private void Fail(string message)
    {
        ErrorMessage = message;
        HasError = true;
    }

    // ── The file on disk ──────────────────────────────────────────────────────

    private async Task WatchAsync()
    {
        if (_disposed || !await _vfs.ExistsAsync(FilePath)) return;

        _watch = _shell.WatchFile(FilePath, OnFileChanged);
    }

    private async void OnFileChanged()
    {
        if (_disposed) return;

        await ReloadAsync();
    }

    /// <summary>
    /// Whether the page is on screen. While it is not, changes to the file are held and coalesced, and read once it is back.
    /// </summary>
    internal void OnScreen(bool shown)
    {
        if (_watch is not null) _watch.Enabled = shown;
    }

    // ── Commands ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Follows a link out of the document: the shell routes it to whichever feature claims it — a web page to the browser, a path to the
    /// viewer for that kind of file — and nothing claiming it leaves it to open the way any other link does.
    /// </summary>
    public bool FollowLink(string url) => !string.IsNullOrWhiteSpace(url) && _shell.HandleObject(url);

    /// <summary>The document as the surface draws it, laid out for paper; the view hands it over, since only the surface can lay it.</summary>
    internal Func<IPrintable>? Printable { get; set; }

    /// <summary>Whether there is a document to print, and somewhere to print it.</summary>
    public bool CanPrint => _printing is not null && IsLoaded && !HasError;

    /// <summary>Prints the whole document, as it is drawn here, on the sheet the printer is given; says why when it could not.</summary>
    [RelayCommand(CanExecute = nameof(CanPrint))]
    private async Task PrintAsync()
    {
        if (_printing is null || Printable is not { } printable) return;

        var outcome = await _printing.PrintAsync(printable(), CancellationToken.None);
        if (outcome is { End: PrintEnd.Failed, Why: { } why }) _shell.ShowError(Str.Format("Rtf.Error.PrintFormat", why));
    }

    // ── IPageViewModel ────────────────────────────────────────────────────────

    public bool IsContextReady => IsLoaded;

    public string GetContext()
    {
        if (!IsLoaded) return $"Rich-text document \"{FileName}\": still loading…";
        if (HasError) return $"Rich-text document \"{FileName}\" at '{FilePath}': could not be shown — {ErrorMessage}";

        return $"Rich-text (RTF) document \"{FileName}\" at '{FilePath}', shown as it draws and read-only: " +
               $"{WordCount:N0} word(s) in {ParagraphCount:N0} paragraph(s), {FileSizeText}. " +
               "Its words are not in your context — read them with rtf_read_text.";
    }

    public IReadOnlyList<IClientTool> GetClientTools() => RtfTools.For(this);

    public string? GetSecurityContext() => FilePath;

    /// <summary>The document this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public IContext? GetContextObject()
    {
        if (BaseDirectory is not { } folder) return null;

        return new FileSystemContext
        {
            RootPath = folder,
            CurrentPath = folder,
            SelectedItems = [FilePath],
        };
    }

    public string? GetAiSystemPromptGuidance() =>
        "This page shows a rich-text (RTF) document as it is drawn, read-only. Read its words with rtf_read_text, a range " +
        "of paragraphs at a time for a long document, and search it to find where something is.";

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _watch?.Dispose();
        _watch = null;
        Printable = null;
        FindInDocument = null;
        StepDocument = null;
        ClearDocument = null;
        DocumentMarkPositions = null;
    }
}
