using System.ComponentModel;
using System.IO;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Code.Model;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Code.ViewModels;

/// <summary>
/// The "As Code" page: the file (<see cref="CodeFile"/>) shown through one <see cref="ContentEditor"/> — the caret, what is picked out, what a
/// search found and which lines are on screen are this page's, whatever draws them — with encoding/EOL-aware save, F5 reload, and a file watch
/// that reloads on an external change (asking first when there are unsaved edits) while ignoring the page's own writes; the text zoomed for
/// this tab; and beside it the code map (<c>CodeViewModel.Map.cs</c>), the command groups (<c>.Commands.cs</c>), the assistant's tools
/// (<c>.Tools.cs</c>) and the shell's <c>?</c> search (<c>.Search.cs</c>). A file past the editable ceiling is shown read-only over its blocks
/// on disk, never read whole.
/// </summary>
public sealed partial class CodeViewModel : ObservableObject, IPageViewModel, IContextPreview, IDisposable, ILoadsWhenUsed, IEditedPage
{
    /// <summary>How long the banner saying the file was read again stays up.</summary>
    private static readonly TimeSpan BannerShown = TimeSpan.FromSeconds(3);

    private readonly IShellServices _shell;

    /// <summary>The runtime's file system the file is read and saved through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>The file, apart from how it is shown.</summary>
    private readonly CodeFile _code;

    private readonly long _maxEditableBytes;

    /// <summary>What the page waits on time with — a clock a test moves, for one.</summary>
    private readonly TimeProvider _time;

    private IFileWatch? _watch;
    private Task? _loading;

    /// <summary>The file read again in the encoding last chosen: what a choice of encoding comes to once it is done.</summary>
    private Task _reading = Task.CompletedTask;

    /// <summary>Completes when the file has been read again in the encoding last chosen.</summary>
    internal Task Settled => _reading;
    private bool _disposed;

    /// <summary>True while the encoding selector is being synced to the encoding the file was found in, rather than chosen.</summary>
    private bool _applyingEncoding;

    /// <summary>Whether an encoding was chosen in the selector, so the file is read in it rather than in what its first bytes say.</summary>
    private bool _encodingChosen;

    /// <summary>The pictures a document shown as Markdown links to, read beside the file.</summary>
    public IContentPictures Pictures { get; }

    /// <summary>The file as it is written in: what is shown, saved, searched and handed to the assistant.</summary>
    public EditedDocument Document => _code.Document;

    /// <summary>This page's view of <see cref="Document"/>: its caret, what is picked out, what a search found, and which lines are on screen.</summary>
    public ContentEditor Editor => _code.Editor;

    /// <summary>What the file is written in, as the surface reads it: its grammar, or plain text where no grammar reads it.</summary>
    public string WrittenIn => _code.WrittenIn;

    /// <summary>True when no grammar reads the file: prose or data, where the line-reordering commands mean something.</summary>
    public bool IsPlainText => _code.Grammar is null;

    /// <summary>This tab's zoom over the shell's text size: Ctrl+wheel, Ctrl+± and the footer's chip.</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>False until the initial file load finishes (success OR failure). Gates the AI send so the
    /// model is never handed an empty pre-load document.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoaded;

    // ── File info ──────────────────────────────────────────────────────────────
    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private string _fileSizeText = string.Empty;

    [NotifyPropertyChangedFor(nameof(LinesText))]
    [ObservableProperty] private int _lineCount;

    /// <summary>How many lines the file comes to, as the footer says it.</summary>
    public string LinesText => Str.Format("Code.Editor.LineCount", LineCount);

    // ── Editor state ─────────────────────────────────────────────────────────────
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [ObservableProperty] private bool _isDirty;
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [ObservableProperty] private bool _isReadOnlyMode;
    [ObservableProperty] private string _readOnlyReason = string.Empty;

    [ObservableProperty] private bool _showLineNumbers = true;

    /// <summary>Whether spaces, tabs and line ends are shown as faint marks.</summary>
    [ObservableProperty] private bool _showWhitespace;

    /// <summary>The document's detected line terminator, shown in the footer (e.g. "LF", "CRLF", "Mixed").</summary>
    [ObservableProperty] private string _lineEndingLabel = string.Empty;

    // ── External-change banner ──────────────────────────────────────────────────
    [ObservableProperty] private string _bannerMessage = string.Empty;
    [ObservableProperty] private bool _bannerVisible;

    // ── Encoding (decode on load, encode on save) ────────────────────────────────
    [ObservableProperty] private EncodingOption _selectedEncoding;
    public List<EncodingOption> AvailableEncodings { get; } =
    [
        new("UTF-8",          new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)),
        new("UTF-8 with BOM", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), Str.Get("Code.Editor.Encoding.Utf8Bom")),
        new("UTF-16 LE",      Encoding.Unicode),
        new("UTF-16 BE",      Encoding.BigEndianUnicode),
        new("Latin-1",        Encoding.Latin1),
        new("System Default", Encoding.Default, Str.Get("Code.Editor.Encoding.SystemDefault")),
    ];

    // ── Line endings ─────────────────────────────────────────────────────────────
    [ObservableProperty] private LineEndingOption _selectedEol;
    public List<LineEndingOption> AvailableEols { get; } =
    [
        new("Preserve EOL", LineEnding.Preserve, Str.Get("Code.Editor.Eol.Preserve")),
        new("LF",           LineEnding.Lf),
        new("CRLF",         LineEnding.CrLf),
        new("CR",           LineEnding.Cr),
    ];

    /// <param name="filePath">The file, as the file system names it — empty, or one not yet there, for a new file.</param>
    /// <param name="shell">The shell the page reaches the user, the clipboard and the UI thread's timers through.</param>
    /// <param name="vfs">The file system the file is read and saved through.</param>
    /// <param name="maxEditableBytes">The editable ceiling: a file past it opens read-only over its blocks.</param>
    /// <param name="initialAst">A member to put the caret on once the map is first drawn — a cross-file member link's.</param>
    /// <param name="time">What the page waits on time with — a clock a test moves, for one.</param>
    public CodeViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs, long maxEditableBytes, string? initialAst = null,
                         TimeProvider? time = null)
    {
        _shell = shell;
        _vfs   = vfs;
        _time  = time ?? TimeProvider.System;
        _pendingAst = initialAst;
        _maxEditableBytes = maxEditableBytes;
        _selectedEncoding = AvailableEncodings[0];
        _selectedEol = AvailableEols[0];
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);

        _code = new CodeFile(filePath, vfs);
        Pictures = new DocumentPictures(vfs, _code.Folder);

        _find = new FileFind(_code.Shown, Editor.Found);
        _find.Changed += OnFindChanged;

        _mapping = shell.CreateUiDelay(MapPause, RegenerateIntelligence);

        Document.Changed += OnDocumentChanged;
        Document.PropertyChanged += OnDocumentPropertyChanged; // dirty = "differs from the saved state"
        Editor.SelectionChanged += OnEditorSelectionChanged;
        BuildCommands();
    }

    private void OnDocumentChanged(object? sender, ContentSourceChange change)
    {
        LineCount = Document.Current.LineCount;
        _mapping.Restart();
    }

    // Dirty follows the document, which compares what it holds with what was saved — so undoing every edit back to the saved state clears
    // the unsaved flag, where a plain "any edit ⇒ dirty" flag would stay stuck on.
    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(EditedDocument.IsDirty))
            IsDirty = Document.IsDirty;
    }

    /// <summary>Recomputes the footer line-ending indicator from the document — from its start, for a file read over its blocks.</summary>
    private void RecomputeLineEndingLabel()
    {
        LineEndingLabel = _code.LineEndings() switch
        {
            LineEndingKind.Lf    => "LF",
            LineEndingKind.CrLf  => "CRLF",
            LineEndingKind.Cr    => "CR",
            LineEndingKind.Mixed => Str.Get("Code.Editor.Eol.Mixed"),
            _                    => "—",
        };
    }

    // ── Loading ──────────────────────────────────────────────────────────────────

    /// <summary>Reads the file the first time the page is shown; showing it again — moved to another pane or window — reads nothing.</summary>
    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    /// <summary>
    /// Reads the file in place of whatever was shown — in the encoding chosen in the selector, or what its first bytes say until one is — and
    /// says what came of it: its size, whether it can be edited, and why not.
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        var wasWhole = _code.IsWhole;
        try
        {
            var read = await _code.ReadAsync(DecodingIn, _maxEditableBytes, ct);
            if (read.Shape is CodeFileShape.Missing) return; // a new file: empty, editable, watched once saved

            FileSizeText = SizeFormatter.FormatBytes(read.Size);
            (IsReadOnlyMode, ReadOnlyReason) = read.Shape switch
            {
                CodeFileShape.OverItsBlocks => (true, Str.Format("Code.Editor.TooLarge", FileSizeText)),
                CodeFileShape.TooLong       => (true, Str.Format("Code.Editor.TooLong", FileSizeText)),
                _                           => (false, string.Empty),
            };
            StartWatching();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // Whatever stopped the read — the file locked, unreadable, gone from under an archive — is said in the banner, and the page is
            // left read-only and empty rather than holding something that is not the file.
            IsReadOnlyMode = true;
            ReadOnlyReason = Str.Format("Code.Editor.CouldNotOpen", ex.Message);
            _code.ShowText(string.Empty);
        }
        finally
        {
            Shown(wasWhole);
            IsLoaded = true;
        }
    }

    /// <summary>What the page says of the file shown, said again once another is: its state, its commands, its line endings and its map.</summary>
    private void Shown(bool wasWhole)
    {
        IsDirty = Document.IsDirty;
        LineCount = Document.Current.LineCount;
        if (wasWhole != _code.IsWhole) BuildCommands(); // the commands come and go with whether the file is held whole
        RecomputeLineEndingLabel();

        // The map of the file as it opened, at once rather than a pause after.
        _mapping.Stop();
        RegenerateIntelligence();
    }

    /// <summary>The encoding the file is read in: the one chosen, or — until one is — what its first bytes say, shown in the selector.</summary>
    private Encoding DecodingIn(EncodingProbe probe)
    {
        if (!_encodingChosen) SyncEncodingSelection(probe);
        return SelectedEncoding.Encoding;
    }

    /// <summary>Reflects the detected encoding in the selector without triggering a re-read.</summary>
    private void SyncEncodingSelection(EncodingProbe probe)
    {
        var match = probe.Encoding switch
        {
            { CodePage: 1200 }  => "UTF-16 LE",
            { CodePage: 1201 }  => "UTF-16 BE",
            _ when probe.Encoding.Equals(Encoding.Latin1) => "Latin-1",
            _ when probe.HadBom => "UTF-8 with BOM",
            _                    => "UTF-8",
        };
        var option = AvailableEncodings.Find(e => e.Name == match);
        if (option is null) return;

        _applyingEncoding = true;
        SelectedEncoding = option;
        _applyingEncoding = false;
    }

    partial void OnSelectedEncodingChanged(EncodingOption value)
    {
        if (_applyingEncoding) return; // selector being synced to the detected encoding, not a user re-decode

        _encodingChosen = true;
        _reading = ReloadForEncodingAsync();
    }

    private async Task ReloadForEncodingAsync()
    {
        if (IsReadOnlyMode || string.IsNullOrEmpty(FilePath) || !await _vfs.ExistsAsync(FilePath)) return;
        if (IsDirty && !await _shell.ConfirmAsync(Str.Get("Code.Editor.ChangeEncoding"),
                Str.Get("Code.Editor.ChangeEncodingAsk")))
            return;
        await LoadAsync();
    }

    // ── Save ───────────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (IsReadOnlyMode || string.IsNullOrEmpty(FilePath) || !_code.IsWhole) return;
        try
        {
            if (await _code.SaveAsync(SelectedEncoding.Encoding, SelectedEol.Eol) is { } size) FileSizeText = SizeFormatter.FormatBytes(size);
            StartWatching(); // a brand-new file now exists to watch
        }
        catch (Exception ex)
        {
            // A save fails for as many reasons as there are places to save to — a locked file, a read-only folder, an archive that will not
            // take the entry back, a location gone offline — and every one of them is the user's to hear about, not the page's to end on.
            _shell.ShowError(Str.Format("Code.Editor.CouldNotSave", FileName, ex.Message));
        }
    }

    private bool CanSave() => IsDirty && !IsReadOnlyMode;

    // ── Reload (F5) ──────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task Refresh()
    {
        if (IsDirty && !await _shell.ConfirmAsync(Str.Get("Code.Editor.Reload"),
                Str.Get("Code.Editor.ReloadAsk")))
            return;
        await LoadAsync();
    }

    // ── File watching ────────────────────────────────────────────────────────────

    private void StartWatching()
    {
        // Called once the file is known to be there — after a load or a save — and the shell watches it wherever it is.
        if (_watch is not null || _disposed || string.IsNullOrEmpty(FilePath)) return;
        _watch = _shell.WatchFile(FilePath, OnFileChanged);
    }

    // Invoked by the shell on the workspace UI thread when the watched file changes. The file on disk is compared with what is written rather
    // than the watch being paused, so the page's own saves (which leave them equal) are ignored whatever the watch's timing, while a real
    // external edit reloads (asking first over unsaved edits). A file read over its blocks is read-only, so nothing here wrote it: it is
    // read again, never compared whole.
    private async void OnFileChanged()
    {
        if (_disposed) return;

        if (!_code.IsWhole)
        {
            await LoadAsync();
            await AnnounceReloadAsync();
            return;
        }

        if (await _code.ChangedOnDiskAsync(SelectedEncoding.Encoding) is not { } onDisk) return;

        if (IsDirty && !await _shell.ConfirmAsync(Str.Get("Code.Editor.ChangedOnDisk"),
                Str.Get("Code.Editor.ChangedOnDiskAsk")))
            return;

        _code.ShowText(onDisk);
        Shown(wasWhole: true);
        if (await _code.SizeOnDiskAsync() is { } size) FileSizeText = SizeFormatter.FormatBytes(size);
        await AnnounceReloadAsync();
    }

    /// <summary>Says, for a few seconds, that the file was read again because it changed on disk.</summary>
    private async Task AnnounceReloadAsync()
    {
        BannerMessage = Str.Get("Code.Editor.Reloaded");
        BannerVisible = true;
        await Task.Delay(BannerShown, _time);
        BannerVisible = false;
    }

    // ── Dispose ────────────────────────────────────────────────────────────────

    /// <summary>The page closed: the file, its watch, its search and the map's pause are let go of.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Document.Changed -= OnDocumentChanged;
        Document.PropertyChanged -= OnDocumentPropertyChanged;
        Editor.SelectionChanged -= OnEditorSelectionChanged;
        _mapping.Dispose();
        _find.Changed -= OnFindChanged;
        _find.Dispose();
        _watch?.Dispose();
        _code.Dispose();
    }

    /// <inheritdoc/>
    public bool HoldsUnsavedEdits => IsDirty;

    /// <inheritdoc/>
    public async Task<bool> SaveEditsAsync(CancellationToken ct)
    {
        if (SaveCommand.CanExecute(null)) await _shell.RunOnUiAsync(async () => { await SaveCommand.ExecuteAsync(null); return true; });
        return !IsDirty;
    }
}
