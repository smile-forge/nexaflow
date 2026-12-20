using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Logs.Model;
using Nexaflow.Features.Logs.Parsing;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using System.IO;
using System.Text;

namespace Nexaflow.Features.Logs.ViewModels;

/// <summary>
/// The log viewer: the log (<see cref="TailedLog"/>) shown read-only, opening on its live end however long it is, and kept up as the program
/// writing it adds to it — unless the reader pauses the tail — and followed there, unless the reader stops following. What is marked on the
/// lines (levels, the filter, a term, a search, the lines picked out) is worked out only for the lines on screen.
/// <para>
/// The file is read the first time the page is shown, and watched while it is on screen: a change while it is away waits until it is back.
/// </para>
/// </summary>
public sealed partial class LogViewModel : ObservableObject, IDisposable, IPageViewModel, IContextPreview, ILoadsWhenUsed
{
    /// <summary>How much of a long log's end is read before it is shown, the rest read in behind.</summary>
    private const int TailBytes = 4 * 1024 * 1024;

    // ── File ──────────────────────────────────────────────────────────────────

    [ObservableProperty] private string _filePath     = string.Empty;
    [ObservableProperty] private string _fileName     = string.Empty;
    [ObservableProperty] private string _fileSizeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinesText))]
    private int _lineCount;

    /// <summary>The number the document's first line has in the whole file: one, unless a window onto a long log stands further on.</summary>
    [ObservableProperty] private long _firstLineNumber = 1;

    /// <summary>How many lines the log comes to, as the status bar says it.</summary>
    public string LinesText => Str.Format("Logs.Status.LinesFormat", LineCount);

    // ── Document ──────────────────────────────────────────────────────────────

    /// <summary>The log read, and read on as it grows.</summary>
    private readonly TailedLog _log;

    /// <summary>The log as shown: the file's own characters, read over its blocks, never written in.</summary>
    public EditedDocument Document => _log.Document;

    /// <summary>The one view of it: the caret, what is picked out, where the page stands, and what is marked.</summary>
    public ContentEditor Editor => _log.Editor;

    /// <summary>The whole log in its own lines, with the window onto a long one kept round the reader.</summary>
    private ShownFile Shown => _log.Shown;

    /// <summary>What the log is read as: lines of text, coloured by the marks rather than a grammar.</summary>
    public string WrittenIn => TextParser.Language;

    /// <summary>This tab's zoom over the shell's text size.</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>Whether each line's number in the whole log stands beside it.</summary>
    [ObservableProperty] private bool _showLineNumbers = true;

    // ── Encoding ──────────────────────────────────────────────────────────────

    [ObservableProperty] private EncodingOption _selectedEncoding;
    public List<EncodingOption> AvailableEncodings { get; } =
    [
        new("UTF-8",          Encoding.UTF8),
        new("UTF-16 LE",      Encoding.Unicode),
        new("UTF-16 BE",      Encoding.BigEndianUnicode),
        new("Latin-1",        Encoding.Latin1),
        new(Str.Get("Logs.Encoding.SystemDefault"), Encoding.Default),
    ];

    /// <summary>Whether the reader chose the encoding, rather than it being what the file's first bytes said.</summary>
    private bool _encodingChosen;

    /// <summary>Whether the selector is being set to what the file was found in, which reads nothing again.</summary>
    private bool _applyingEncoding;

    /// <summary>The log read again in the encoding last chosen.</summary>
    private Task _reading = Task.CompletedTask;

    /// <summary>Completes when the log has been read again in the encoding last chosen.</summary>
    internal Task Settled => _reading;

    /// <summary>Runs <paramref name="change"/> on the UI thread, where the page's state is changed from.</summary>
    internal Task RunOnUiAsync(Action change) => _shell.RunOnUiAsync(change);

    // ── Parser ────────────────────────────────────────────────────────────────

    [ObservableProperty] private ILogParser _activeParser = new RawTextLogParser();

    // ── Loading ───────────────────────────────────────────────────────────────

    /// <summary>Whether only the end of the log is shown yet, the history before it still being read.</summary>
    [ObservableProperty] private bool _isLoadingHead;

    private CancellationTokenSource? _loadCts;

    /// <summary>The first read of the log, started the first time the page is shown.</summary>
    private Task? _firstRead;

    /// <summary>Whether a read of the log has come to an end, whatever it came to.</summary>
    private bool _read;

    /// <summary>Why the log could not be read, or null: what the assistant is told in place of the log's lines.</summary>
    private string? _loadFailure;

    /// <summary>Not before the log has been read once: its length, format and times would be told as nothing.</summary>
    public bool IsContextReady => _read || string.IsNullOrEmpty(FilePath);

    // ── Monitoring ────────────────────────────────────────────────────────────

    [ObservableProperty] private bool _isMonitoring    = true;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private bool _isAutoScrolling = true;
    private IFileWatch?             _watch;
    private readonly IShellServices _shell;

    /// <summary>The runtime's file system the log is read through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>Whether the page is on screen, which is when a change to the file is taken up; a page with no view to show it is.</summary>
    private bool _onScreen = true;

    /// <summary>Whether what was added is being taken up, and whether more was added meanwhile.</summary>
    private bool _growing, _growAgain;

    private bool _disposed;

    // ──────────────────────────────────────────────────────────────────────────

    public LogViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs) : this(filePath, shell, vfs, ContentFileWindow.DefaultSize, TailBytes)
    {
    }

    /// <summary>A log viewer that shows a log longer than <paramref name="windowSize"/> characters through a window, and one longer than
    /// <paramref name="tailBytes"/> bytes end first — sizes the tests make small, to show a short file the way a long one is.</summary>
    internal LogViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs, int windowSize, int tailBytes)
    {
        _shell = shell;
        _vfs   = vfs;
        _log   = new TailedLog(filePath, vfs, windowSize, tailBytes);
        _selectedEncoding = AvailableEncodings[0];
        FilePath = filePath;
        FileName = vfs.GetDisplayName(filePath);

        _find = new FileFind(Shown, Editor.Found, ShownPlace.Centre);
        _find.Changed += OnFindChanged;
        Lined();

        Document.Changed += (_, _) => Recounted();
    }

    /// <summary>How many lines the log comes to, and what the first one shown is numbered, said again after any change.</summary>
    private void Recounted()
    {
        LineCount = (int)Math.Min(int.MaxValue, _log.LineCount);
        FirstLineNumber = _log.FirstLineNumber;
    }

    // ── Loading ───────────────────────────────────────────────────────────────

    /// <summary>Reads the log the first time it is asked for — the first time the page is shown — and never again for being shown.</summary>
    public Task EnsureLoadedAsync() => _firstRead ??= LoadAsync(CancellationToken.None);

    /// <summary>Reads the log in place of whatever was shown, watches it, and reads in the history before its end where only that is shown.</summary>
    public async Task LoadAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(FilePath)) return;

        try
        {
            _loadCts?.Cancel();
            _loadCts = new CancellationTokenSource();
            var loading = _loadCts.Token;

        if (await _log.OpenAsync(_encodingChosen ? SelectedEncoding.Encoding : null, ct) is not { } opened)
            {
                if (!_disposed) _loadFailure = "there is no file at that path.";
                return;
            }

            _loadFailure = null;

            FileSizeText = SizeFormatter.FormatBytes(opened.Size);
            Opened(opened.Encoding, opened.Head);
            if (IsMonitoring) StartMonitoring();
            if (_log.IsReadingHistory) _ = ReadHistoryAsync(loading);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _loadFailure = ex.Message;
            _log.ShowFailure(Str.Format("Logs.Document.LoadFailedFormat", ex.Message));
            Opened(Encoding.UTF8, []);
        }
        finally
        {
            _read = true;
            OnPropertyChanged(nameof(IsContextReady));
        }
    }

    /// <summary>What is shown was read again, in <paramref name="encoding"/>, its first bytes <paramref name="head"/>: the page says so — and stands at the live end where following.</summary>
    private void Opened(Encoding encoding, byte[] head)
    {
        if (!_encodingChosen) SyncEncodingSelection(encoding);
        IsLoadingHead = _log.IsReadingHistory;
        _picked.Clear();
        Reselected();

        SelectParser(head);
        DetectTimestamps();
        Recounted();
        if (IsAutoScrolling) _log.ShowLiveEnd();
    }

    /// <summary>
    /// Reads the history before the end shown first, and puts it before it, the page left on the lines it stood on; lines picked out and what
    /// a search found move with the lines put before them. Then what was written meanwhile is taken up.
    /// </summary>
    private async Task ReadHistoryAsync(CancellationToken ct)
    {
        try
        {
            if (await _log.ReadHistoryAsync(ct) is not { } before || _disposed) return;

            MoveSelection(before);
            MoveSearch(before);
            IsLoadingHead = false;
            Recounted();
            if (HasTimestamps) ScanForTimeRange();
            await RescanSearchAsync();
            if (IsAutoScrolling) _log.ShowLiveEnd();

            // What was written while the history was read.
            if (!IsPaused) await TakeUpAsync();
        }
        catch (OperationCanceledException) { }
        // The log could not be read on, or the page let go of it meanwhile: the end shown stays what is shown.
        catch (Exception e) when (e is IOException or ObjectDisposedException) { IsLoadingHead = false; }
    }

    // ── Encoding ──────────────────────────────────────────────────────────────

    /// <summary>Reflects the encoding the log was found in in the selector, without reading it again.</summary>
    private void SyncEncodingSelection(Encoding found)
    {
        var option = AvailableEncodings.Find(each => each.Encoding.CodePage == found.CodePage);
        if (option is null || ReferenceEquals(option, SelectedEncoding)) return;

        _applyingEncoding = true;
        SelectedEncoding = option;
        _applyingEncoding = false;
    }

    partial void OnSelectedEncodingChanged(EncodingOption value)
    {
        if (_applyingEncoding) return;

        _encodingChosen = true;
        _reading = LoadAsync(CancellationToken.None);
    }

    // ── Parser selection ──────────────────────────────────────────────────────

    /// <summary>The parser the file's first bytes and the first line shown vote for.</summary>
    private void SelectParser(byte[] head)
    {
        var document = Document.Current;
        var (start, end) = document.LineAt(0);

        ActiveParser = LogParserRegistry.SelectParser(head.AsSpan(0, Math.Min(16, head.Length)), document.Slice(start, end - start));
    }

    // ── File monitoring ───────────────────────────────────────────────────────

    private void StartMonitoring()
    {
        // Started once the file is loaded, so it is there; the shell watches it wherever it is, holding what changes while the page is away.
        _watch?.Dispose();
        _watch = _shell.WatchFile(FilePath, OnFileChanged);
        if (!_onScreen && _watch is not null) _watch.Enabled = false;
    }

    /// <summary>
    /// The page came on screen, or went: while it is away a change to the file is held, and taken up — once, whatever changed meanwhile —
    /// when it is back.
    /// </summary>
    internal void OnScreen(bool shown)
    {
        _onScreen = shown;
        if (_watch is not null) _watch.Enabled = shown;
    }

    /// <summary>
    /// The watched log changed: its size said again, and — unless the tail is paused — what was appended taken up. A log that came to be
    /// shorter than what was read was rotated or cut, and is read again; so is one not read where it is, whose copy here is made again.
    /// </summary>
    private async void OnFileChanged()
    {
        if (!IsMonitoring || _disposed) return;

        long size;
        try   { if (await _vfs.GetEntryAsync(FilePath) is not { } changed) return; size = changed.Size; }
        catch { return; }

        FileSizeText = SizeFormatter.FormatBytes(size);

        if (_log.MustReadAgain(size))
        {
            await LoadAsync(CancellationToken.None);
            return;
        }

        if (!IsPaused) await TakeUpAsync();
    }

    /// <summary>
    /// Takes up what has been appended to the log since it was last read, and what is appended while it is — the search run again over the
    /// log as it now is, and the page followed to the live end where following.
    /// </summary>
    private async Task TakeUpAsync()
    {
        if (_growing)
        {
            _growAgain = true;
            return;
        }

        _growing = true;

        try
        {
            do
            {
                _growAgain = false;
                if (!await _log.TakeUpAsync() || _disposed) continue;

                await RescanSearchAsync();
                if (IsAutoScrolling) _log.ShowLiveEnd();
            }
            while (_growAgain && !_disposed);
        }
        // The log could not be read just now, or the page let go of it meanwhile: the next change tries again, where there is one.
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        finally
        {
            _growing = false;
        }
    }

    [RelayCommand]
    private void ToggleMonitoring()
    {
        IsMonitoring = !IsMonitoring;
        if (IsMonitoring) StartMonitoring();
        else { _watch?.Dispose(); _watch = null; }
    }

    partial void OnIsPausedChanged(bool value)
    {
        // Resuming takes up everything written while the tail was paused — held on disk meanwhile, not here.
        if (!value) _ = TakeUpAsync();
    }

    partial void OnIsAutoScrollingChanged(bool value)
    {
        // Following again goes to the live end at once, rather than waiting for the next line to land.
        if (value && !_disposed) _log.ShowLiveEnd();
    }

    // ── Dispose ───────────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _loadCts?.Cancel();
        _watch?.Dispose();
        _find.Changed -= OnFindChanged;
        _find.Dispose();
        _log.Dispose();
    }
}
