using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Hex.Buffer;
using Nexaflow.Features.Hex.ClientTools;
using Nexaflow.Features.Hex.Models;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using System.IO;
using System.Text;

namespace Nexaflow.Features.Hex.ViewModels;

/// <summary>
/// The hex editor page: one file's bytes, held by a <see cref="HexBuffer"/>, and everything its view asks of them — which rows are in
/// sight and where the scroll bar stands, the cursor and the selection, the edit mode and a byte typed half-way, the encoding the decoded
/// pane reads with, undo, save and copy, and the assistant's tools over the same state. What bytes and offsets <em>mean</em> — an offset
/// typed or linked, a search pattern, a dump, a decoding — is the model's (<see cref="Models"/>); how they are drawn is the view's.
/// </summary>
public sealed partial class HexViewModel : ObservableObject, IPageViewModel, IDisposable, IEditedPage
{
    /// <summary>The most bytes one copy places on the clipboard — four MiB, twelve as hex text. A selection past it says so rather than
    /// filling the clipboard with what no program pasted into would want.</summary>
    internal const int CopyLimit = 4 * 1024 * 1024;

    private readonly IShellServices _shell;

    // ── Buffer ────────────────────────────────────────────────────────────────
    public HexBuffer Buffer { get; }

    // ── File info ─────────────────────────────────────────────────────────────
    [ObservableProperty] private string _filePath    = string.Empty;
    [ObservableProperty] private string _fileSizeText = string.Empty;

    // ── Scroll ────────────────────────────────────────────────────────────────
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScrollPosition))]
    private long _topRow;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScrollMaximum))]
    private long _totalRows;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScrollMaximum), nameof(ScrollViewport))]
    private int  _visibleRowCount = 20;

    // ── Cursor / Selection ────────────────────────────────────────────────────
    [ObservableProperty] private long _cursorOffset   = -1;
    [ObservableProperty] private long _selectionStart = -1;
    [ObservableProperty] private long _selectionLength;
    [ObservableProperty] private string _selectionText = string.Empty;

    /// <summary>The first hex digit of a byte being typed, or -1: the byte is written when its second digit comes, and drawn as
    /// "digit_" at the cursor until then.</summary>
    [ObservableProperty] private int _pendingNibble = -1;

    // ── Edit mode ─────────────────────────────────────────────────────────────
    [ObservableProperty] private HexEditMode _editMode = HexEditMode.ReadOnly;
    [ObservableProperty] private bool _isReadOnly  = true;
    [ObservableProperty] private bool _isInsert;
    [ObservableProperty] private bool _isOverwrite;
    [ObservableProperty] private bool _isModified;

    // ── Encoding ──────────────────────────────────────────────────────────────
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectedEncodingOption))]
    private HexEncoding _encoding = HexEncoding.Auto;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EncodingStatusText))]
    private HexEncoding _resolvedEncoding = HexEncoding.Ascii;

    /// <summary>What the encoding selector offers.</summary>
    public IReadOnlyList<HexEncodingOption> EncodingOptions => HexEncodingOption.All;

    /// <summary>The selector's choice — <see cref="Encoding"/> as one of <see cref="EncodingOptions"/>, both ways, so a change the
    /// assistant makes shows in the selector too.</summary>
    public HexEncodingOption SelectedEncodingOption
    {
        get => HexEncodingOption.For(Encoding);
        set { if (value is not null) Encoding = value.Encoding; }
    }

    /// <summary>What the decoded pane is reading with, named — under Auto, what the sniff settled on.</summary>
    public string EncodingStatusText => HexEncodingOption.NameOf(ResolvedEncoding);

    // ── UI toggles ────────────────────────────────────────────────────────────
    [ObservableProperty] private bool _showEvaluatePane = true;

    // ── Goto ──────────────────────────────────────────────────────────────────
    [ObservableProperty] private string _gotoText = string.Empty;

    // ── Event to request visual refresh of both panels ────────────────────────
    public event Action? InvalidateView;

    /// <summary>Raised when a re-open has revealed a byte range (<see cref="Reinitialize"/>), so the view brings the bytes to the keyboard.</summary>
    public event Action? RangeRevealed;

    public HexViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs)
    {
        _shell   = shell;
        FilePath = filePath;
        Buffer   = new HexBuffer(vfs, filePath);
        UpdateSelectionText();
        Loaded = LoadAsync();
    }

    /// <summary>The file opened — or found unreadable — and the view built around it. Started by the constructor,
    /// because the file may be on a location, where opening it is a round trip nothing should wait for.</summary>
    public Task Loaded { get; }

    /// <summary>Whether <see cref="Loaded"/> has opened the buffer — what a reveal waits for besides the view's size.</summary>
    private bool _bufferLoaded;

    private async Task LoadAsync()
    {
        await Buffer.LoadAsync();
        _bufferLoaded = true;
        TotalRows    = Buffer.TotalRows;
        FileSizeText = FormatSize(Buffer.FileLength);
        DetectEncoding();
        UpdateSelectionText();
        Buffer.EnsureWindow(TopRow, VisibleRowCount);
        InvalidateView?.Invoke();
        RevealPending();
        OnPropertyChanged(nameof(IsContextReady));
    }

    // ── Read failures ─────────────────────────────────────────────────────────

    private bool _failureReported;

    /// <summary>Why the file can't be read, or null while reads are succeeding.</summary>
    public HexReadFailure? LoadFailure => Buffer.Failure;

    /// <summary>
    /// Raised once per failure episode when the file behind this view can't be read, so whoever owns the
    /// tab can say so and offer a way out. Not raised from inside a read: the buffer only records the
    /// fault there, and <see cref="CheckReadable"/> reports it from a safe point.
    /// </summary>
    public event Action<HexReadFailure>? ReadFailed;

    /// <summary>
    /// Reports a newly-failed read exactly once — called after anything that touches the file (the view
    /// on load, a scroll that pulls a new window) rather than from the read itself, which runs per byte
    /// during paint and would otherwise fire a prompt mid-render.
    /// </summary>
    public void CheckReadable()
    {
        if (Buffer.Failure is not { } failure) { _failureReported = false; return; }
        if (_failureReported) return;
        _failureReported = true;
        ReadFailed?.Invoke(failure);
    }

    /// <summary>
    /// Re-opens the file and rebuilds the view around it. Returns false if it still can't be read — the
    /// caller is mid-prompt and owns what to say next, so this deliberately does not re-raise
    /// <see cref="ReadFailed"/>.
    /// </summary>
    public async Task<bool> RetryAsync()
    {
        await Buffer.ReloadAsync();
        TotalRows    = Buffer.TotalRows;
        FileSizeText = FormatSize(Buffer.FileLength);
        IsModified   = Buffer.IsModified;
        SetCursor(0);
        DetectEncoding();
        UpdateSelectionText();
        InvalidateView?.Invoke();

        _failureReported = Buffer.Failure is not null;
        return Buffer.Failure is null;
    }

    // ── Partial callbacks ─────────────────────────────────────────────────────

    partial void OnTopRowChanged(long value)
    {
        Buffer.EnsureWindow(value, VisibleRowCount);
        InvalidateView?.Invoke();
        CheckReadable();
    }

    /// <summary>Fewer rows — an edit took bytes out — may leave the view scrolled past the end; it is brought back to the last row.</summary>
    partial void OnTotalRowsChanged(long value) => ScrollToRow(TopRow);

    partial void OnVisibleRowCountChanged(int value)
    {
        Buffer.EnsureWindow(TopRow, value);
        ScrollToRow(TopRow);
        InvalidateView?.Invoke();
        CheckReadable();

        // A reveal requested before the view had measured itself could not scroll anywhere; now it may.
        RevealPending();
    }

    partial void OnPendingNibbleChanged(int value) => InvalidateView?.Invoke();

    /// <summary>Makes a reveal held by <see cref="RevealRange"/> once both the view's size and the file are known.</summary>
    private void RevealPending()
    {
        if (VisibleRowCount <= 0 || !_bufferLoaded || _pendingRevealOffset < 0) return;
        long offset = _pendingRevealOffset, length = _pendingRevealLength;
        _pendingRevealOffset = -1;
        RevealRange(offset, length);
    }

    // ── Scroll bar ────────────────────────────────────────────────────────────

    /// <summary>The scroll bar's value: the top row, set through <see cref="ScrollToRow"/> so a drag is clamped the way a scroll is.</summary>
    public double ScrollPosition
    {
        get => TopRow;
        set => ScrollToRow((long)Math.Round(value));
    }

    /// <summary>The scroll bar's end: the top row that shows the last row at the bottom.</summary>
    public double ScrollMaximum => Math.Max(0, TotalRows - VisibleRowCount);

    /// <summary>The scroll bar's page: the rows in sight, which also sizes its thumb.</summary>
    public double ScrollViewport => VisibleRowCount;

    // ── Reveal a range ────────────────────────────────────────────────────────

    private long _pendingRevealOffset = -1;
    private long _pendingRevealLength;

    /// <summary>
    /// Selects <paramref name="length"/> bytes at <paramref name="offset"/> and scrolls them into
    /// view — how another feature says "show me this part of the file" (a PE section, a resource, a
    /// TLS callback).
    /// <para>
    /// Called before the view has laid out or the file is open — which is the normal case when the tab is
    /// opening — the request is held until <see cref="VisibleRowCount"/> and the file's rows are known,
    /// because scrolling is meaningless until then.
    /// </para>
    /// </summary>
    public void RevealRange(long offset, long length)
    {
        if (offset < 0) return;

        if (VisibleRowCount <= 0 || !_bufferLoaded)
        {
            _pendingRevealOffset = offset;
            _pendingRevealLength = length;
            return;
        }

        if (length > 0) SetSelection(offset, length);
        else            SetCursor(offset);

        ScrollToRow(offset / 16);
        InvalidateView?.Invoke();
    }

    /// <summary>
    /// Re-points an already-open tab at a new byte range — what makes repeated "view in hex" jumps
    /// from an inspector land in one tab rather than piling up. Only the offset moves; the file and
    /// any pending edits stay as they are.
    /// </summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        long offset = ByteOffsets.ParseParameter(pageParams.GetValueOrDefault("offset"));
        if (offset < 0) return;

        long length = ByteOffsets.ParseParameter(pageParams.GetValueOrDefault("length"));
        RevealRange(offset, Math.Max(0, length));
        RangeRevealed?.Invoke();
    }

    partial void OnCursorOffsetChanged(long value)
    {
        UpdateSelectionText();
        InvalidateView?.Invoke();
    }

    partial void OnSelectionLengthChanged(long value)
    {
        UpdateSelectionText();
        InvalidateView?.Invoke();
    }

    partial void OnEncodingChanged(HexEncoding value)
    {
        if (value == HexEncoding.Auto)
            DetectEncoding();
        else
            ResolvedEncoding = value;
        InvalidateView?.Invoke();
    }

    partial void OnResolvedEncodingChanged(HexEncoding value)
        => InvalidateView?.Invoke();

    // ── Selection helpers ─────────────────────────────────────────────────────

    private void UpdateSelectionText()
    {
        SelectionText = SelectionLength > 0
            ? Str.Format("Hex.Status.SelectionFormat", SelectionLength, SelectionStart, SelectionStart + SelectionLength - 1)
            : CursorOffset >= 0
                ? Str.Format("Hex.Status.OffsetFormat", CursorOffset)
                : string.Empty;
    }

    public void SetCursor(long offset)
    {
        CursorOffset   = Math.Clamp(offset, 0, Math.Max(0, Buffer.VirtualLength - 1));
        SelectionStart  = CursorOffset;
        SelectionLength = 0;
    }

    public void SetSelection(long start, long length)
    {
        SelectionStart  = Math.Clamp(start,  0, Math.Max(0, Buffer.VirtualLength - 1));
        SelectionLength = Math.Clamp(length, 0, Buffer.VirtualLength - SelectionStart);
        CursorOffset    = SelectionStart;
        UpdateSelectionText();
    }

    public void ExtendSelection(long toOffset)
    {
        toOffset = Math.Clamp(toOffset, 0, Math.Max(0, Buffer.VirtualLength - 1));
        long anchor = SelectionLength == 0 ? CursorOffset : SelectionStart;
        if (toOffset >= anchor)
        {
            SelectionStart  = anchor;
            SelectionLength = toOffset - anchor + 1;
        }
        else
        {
            SelectionStart  = toOffset;
            SelectionLength = anchor - toOffset + 1;
        }
        CursorOffset = toOffset;
        UpdateSelectionText();
    }

    /// <summary>Whether <paramref name="offset"/> is one of the selected bytes.</summary>
    public bool IsSelected(long offset)
        => SelectionLength > 0 && offset >= SelectionStart && offset < SelectionStart + SelectionLength;

    /// <summary>
    /// Moves the cursor to <paramref name="offset"/> — a key, a click — or, with <paramref name="extend"/>, stretches the selection to it;
    /// drops a byte typed half-way, and scrolls the cursor into view.
    /// </summary>
    public void MoveCursor(long offset, bool extend)
    {
        PendingNibble = -1;
        offset = Math.Clamp(offset, 0, Math.Max(0, Buffer.VirtualLength - 1));
        if (extend) ExtendSelection(offset);
        else        SetCursor(offset);
        EnsureCursorVisible();
    }

    [RelayCommand]
    private void SelectAll()
    {
        PendingNibble = -1;
        if (Buffer.VirtualLength > 0) SetSelection(0, Buffer.VirtualLength);
    }

    // ── Edit mode commands ────────────────────────────────────────────────────

    [RelayCommand]
    private void SetModeReadOnly()
    {
        EditMode   = HexEditMode.ReadOnly;
        IsReadOnly = true; IsInsert = false; IsOverwrite = false;
        PendingNibble = -1;
    }

    [RelayCommand]
    private void SetModeInsert()
    {
        EditMode   = HexEditMode.Insert;
        IsReadOnly = false; IsInsert = true; IsOverwrite = false;
        PendingNibble = -1;
    }

    [RelayCommand]
    private void SetModeOverwrite()
    {
        EditMode   = HexEditMode.Overwrite;
        IsReadOnly = false; IsInsert = false; IsOverwrite = true;
        PendingNibble = -1;
    }

    // ── Encoding commands ─────────────────────────────────────────────────────

    [RelayCommand] private void SetEncodingAuto()    => Encoding = HexEncoding.Auto;
    [RelayCommand] private void SetEncodingAscii()   => Encoding = HexEncoding.Ascii;
    [RelayCommand] private void SetEncodingUtf8()    => Encoding = HexEncoding.Utf8;
    [RelayCommand] private void SetEncodingUtf16LE() => Encoding = HexEncoding.Utf16LE;
    [RelayCommand] private void SetEncodingUtf16BE() => Encoding = HexEncoding.Utf16BE;

    // ── Evaluate pane ─────────────────────────────────────────────────────────

    [RelayCommand]
    private void ToggleEvaluatePane() => ShowEvaluatePane = !ShowEvaluatePane;

    // ── Goto ──────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void GotoOffset()
    {
        if (!ByteOffsets.TryParseTyped(GotoText, out long offset)) return;

        offset = Math.Clamp(offset, 0, Math.Max(0, Buffer.VirtualLength - 1));
        PendingNibble = -1;
        CursorOffset = offset;
        SelectionStart = offset; SelectionLength = 0;
        ScrollToRow(offset / 16);
    }

    // ── Undo / Redo ───────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        Buffer.Undo();
        SyncBufferState();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        Buffer.Redo();
        SyncBufferState();
    }

    private bool CanUndo() => Buffer.CanUndo;
    private bool CanRedo() => Buffer.CanRedo;

    private void SyncBufferState()
    {
        IsModified = Buffer.IsModified;
        TotalRows  = Buffer.TotalRows;
        SaveCommand.NotifyCanExecuteChanged();
        SaveAsCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        InvalidateView?.Invoke();
    }

    // ── Typing ────────────────────────────────────────────────────────────────

    public void WriteByte(long virtualOffset, byte value)
    {
        if (EditMode == HexEditMode.ReadOnly) return;

        if (EditMode == HexEditMode.Overwrite)
            Buffer.Overwrite(virtualOffset, value);
        else
            Buffer.Insert(virtualOffset, value);

        SyncBufferState();
    }

    public void DeleteByte(long virtualOffset)
    {
        if (EditMode == HexEditMode.ReadOnly) return;
        Buffer.Delete(virtualOffset);
        SyncBufferState();
    }

    /// <summary>
    /// A hex digit typed over the bytes. The first of a pair is held (<see cref="PendingNibble"/>); the second writes the byte at the
    /// cursor — over it or before it, by the mode — and moves on to the next. False when the character is not a hex digit or the page is
    /// read-only, so the keystroke goes on to whatever else wants it.
    /// </summary>
    public bool TypeHexDigit(char typed)
    {
        if (EditMode == HexEditMode.ReadOnly) return false;
        int digit = HexDigitValue(typed);
        if (digit < 0) return false;

        if (PendingNibble < 0)
        {
            PendingNibble = digit;
            return true;
        }

        long cursor = Math.Max(0, CursorOffset);
        byte value  = (byte)((PendingNibble << 4) | digit);
        PendingNibble = -1;
        WriteByte(cursor, value);
        SetCursor(Math.Min(cursor + 1, Buffer.VirtualLength - 1));
        EnsureCursorVisible();
        return true;
    }

    /// <summary>Delete: takes out the byte under the cursor. False on a read-only page.</summary>
    public bool DeleteAtCursor()
    {
        if (EditMode == HexEditMode.ReadOnly) return false;
        PendingNibble = -1;
        DeleteByte(Math.Max(0, CursorOffset));
        return true;
    }

    /// <summary>Backspace: takes out the byte before the cursor and steps back onto where it was. False on a read-only page or at the start.</summary>
    public bool DeleteBeforeCursor()
    {
        long cursor = Math.Max(0, CursorOffset);
        if (EditMode == HexEditMode.ReadOnly || cursor == 0) return false;
        PendingNibble = -1;
        DeleteByte(cursor - 1);
        SetCursor(cursor - 1);
        return true;
    }

    private static int HexDigitValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _                 => -1,
    };

    // ── Save ──────────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        try
        {
            await Buffer.SaveAsync();
            IsModified = false;
            TotalRows  = Buffer.TotalRows;
            FileSizeText = FormatSize(Buffer.FileLength);
            SaveCommand.NotifyCanExecuteChanged();
            SaveAsCommand.NotifyCanExecuteChanged();
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Hex.Error.SaveFailedFormat", ex.Message));
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAs()
    {
        var ext  = Path.GetExtension(FilePath);
        var path = await _shell.PickSaveFileAsync(
            Path.GetFileName(FilePath),
            string.IsNullOrEmpty(ext) ? null : [ext],
            Path.GetDirectoryName(FilePath),
            Buffer.FileLength);
        if (path is null) return;

        await SaveToAsync(path);
    }

    /// <summary>Writes the edited file to <paramref name="path"/> and makes it the file the page shows; false, with the user told, where it could not be written.</summary>
    private async Task<bool> SaveToAsync(string path)
    {
        try
        {
            await Buffer.SaveAsync(path);
            FilePath     = path;
            IsModified   = false;
            FileSizeText = FormatSize(Buffer.FileLength);
            SaveCommand.NotifyCanExecuteChanged();
            SaveAsCommand.NotifyCanExecuteChanged();
            UndoCommand.NotifyCanExecuteChanged();
            RedoCommand.NotifyCanExecuteChanged();
            return true;
        }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Hex.Error.SaveFailedFormat", ex.Message));
            return false;
        }
    }

    /// <summary>Writes the edited file to <paramref name="path"/> on the UI thread, as Save as does once the user has picked it.</summary>
    internal Task<bool> SaveToFromToolAsync(string path) => _shell.RunOnUiAsync(() => SaveToAsync(path));

    private bool CanSave() => IsModified;

    // ── Copy ──────────────────────────────────────────────────────────────────

    /// <summary>Copies the selected bytes — or the byte under the cursor — as hex pairs ("DE AD BE EF").</summary>
    [RelayCommand]
    private Task CopyHex() => CopyBytesAsync(bytes => ByteDump.Pairs(bytes));

    /// <summary>Copies the selected bytes — or the byte under the cursor — as the decoded pane reads them.</summary>
    [RelayCommand]
    private Task CopyText() => CopyBytesAsync(bytes => ByteDecoding.Text(bytes, ResolvedEncoding));

    /// <summary>Copies the cursor's offset as 0x-prefixed hex, the form the Go To box, a link and the assistant all take back.</summary>
    [RelayCommand]
    private Task CopyOffset() => CursorOffset < 0 ? Task.CompletedTask : PlaceAsync($"0x{CursorOffset:X}");

    private Task CopyBytesAsync(Func<byte[], string> write)
    {
        var (start, length) = SelectionLength > 0
            ? (SelectionStart, SelectionLength)
            : (Math.Max(0, CursorOffset), Buffer.VirtualLength > 0 ? 1L : 0L);
        if (length <= 0) return Task.CompletedTask;

        if (length > CopyLimit)
        {
            _shell.ShowError(Str.Format("Hex.Error.CopyTooLargeFormat", SizeFormatter.FormatBytes(length), SizeFormatter.FormatBytes(CopyLimit)));
            return Task.CompletedTask;
        }

        return PlaceAsync(write(Buffer.ReadRange(start, (int)length)));
    }

    private async Task PlaceAsync(string text)
    {
        if (!await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(text)))
            _shell.ShowError(Str.Get("Hex.Error.CopyFailed"));
    }

    // ── Scroll helpers ────────────────────────────────────────────────────────

    public void ScrollToRow(long row)
    {
        long maxRow = Math.Max(0, TotalRows - VisibleRowCount);
        TopRow = Math.Clamp(row, 0, maxRow);
    }

    public void EnsureCursorVisible()
    {
        long cursorRow = CursorOffset / 16;
        if (cursorRow < TopRow)
            ScrollToRow(cursorRow);
        else if (cursorRow >= TopRow + VisibleRowCount)
            ScrollToRow(cursorRow - VisibleRowCount + 1);
    }

    // ── Encoding detection ────────────────────────────────────────────────────

    private void DetectEncoding()
        => ResolvedEncoding = ByteDecoding.Sniff(Buffer.ReadRange(0, (int)Math.Min(4, Buffer.VirtualLength)), Buffer.VirtualLength);

    // ── IPageViewModel ────────────────────────────────────────────────────────

    public string GetContext()
    {
        if (string.IsNullOrEmpty(FilePath)) return "Hex editor: no file loaded.";

        long vlen  = Buffer.VirtualLength;
        var  dirty = IsModified ? " (unsaved edits)" : string.Empty;
        var  cursor = CursorOffset >= 0
            ? $"0x{CursorOffset:X} ({CursorOffset:N0})"
            : "unset";
        var  selection = SelectionLength > 0
            ? $"0x{SelectionStart:X}-0x{SelectionStart + SelectionLength - 1:X} ({SelectionLength:N0} bytes)"
            : "none";
        long topOffset = TopRow * 16;
        long endOffset = Math.Min(vlen, (TopRow + VisibleRowCount) * 16);
        long lastByte  = Math.Max(topOffset, endOffset - 1);

        return
            $"Hex editor - file: {FilePath}, size: {FileSizeText} ({vlen:N0} bytes){dirty}. "
          + $"Edit mode: {EditMode}. Encoding: {ResolvedEncoding} (setting: {Encoding}). "
          + $"Cursor: {cursor}. Selection: {selection}. "
          + $"Visible: rows {TopRow:N0}-{TopRow + VisibleRowCount - 1:N0} "
          + $"(bytes 0x{topOffset:X}-0x{lastByte:X}).\n"
          + "Use read_bytes to read any byte range as hex+ASCII (including beyond the visible window), "
          + "or find_bytes to locate a hex/text pattern.";
    }

    /// <summary>False until the file is opened — or found unreadable — so the model is never told of a buffer nothing is in yet.</summary>
    public bool IsContextReady => _bufferLoaded;

    public string? GetSecurityContext() => string.IsNullOrEmpty(FilePath) ? null : FilePath;

    /// <summary>The file this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Read / explore (auto-run) — reach any byte, not just the visible window ──
        new DelegateClientTool(
            "read_bytes",
            "Read a range of bytes and return them as a hex + ASCII dump. Use this to inspect any part of "
          + "the file, including bytes outside the currently visible window.",
            [
                new ClientToolParameter("offset", "Start byte offset - decimal, or hex with a 0x prefix (e.g. 256 or 0x100)."),
                new ClientToolParameter("length", "How many bytes to read (default 64, max 4096).", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                long vlen = Buffer.VirtualLength;
                if (vlen == 0) return Task.FromResult(ToolResult.Error("The file is empty."));
                if (!ByteOffsets.TryParseArgument(ToolArgs.Str(args, "offset", "at", "position"), out long offset))
                    return Task.FromResult(ToolResult.Error("Missing or invalid 'offset'."));
                if (offset < 0 || offset >= vlen)
                    return Task.FromResult(ToolResult.Error($"Offset 0x{offset:X} is outside the file (0..0x{vlen - 1:X})."));
                int length = Math.Clamp(ToolArgs.Int(args, "length", 64), 1, 4096);
                length = (int)Math.Min(length, vlen - offset);
                var bytes = Buffer.ReadRange(offset, length);
                return Task.FromResult(ToolResult.Ok(
                    $"read {length} byte(s) at 0x{offset:X}", ByteDump.Format(offset, bytes)));
            }),

        new DelegateClientTool(
            "find_bytes",
            "Search the file for a byte pattern and return the offsets where it occurs. The pattern is "
          + "either a hex byte string (e.g. \"DE AD BE EF\") or literal text.",
            [
                new ClientToolParameter("pattern", "Bytes to find - a hex byte string or literal text."),
                new ClientToolParameter("type", "\"hex\" or \"text\" - how to read 'pattern' (default: hex if it looks like hex bytes, else text).", Required: false),
                new ClientToolParameter("start", "Offset to start searching from (default 0).", Required: false),
                new ClientToolParameter("max", "Maximum match offsets to return (default 20, max 200).", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                long vlen = Buffer.VirtualLength;
                if (vlen == 0) return Task.FromResult(ToolResult.Error("The file is empty."));
                var pattern = ToolArgs.Str(args, "pattern", "needle", "query");
                if (string.IsNullOrEmpty(pattern)) return Task.FromResult(ToolResult.Error("No 'pattern' provided."));
                var needle = BytePattern.Parse(pattern, ToolArgs.Str(args, "type", "mode"));
                if (needle is null || needle.Length == 0)
                    return Task.FromResult(ToolResult.Error("Invalid pattern (a hex pattern needs an even number of hex digits)."));
                ByteOffsets.TryParseArgument(ToolArgs.Str(args, "start", "from", "offset"), out long start);
                int max = Math.Clamp(ToolArgs.Int(args, "max", 20), 1, 200);
                var (hits, scannedToEnd) = BytePattern.FindIn(Buffer, needle, Math.Max(0, start), max);
                if (hits.Count == 0)
                    return Task.FromResult(ToolResult.Ok("no match", scannedToEnd
                        ? "No occurrences found." : "No occurrences found in the scanned region."));
                var body = string.Join("\n", hits.Select(o => $"0x{o:X} ({o:N0})"));
                var note = hits.Count >= max ? $"\n(stopped at the first {max} match(es).)"
                         : scannedToEnd ? string.Empty : "\n(reached the scan limit; more may exist further in.)";
                return Task.FromResult(ToolResult.Ok($"{hits.Count} match(es)", $"Found at:\n{body}{note}"));
            }),

        new DelegateClientTool(
            "get_selection",
            "Report the current cursor offset and selection range, plus the selected bytes as hex+ASCII (if any).",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                var sb = new StringBuilder();
                sb.Append(CursorOffset >= 0 ? $"Cursor: 0x{CursorOffset:X} ({CursorOffset:N0})." : "Cursor: unset.");
                if (SelectionLength > 0)
                {
                    sb.Append($" Selection: 0x{SelectionStart:X}-0x{SelectionStart + SelectionLength - 1:X} ({SelectionLength:N0} bytes).\n");
                    int take = (int)Math.Min(SelectionLength, 256);
                    sb.Append(ByteDump.Format(SelectionStart, Buffer.ReadRange(SelectionStart, take)));
                    if (SelectionLength > take) sb.Append($"(showing the first {take} of {SelectionLength:N0} selected bytes.)");
                }
                else sb.Append(" No selection.");
                return Task.FromResult(ToolResult.Ok("reported cursor/selection", sb.ToString()));
                }) { OnScreenOnly = true },

        // ── Navigate (auto-run — moves the cursor/selection, nothing committed) ──
        new DelegateClientTool(
            "goto_offset",
            "Move the cursor to a byte offset and scroll it into view.",
            [ new ClientToolParameter("offset", "Byte offset - decimal, or hex with a 0x prefix (e.g. 256 or 0x100).") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                long vlen = Buffer.VirtualLength;
                if (vlen == 0) return ToolResult.Error("The file is empty.");
                if (!ByteOffsets.TryParseArgument(ToolArgs.Str(args, "offset", "at", "position"), out long offset))
                    return ToolResult.Error("Missing or invalid 'offset'.");
                offset = Math.Clamp(offset, 0, vlen - 1);
                await _shell.RunOnUiAsync(() => { SetCursor(offset); ScrollToRow(offset / 16); });
                return ToolResult.Ok($"cursor at 0x{offset:X}", $"Moved the cursor to 0x{offset:X} ({offset:N0}).");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "select_range",
            "Select a range of bytes (moves the cursor to the start and scrolls it into view).",
            [
                new ClientToolParameter("offset", "Start byte offset - decimal or 0x-hex."),
                new ClientToolParameter("length", "Number of bytes to select.", Type: "number"),
            ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                long vlen = Buffer.VirtualLength;
                if (vlen == 0) return ToolResult.Error("The file is empty.");
                if (!ByteOffsets.TryParseArgument(ToolArgs.Str(args, "offset", "at", "start"), out long offset))
                    return ToolResult.Error("Missing or invalid 'offset'.");
                int length = ToolArgs.Int(args, "length", 0);
                if (length <= 0) return ToolResult.Error("'length' must be a positive number of bytes.");
                await _shell.RunOnUiAsync(() => { SetSelection(offset, length); ScrollToRow(offset / 16); });
                return ToolResult.Ok(
                    $"selected {SelectionLength:N0} byte(s) at 0x{SelectionStart:X}",
                    $"Selected 0x{SelectionStart:X}-0x{SelectionStart + SelectionLength - 1:X} ({SelectionLength:N0} bytes).");
                    }) { OnScreenOnly = true },

        // ── Change display setting (auto-run — reversible, not committed) ──
        new DelegateClientTool(
            "set_encoding",
            "Set how the decoded (ASCII) pane interprets bytes.",
            [ new ClientToolParameter("encoding", "One of: auto, ascii, utf8, utf16le, utf16be.") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var name = ToolArgs.Str(args, "encoding", "enc")?
                    .Replace("-", "").Replace("_", "").ToLowerInvariant();
                HexEncoding? enc = name switch
                {
                    "auto"                => HexEncoding.Auto,
                    "ascii"               => HexEncoding.Ascii,
                    "utf8"                => HexEncoding.Utf8,
                    "utf16" or "utf16le"  => HexEncoding.Utf16LE,
                    "utf16be"             => HexEncoding.Utf16BE,
                    _                     => null,
                };
                if (enc is null)
                    return ToolResult.Error($"Unknown encoding '{name}'. Use auto, ascii, utf8, utf16le, or utf16be.");
                await _shell.RunOnUiAsync(() => Encoding = enc.Value);
                return ToolResult.Ok($"encoding: {ResolvedEncoding}", $"Set the encoding to {enc.Value} (resolved: {ResolvedEncoding}).");
            }),

        // ── Mutating (approval-gated) ──
        new DelegateClientTool(
            "overwrite_bytes",
            "Overwrite bytes in place at an offset (does not change the file length). Provide the replacement "
          + "bytes as a hex string. The edit is uncommitted until save.",
            [
                new ClientToolParameter("offset", "Start byte offset - decimal or 0x-hex."),
                new ClientToolParameter("bytes", "Replacement bytes as hex (e.g. \"DE AD BE EF\")."),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                long vlen = Buffer.VirtualLength;
                if (vlen == 0) return ToolResult.Error("The file is empty.");
                if (!ByteOffsets.TryParseArgument(ToolArgs.Str(args, "offset", "at", "position"), out long offset))
                    return ToolResult.Error("Missing or invalid 'offset'.");
                var data = BytePattern.Parse(ToolArgs.Str(args, "bytes", "hex", "value") ?? string.Empty, "hex");
                if (data is null || data.Length == 0)
                    return ToolResult.Error("'bytes' must be a non-empty hex string with an even number of digits.");
                if (offset < 0 || offset + data.Length > vlen)
                    return ToolResult.Error(
                        $"Overwrite [0x{offset:X}..0x{offset + data.Length - 1:X}] is outside the file (0..0x{vlen - 1:X}). "
                      + "Overwrite does not extend the file length.");
                await _shell.RunOnUiAsync(() =>
                {
                    for (int i = 0; i < data.Length; i++) Buffer.Overwrite(offset + i, data[i]);
                    SyncBufferState();
                });
                return ToolResult.Ok(
                    $"overwrote {data.Length} byte(s) at 0x{offset:X}",
                    $"Overwrote {data.Length} byte(s) at 0x{offset:X}. Unsaved - call save to persist.");
            }),

        new DelegateClientTool(
            "insert_bytes",
            "Insert bytes at an offset, moving the bytes from there on further along and making the file longer (an offset at the "
          + "end of the file appends). Provide the new bytes as a hex string. The edit is uncommitted until save.",
            [
                new ClientToolParameter("offset", "Byte offset to insert at - decimal or 0x-hex; the file's length appends."),
                new ClientToolParameter("bytes", "Bytes to insert as hex (e.g. \"DE AD BE EF\")."),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                long vlen = Buffer.VirtualLength;
                if (!ByteOffsets.TryParseArgument(ToolArgs.Str(args, "offset", "at", "position"), out long offset))
                    return ToolResult.Error("Missing or invalid 'offset'.");
                var data = BytePattern.Parse(ToolArgs.Str(args, "bytes", "hex", "value") ?? string.Empty, "hex");
                if (data is null || data.Length == 0)
                    return ToolResult.Error("'bytes' must be a non-empty hex string with an even number of digits.");
                if (offset < 0 || offset > vlen)
                    return ToolResult.Error($"Offset 0x{offset:X} is outside the file (0..0x{vlen:X}; the file's length appends).");
                await _shell.RunOnUiAsync(() =>
                {
                    for (int i = 0; i < data.Length; i++) Buffer.Insert(offset + i, data[i]);
                    SyncBufferState();
                });
                return ToolResult.Ok(
                    $"inserted {data.Length} byte(s) at 0x{offset:X}",
                    $"Inserted {data.Length} byte(s) at 0x{offset:X}; the file is now {Buffer.VirtualLength:N0} bytes. Unsaved - call save to persist.");
            }),

        new DelegateClientTool(
            "delete_bytes",
            "Delete a run of bytes at an offset, closing the gap and making the file shorter. The edit is uncommitted until save.",
            [
                new ClientToolParameter("offset", "Start byte offset - decimal or 0x-hex."),
                new ClientToolParameter("length", "How many bytes to delete.", Type: "number"),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                long vlen = Buffer.VirtualLength;
                if (vlen == 0) return ToolResult.Error("The file is empty.");
                if (!ByteOffsets.TryParseArgument(ToolArgs.Str(args, "offset", "at", "position"), out long offset))
                    return ToolResult.Error("Missing or invalid 'offset'.");
                int length = ToolArgs.Int(args, "length", 0);
                if (length <= 0) return ToolResult.Error("'length' must be a positive number of bytes.");
                if (offset < 0 || offset + length > vlen)
                    return ToolResult.Error($"Delete [0x{offset:X}..0x{offset + length - 1:X}] is outside the file (0..0x{vlen - 1:X}).");
                await _shell.RunOnUiAsync(() =>
                {
                    for (int i = 0; i < length; i++) Buffer.Delete(offset);
                    SyncBufferState();
                });
                return ToolResult.Ok(
                    $"deleted {length} byte(s) at 0x{offset:X}",
                    $"Deleted {length} byte(s) at 0x{offset:X}; the file is now {Buffer.VirtualLength:N0} bytes. Unsaved - call save to persist.");
            }),

        new DelegateClientTool(
            "save",
            "Save all edits to the file on disk.",
            [],
            ToolSafety.RequiresApproval,
            async (_, _) =>
            {
                if (!IsModified) return ToolResult.Ok("nothing to save", "There are no unsaved edits.");
                // Awaited through to the write, so what is said next is the save's outcome, not that one was asked for.
                await _shell.RunOnUiAsync(async () => { await SaveCommand.ExecuteAsync(null); return true; });
                return IsModified
                    ? ToolResult.Error("save failed", "The save did not complete; the file may be read-only or in use.")
                    : ToolResult.Ok("saved", "Saved all edits to disk.");
            }),

        // ── The toolbar beside the bytes (HexViewTools) ──
        .. HexViewTools.For(this),
    ];

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string FormatSize(long bytes) => SizeFormatter.FormatBytes(bytes);

    public void Dispose() => Buffer.Dispose();

    /// <summary>This tab's zoom over the shell's text size. Both panes take it, so the hex grid and the
    /// decoded text stay row-aligned.</summary>
    public TextZoom Zoom { get; } = new();

    /// <inheritdoc/>
    public bool HoldsUnsavedEdits => IsModified;

    /// <inheritdoc/>
    public async Task<bool> SaveEditsAsync(CancellationToken ct)
    {
        if (SaveCommand.CanExecute(null)) await _shell.RunOnUiAsync(async () => { await SaveCommand.ExecuteAsync(null); return true; });
        return !IsModified;
    }
}
