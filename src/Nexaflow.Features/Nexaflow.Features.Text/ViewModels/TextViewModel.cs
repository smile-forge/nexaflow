using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Text.ClientTools;
using Nexaflow.Features.Text.Model;
using Nexaflow.Features.Text.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Text.ViewModels;

/// <summary>
/// The Text page: a file of any length (<see cref="TextFile"/>) shown through one view of it (<see cref="Editor"/>), with the toolbar's
/// toggles, the find bar, the split panel, the status bar and the page's place in the shell. Opening it costs a screen, a search reads it a
/// line at a time, and what is written is held over the file's own characters until it is saved, every step of it to take back.
/// <para>
/// <strong>Read, then edited.</strong> It is read while other programs may write it, and read again when they do; switched to editing it is
/// kept as it was read — read again first, where it changed meanwhile — so other programs may go on writing it, which the page says without
/// reading it again, and a save over what they wrote asks first. Stopping editing reads it as it then is.
/// </para>
/// </summary>
public sealed partial class TextViewModel : ObservableObject, IDisposable, IPageViewModel, IContextPreview, ISearchable, ILoadsWhenUsed, IEditedPage
{
    // ── File info ─────────────────────────────────────────────────────────────

    [ObservableProperty] private string _filePath    = string.Empty;
    [ObservableProperty] private string _fileName    = string.Empty;
    [ObservableProperty] private string _fileSizeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinesText), nameof(GoToLinePrompt))]
    private int _lineCount;

    /// <summary>How many lines the file comes to, as the status bar says it.</summary>
    public string LinesText => Str.Format("Text.Viewer.Status.LinesFormat", LineCount);

    /// <summary>Whether the file is too long for one document, and is shown through a window onto it that moves as the reader does.</summary>
    [ObservableProperty] private bool _isLargeFile;

    /// <summary>What the first line of the document is numbered — one, or the line of the file a window onto it starts at.</summary>
    [ObservableProperty] private long _firstLineNumber = 1;

    /// <summary>Where the caret stands, as the status bar says it: its line of the whole file and its column, both from one.</summary>
    [ObservableProperty] private string _caretText = string.Empty;

    // ── The document and its view ────────────────────────────────────────────

    /// <summary>The file, read, held, written and gone through a line at a time.</summary>
    private readonly TextFile _text;

    /// <summary>The file as it is written in — over its blocks on disk, or the window onto it.</summary>
    public EditedDocument Document => _text.Document;

    /// <summary>This page's view of <see cref="Document"/>: the caret, what is picked out, what a search marks and which lines are on screen.</summary>
    public ContentEditor Editor => _text.Editor;

    /// <summary>What the surface reads the file as: plain text, its lines as written.</summary>
    public string WrittenIn => TextParser.Language;

    // ── Editing ─────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly), nameof(CanChangeEncoding))]
    private bool _isEditing;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isDirty;

    /// <summary>True while a save runs — the document is held read-only meanwhile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    private bool _isBusy;

    /// <summary>Whether the surface takes no writing: outside editing, and while a save runs.</summary>
    public bool IsReadOnly => !IsEditing || IsBusy;

    /// <summary>Whether the encoding can be changed — not while editing, when reading the file again would lose what was written.</summary>
    public bool CanChangeEncoding => !IsEditing;

    /// <summary>Raised whenever <see cref="IsDirty"/> changes, so the page registration can mark the tab.</summary>
    public event Action<bool>? DirtyChanged;

    // ── Encoding ──────────────────────────────────────────────────────────────

    [ObservableProperty] private EncodingOption _selectedEncoding;
    public List<EncodingOption> AvailableEncodings { get; } =
    [
        new("UTF-8",          Encoding.UTF8),
        new("UTF-16 LE",      Encoding.Unicode),
        new("UTF-16 BE",      Encoding.BigEndianUnicode),
        new("Latin-1",        Encoding.Latin1),
        new("System Default", Encoding.Default) { Label = Str.Get("Text.Viewer.Encoding.SystemDefault") },
    ];

    // ── Display toggles ───────────────────────────────────────────────────────

    [ObservableProperty] private bool _showLineNumbers = true;
    [ObservableProperty] private bool _wordWrap;

    /// <summary>This tab's zoom over the shell's text size, which the surface is set at.</summary>
    public TextZoom Zoom { get; } = new();

    // ── Going to a line ───────────────────────────────────────────────────────

    /// <summary>The line number written in the go-to-line box.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoToLineCommand))]
    [NotifyPropertyChangedFor(nameof(CanGoToLine))]
    private string _goToLineText = string.Empty;

    /// <summary>What the go-to-line box asks for: a line from one to the last.</summary>
    public string GoToLinePrompt => Str.Format("Text.Viewer.GoToLine.PromptFormat", Math.Max(1, LineCount));

    /// <summary>Raised when the go-to-line box is asked for, so the view can open it with the caret in it.</summary>
    public event Action? GoToLineRequested;

    // ── Monitoring ────────────────────────────────────────────────────────────

    [ObservableProperty] private bool _isMonitoring = true;
    [ObservableProperty] private string _fileChangedMessage = string.Empty;
    [ObservableProperty] private bool _fileChangedBannerVisible;

    // ── File splitting ────────────────────────────────────────────────────────

    [ObservableProperty] private bool             _isSplitPanelOpen;
    [ObservableProperty] private SplitModeOption  _selectedSplitMode;
    [ObservableProperty] private string           _splitValue;
    [ObservableProperty] private string           _splitValueHint;

    public IReadOnlyList<SplitModeOption> SplitModes { get; } =
    [
        new(SplitMode.ByLineCount, Str.Get("Text.Viewer.Split.ByLineCount")),
        new(SplitMode.BySize,      Str.Get("Text.Viewer.Split.BySize")),
        new(SplitMode.ByRegex,     Str.Get("Text.Viewer.Split.ByRegex")),
    ];

    // ── What it stands over ───────────────────────────────────────────────────

    private readonly IShellServices _shell;

    /// <summary>The runtime's file system, which names the file and splits it.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>Whether the reader chose the encoding, so the file is read in it rather than in what its first bytes suggest.</summary>
    private bool _encodingChosen;

    /// <summary>True while the encoding selector is being set to what the file was found in, which is no choice of the reader's.</summary>
    private bool _applyingEncoding;

    /// <summary>The first read of the file, started when the page is first shown and not again.</summary>
    private Task? _loading;

    /// <summary>What the page waits on time with: the find bar's pause and the file-changed banner's showing.</summary>
    private readonly TimeProvider _time;

    /// <summary>How long the file-changed banner shows, at the least.</summary>
    private static readonly TimeSpan BannerShown = TimeSpan.FromSeconds(3);

    /// <summary>The last read of the file started — the first, or one again after a change on disk or of encoding.</summary>
    private Task _reading = Task.CompletedTask;

    /// <summary>The last search typing in the find bar started, once typing paused.</summary>
    private Task _finding = Task.CompletedTask;

    /// <summary>Done once what the page started on its own is: the file read or read again, and the search typing started.</summary>
    internal Task Settled => Task.WhenAll(_reading, _finding);

    private IFileWatch? _watch;
    
    /// <summary>Whether a read of the file has ended, whatever came of it.</summary>
    private bool _read;

    private bool _disposed;

    public TextViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs) : this(filePath, shell, vfs, ContentFileWindow.DefaultSize)
    {
    }

    /// <param name="windowSize">How many characters a window onto a file too long for one document holds — smaller, for a test.</param>
    /// <param name="time">What the page waits on time with — a clock a test moves, for one.</param>
    /// <param name="copyRoom">How many bytes a copy of the file kept for an edit may take — none, for a test of one too long to copy.</param>
    internal TextViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs, int windowSize, TimeProvider? time = null, long? copyRoom = null)
    {
        _time  = time ?? TimeProvider.System;
        _shell = shell;
        _vfs   = vfs;
        _text  = new TextFile(filePath, vfs, windowSize, copyRoom);
        _selectedEncoding  = AvailableEncodings[0];
        _selectedSplitMode = SplitModes[0];
        (_splitValueHint, _splitValue) = Starting(_selectedSplitMode.Mode);
        FilePath = filePath;
        FileName = vfs.GetDisplayName(filePath);

        Document.Changed += OnDocumentChanged;
        Document.PropertyChanged += OnDocumentPropertyChanged;
        Editor.CaretMoved += OnCaretMoved;
        _find = new FileFind(_text.Shown, Editor.Found);
        _find.Changed += OnFindChanged;
        Recounted();
    }

    partial void OnIsDirtyChanged(bool value) => DirtyChanged?.Invoke(value);

    private void OnDocumentChanged(object? sender, ContentSourceChange change) => Recounted();

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(EditedDocument.IsDirty)) IsDirty = Document.IsDirty;
    }

    private void OnCaretMoved(object? sender, EventArgs e) => Placed();

    /// <summary>How many lines the file comes to, and what the first one shown is numbered, said again after any change.</summary>
    private void Recounted()
    {
        LineCount = (int)Math.Min(int.MaxValue, _text.LineCount);
        FirstLineNumber = _text.FirstLineNumber;
        Placed();
    }

    /// <summary>Where the caret stands, said again.</summary>
    private void Placed()
    {
        var (line, column) = _text.CaretPlace();
        CaretText = Str.Format("Text.Viewer.Status.CaretFormat", line.ToString("N0", CultureInfo.CurrentCulture), column.ToString("N0", CultureInfo.CurrentCulture));
    }

    // ── Loading ───────────────────────────────────────────────────────────────

    /// <summary>Reads the file the first time the page is shown; showing it again — moved to another pane or window — reads nothing.</summary>
    public Task EnsureLoadedAsync()
    {
        if (_loading is null) _reading = _loading = LoadAsync(CancellationToken.None);
        return _loading;
    }

    public Task LoadAsync(CancellationToken ct) => LoadAsync(keep: null, ct);

    /// <summary>
    /// Reads the file in place of whatever was shown — the caret and the top of the page stood on the lines of the file they stood on, where
    /// <paramref name="keep"/> says.
    /// </summary>
    private async Task LoadAsync((long Caret, long Top)? keep, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(FilePath)) return;

        try
        {
            var chosen = _encodingChosen ? SelectedEncoding.Encoding : null;
            var (size, encoding) = await _text.ReadAsync(chosen, keep, ct);
            FileSizeText = SizeFormatter.FormatBytes(size);

            if (!_encodingChosen) SyncEncodingSelection(encoding);
            Shown();
            if (IsMonitoring) StartMonitoring();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _text.ShowUnread(Str.Format("Text.Viewer.Status.LoadFailedFormat", ex.Message));
            Shown();
        }
    }

    /// <summary>What the page says of the file shown, said again once another is.</summary>
    private void Shown()
    {
        IsLargeFile = _text.IsWindowed;
        IsDirty = Document.IsDirty;
        Recounted();

        if (_read) return;
        _read = true;
        OnPropertyChanged(nameof(IsContextReady));
    }

    /// <summary>Reflects the encoding the file was found in in the selector, without reading it again.</summary>
    private void SyncEncodingSelection(Encoding found)
    {
        var option = AvailableEncodings.Find(each => each.Encoding.CodePage == found.CodePage);
        if (option is null || ReferenceEquals(option, SelectedEncoding)) return;

        _applyingEncoding = true;
        SelectedEncoding = option;
        _applyingEncoding = false;
    }

    // ── Editing toggle ───────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task ToggleEditing()
    {
        if (IsEditing)
        {
            if (IsDirty && !await _shell.ConfirmAsync(Str.Get("Text.Viewer.Edit.DiscardTitle"), Str.Get("Text.Viewer.Edit.DiscardAsk"))) return;

            // Read again: what was written and not kept goes, and so does what the file was kept as — and any change made to it meanwhile is read.
            IsEditing = false;
            FileChangedBannerVisible = false;
            await ReloadAsync();
            if (_watch is not null) _watch.Enabled = IsMonitoring;
            return;
        }

        await EnsureEditingAsync();
    }

    /// <summary>
    /// Starts editing, where it has not started: the file kept as it was read (<see cref="TextFile.KeepForEditAsync"/>) — read again first, where
    /// it changed since it was read — so other programs may go on writing it, which the page says, and a save over what they wrote asks first;
    /// and false, with the reader told why, where another program is writing it, so it cannot be kept as one moment has it.
    /// </summary>
    internal async Task<bool> EnsureEditingAsync()
    {
        if (IsEditing) return true;

        var kept = await _text.KeepForEditAsync();
        if (kept == ContentFileHold.Changed)
        {
            await ReloadAsync();
            kept = await _text.KeepForEditAsync();
        }

        if (kept is not (ContentFileHold.Copied or ContentFileHold.Held))
        {
            _shell.ShowError(Str.Format("Text.Viewer.Edit.WrittenElsewhere", FileName));
            return false;
        }

        IsEditing = true;
        return true;
    }

    // ── Save ─────────────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(IsDirty))]
    private async Task Save()
    {
        if (!IsDirty) return;

        try
        {
            IsBusy = true;
            if (_watch is not null) _watch.Enabled = false;

            long? size;
            try { size = await _text.SaveAsync(SelectedEncoding.Encoding, keep: IsEditing); }
            catch (FileChangedSinceReadException)
            {
                // Another program wrote the file while it was edited: what it wrote is lost to this save, so the reader says so first. What the
                // reader wrote over is kept apart from the file, so their whole version is there to write.
                if (!await _shell.ConfirmAsync(Str.Get("Text.Viewer.Save.ChangedTitle"), Str.Format("Text.Viewer.Save.ChangedAskFormat", FileName))) return;
                size = await _text.SaveAsync(SelectedEncoding.Encoding, keep: IsEditing, overChanges: true);
            }

            if (size is { } bytes) FileSizeText = SizeFormatter.FormatBytes(bytes);
            FileChangedBannerVisible = false;
            _shell.ShowNotification(Str.Format("Text.Viewer.Save.SavedFormat", FileName));
        }
        catch (FileInUseException)
        {
            _shell.ShowError(Str.Format("Text.Viewer.Save.InUseFormat", FileName));
        }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Text.Viewer.Save.FailedFormat", FileName, ex.Message));
        }
        finally
        {
            IsBusy = false;
            if (_watch is not null) _watch.Enabled = IsMonitoring;
        }
    }

    // ── Reload (encoding change / monitor / leaving editing) ──────────────────────

    /// <summary>Reads the file again, the caret and the page kept on the lines they stood on, and the search run again where one is showing.</summary>
    private async Task ReloadAsync()
    {
        await LoadAsync(_text.Place(), CancellationToken.None);
        if (IsSearchActive) await ReRunSearchAsync();
    }

    partial void OnSelectedEncodingChanged(EncodingOption value)
    {
        if (_applyingEncoding || IsEditing) return; // set to what the file was found in, or locked while editing
        _encodingChosen = true;
        _reading = ReloadAsync();
    }

    // ── File monitoring ───────────────────────────────────────────────────────

    private void StartMonitoring()
    {
        // Started once the file is loaded, so it is there; the shell watches it wherever it is.
        _watch?.Dispose();
        _watch = _shell.WatchFile(FilePath, OnFileChanged);
        if (IsBusy) _watch.Enabled = false;
    }

    private void OnFileChanged()
    {
        if (IsBusy || !_text.DiffersOnDisk) return; // a save of ours is no change

        if (IsEditing)
        {
            // What is edited was kept as it was read, so nothing is read again under it: the change is said, and a save over it asks first.
            FileChangedMessage       = Str.Get("Text.Viewer.Status.ChangedWhileEditing");
            FileChangedBannerVisible = true;
            return;
        }

        _reading = ShowChangedOnDiskAsync();
    }

    /// <summary>
    /// Says the file changed on disk and reads it again — the saying kept up for <see cref="BannerShown"/> from the change, and until the
    /// reading is done where that takes longer.
    /// </summary>
    private async Task ShowChangedOnDiskAsync()
    {
        FileChangedMessage       = Str.Get("Text.Viewer.Status.ChangedOnDisk");
        FileChangedBannerVisible = true;

        var shown = Task.Delay(BannerShown, _time);
        await ReloadAsync();
        await shown;

        FileChangedBannerVisible = false;
    }

    [RelayCommand]
    private void ToggleMonitoring()
    {
        IsMonitoring = !IsMonitoring;
        if (IsMonitoring)
            StartMonitoring();
        else
        {
            _watch?.Dispose();
            _watch = null;
        }
    }

    // ── File splitting ──────────────────────────────────────────────────────────

    /// <summary>What the split value means for <paramref name="mode"/>, and the value it starts with.</summary>
    private static (string Hint, string Value) Starting(SplitMode mode)
    {
        var (hintKey, value) = SplitPlan.Starting(mode);
        return (Str.Get(hintKey), value);
    }

    partial void OnSelectedSplitModeChanged(SplitModeOption value) => (SplitValueHint, SplitValue) = Starting(value.Mode);

    [RelayCommand]
    private void ToggleSplitPanel() => IsSplitPanelOpen = !IsSplitPanelOpen;

    [RelayCommand]
    private async Task Split()
    {
        if (string.IsNullOrEmpty(FilePath) || !await _vfs.ExistsAsync(FilePath)) return;

        if (!SplitPlan.TryRead(SelectedSplitMode.Mode, SplitValue, out var options, out var problemKey))
        {
            _shell.ShowError(Str.Get(problemKey));
            return;
        }

        IsSplitPanelOpen = false;
        var task = new SplitFileBackgroundTask(_vfs, FilePath, options);
        _shell.QueueBackgroundTask(task, ok =>
        {
            if (ok && task.Result is { OutputFiles.Count: > 0 } r)
                _shell.ShowNotification(Str.Format("Text.Viewer.Split.DoneFormat", FileName, r.OutputFiles.Count));
            else if (ok)
                _shell.ShowNotification(Str.Format("Text.Viewer.Split.EmptyFormat", FileName));
        });
    }

    // ── Going to a line ───────────────────────────────────────────────────────

    /// <summary>Asks for the line to go to: the box emptied, and the view told to open it.</summary>
    [RelayCommand]
    private void AskGoToLine()
    {
        GoToLineText = string.Empty;
        GoToLineRequested?.Invoke();
    }

    /// <summary>The line written in the go-to-line box, from one — a line past the last is the last — or null where it names none.</summary>
    private long? AskedLine =>
        long.TryParse(GoToLineText.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var line) && line >= 1
            ? Math.Min(line, Math.Max(1, _text.LineCount))
            : null;

    /// <summary>Whether the go-to-line box names a line there is to go to.</summary>
    public bool CanGoToLine => AskedLine is not null;

    /// <summary>Goes to the line written in the go-to-line box, centred on the page, the caret at its start.</summary>
    [RelayCommand(CanExecute = nameof(CanGoToLine))]
    private void GoToLine()
    {
        if (AskedLine is not { } line) return;
        _text.Shown.GoToLine(line - 1, ShownPlace.Centre);
        GoToLineText = string.Empty;
    }

    // ── IPageViewModel ────────────────────────────────────────────────────────

    public string GetContext()
    {
        var fileName = _vfs.GetDisplayName(FilePath);
        var dirty    = IsDirty ? " (unsaved edits)" : IsEditing ? " (editing)" : string.Empty;
        var (first, lines) = _text.Shown.ShownLines();

        var numbered = new StringBuilder();
        for (var at = 0; at < lines.Count; at++)
            numbered.Append(first + at).Append('\t').Append(lines[at]).Append('\n');

        return $"Text file: '{fileName}' at '{FilePath}'{dirty}\n" +
               $"Encoding: {SelectedEncoding.Name}. Total lines: {LineCount}.\n" +
               $"Showing lines {first}-{first + Math.Max(0, lines.Count - 1)} of {LineCount}:\n{numbered}";
    }

    /// <summary>False until the file has been read — or found unreadable — so the model is never told of the empty document the page
    /// starts with.</summary>
    public bool IsContextReady => _read || string.IsNullOrEmpty(FilePath);

    public IReadOnlyList<IClientTool> GetClientTools() => [.. TextEditorTools.For(this), .. TextViewTools.For(this)];

    public IContext? GetContextObject()
    {
        if (string.IsNullOrEmpty(FilePath)) return null;
        var dir = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrEmpty(dir)) return null;
        return new FileSystemContext
        {
            RootPath      = dir,
            CurrentPath   = dir,
            SelectedItems = [FilePath]
        };
    }

    /// <summary>The file this page's tools act within — disambiguates two Text tabs on different files when
    /// both are pinned into one conversation (so their identically-named tools don't collapse first-wins).</summary>
    public string? GetSecurityContext() => string.IsNullOrEmpty(FilePath) ? null : FilePath;

    /// <summary>The file this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    /// <summary>A compact, read-only preview for the conversation's context panel: the file name, a meta line, and the start of what is
    /// written. Built fresh each time — it never re-hosts the live editor.</summary>
    public object CreateContextPreview()
    {
        var lines = LineCount == 1
            ? Str.Format("Text.Viewer.Preview.LineOne", LineCount)
            : Str.Format("Text.Viewer.Preview.LineMany", LineCount);
        var state = IsDirty ? Str.Get("Text.Viewer.Preview.Unsaved")
                  : IsEditing ? Str.Get("Text.Viewer.Preview.Editing")
                  : null;
        var meta = state is null
            ? $"{lines} · {SelectedEncoding.Label}"
            : $"{lines} · {SelectedEncoding.Label} · {state}";
        const int cap = 8000;
        var document = Document.Current;
        var body = document.Length > cap ? document.Slice(0, cap) + "\n" + Str.Get("Text.Viewer.Preview.Truncated") : document.ToString();
        return new TextContextPreview(meta, body);
    }

    public string? GetAiSystemPromptGuidance() =>
        "This is a text file viewer/editor. Use read_lines to page through the file, find_text to search " +
        "(results reflect unsaved edits). To change the file, use edit_lines, replace_in_range or " +
        "replace_all (these require approval), then save_file to persist.";

    // ── Dispose ───────────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _findDebounceCts?.Cancel();
        _watch?.Dispose();
        _find.Changed -= OnFindChanged;
        _find.Dispose();
        Editor.CaretMoved -= OnCaretMoved;
        Document.Changed -= OnDocumentChanged;
        Document.PropertyChanged -= OnDocumentPropertyChanged;
        _text.Dispose();
    }

    /// <summary>Puts the text the page shows on the clipboard; false while another application holds it open.</summary>
    public Task<bool> CopyVisibleTextAsync() =>
        _shell.Clipboard.WriteAsync(ComposedPayload.OfText(string.Join("\n", _text.Shown.ShownLines().Lines)));

    /// <inheritdoc/>
    public bool HoldsUnsavedEdits => IsDirty;

    /// <inheritdoc/>
    public async Task<bool> SaveEditsAsync(CancellationToken ct)
    {
        await SaveFromToolAsync();
        return !IsDirty;
    }

    /// <summary>Goes to <paramref name="line"/> as a line written in the go-to-line box is gone to; false where it names no line there is.</summary>
    internal bool TryGoToLine(long line)
    {
        GoToLineText = line.ToString(CultureInfo.CurrentCulture);
        if (!GoToLineCommand.CanExecute(null)) return false;
        GoToLineCommand.Execute(null);
        return true;
    }

    /// <summary>Splits the file as the split panel does with <paramref name="mode"/> and <paramref name="value"/> written in it; false where the file is not there.</summary>
    internal async Task<bool> StartSplitAsync(SplitMode mode, string value)
    {
        if (string.IsNullOrEmpty(FilePath) || !await _vfs.ExistsAsync(FilePath)) return false;
        SelectedSplitMode = SplitModes.First(option => option.Mode == mode);
        SplitValue = value;
        await SplitCommand.ExecuteAsync(null);
        return true;
    }
}
