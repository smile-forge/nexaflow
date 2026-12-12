using System.IO;
using System.Text;

using Nexaflow.IO.Common;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Logs.Model;

/// <summary>What opening a log found: how large it is, the encoding it was read in, and its first bytes, which tell its format.</summary>
public sealed record LogOpened(long Size, Encoding Encoding, byte[] Head);

/// <summary>
/// The log a Logs page shows, apart from how it is shown: a log of any size read read-only over its blocks on disk
/// (<see cref="ContentFile"/>), shared with the program writing it. Its last few megabytes are shown at once and the history before them read
/// in behind, so a log opens on its live end however long it is; one too long for a document is then shown through a window onto it that
/// moves where the reader goes (<see cref="ContentFileWindow"/>). What the writer adds is scanned in as it lands — never read again from the
/// start.
/// <para>
/// A log in an archive or on a location is read from a copy of it on this disk, made again whenever it changes; one on this disk is read
/// where it is.
/// </para>
/// </summary>
public sealed class TailedLog : IDisposable
{
    /// <summary>How much of the file's start is read to tell its encoding and its format.</summary>
    private const int HeadBytes = 4096;

    /// <summary>The runtime's file system the log is read through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>How many characters a document holds before a log is shown through a window instead.</summary>
    private readonly int _windowSize;

    /// <summary>How much of a long log's end is shown before the rest is read.</summary>
    private readonly int _tailBytes;

    /// <summary>The file grown into what is shown as a writer adds to it: the end of a long log, or the whole of it — read where it is.</summary>
    private ContentFile? _file;

    /// <summary>The history before the end shown first, while it is being read.</summary>
    private ContentFile? _history;

    /// <summary>Every file opened for what is shown, let go of when it is read again or the log is let go of.</summary>
    private readonly List<ContentFile> _files = [];

    /// <summary>Where the file is on this disk, read where it is; for one in an archive or on a location, the copy read here.</summary>
    private string? _onDisk;

    /// <summary>Whether the file is read where it is, so what a writer appends is scanned in rather than the file copied again.</summary>
    private bool _live;

    /// <summary>How many bytes the encoding's mark at the start of the log takes.</summary>
    private int _preamble;

    private bool _disposed;

    /// <param name="path">The log, as the file system names it.</param>
    /// <param name="vfs">The file system it is read through.</param>
    /// <param name="windowSize">How many characters a document holds before the log is shown through a window onto it.</param>
    /// <param name="tailBytes">How much of a longer log's end is shown before the history before it is read.</param>
    public TailedLog(string path, IVirtualFileSystem vfs, int windowSize, int tailBytes)
    {
        Path = path;
        _vfs = vfs;
        _windowSize = Math.Max(1, windowSize);
        _tailBytes = Math.Max(1, tailBytes);
        Editor = new ContentEditor(Document);
        Shown = new ShownFile(Editor);
    }

    /// <summary>The log, as the file system names it.</summary>
    public string Path { get; }

    /// <summary>The log as shown: the file's own characters, read over its blocks, never written in.</summary>
    public EditedDocument Document { get; } = new();

    /// <summary>The one view of it: the caret, what is picked out, where the page stands, and what is marked.</summary>
    public ContentEditor Editor { get; }

    /// <summary>The whole log in its own lines, with the window onto a long one kept round the reader.</summary>
    public ShownFile Shown { get; }

    /// <summary>
    /// The log's lines, whole: the shown file's, less the empty one after a final line break — a log's lines end with a break, and
    /// what follows the last is no line of the log (the count <c>wc -l</c> gives).
    /// </summary>
    public long LineCount => Shown.LineCount > 1 && Shown.OffsetOfLine(Shown.LineCount - 1) == Shown.Length
        ? Shown.LineCount - 1
        : Shown.LineCount;

    /// <summary>The number the document's first line has in the whole log: one, unless a window onto a long log stands further on.</summary>
    public long FirstLineNumber => Shown.LinesBefore + 1;

    /// <summary>Whether only the end of the log is shown yet, the history before it still to be read.</summary>
    public bool IsReadingHistory => _history is not null;

    // ── Opening ───────────────────────────────────────────────────────────────────

    /// <summary>What opening the log found: its encoding, its first bytes, and what is shown at once — and the history to read in behind.</summary>
    private readonly record struct Opening(Encoding Encoding, int Preamble, byte[] Head, ContentFile? Shown, ContentFile? History, string? Whole);

    /// <summary>
    /// Reads the log in place of whatever was shown, in <paramref name="chosen"/> or what its first bytes say: whole where it is short, and
    /// otherwise its end, the history before it left to <see cref="ReadHistoryAsync"/>.
    /// </summary>
    /// <returns>What was found — or null where the path names no file, or the log was let go of meanwhile.</returns>
    public async Task<LogOpened?> OpenAsync(Encoding? chosen, CancellationToken ct)
    {
        if (await _vfs.GetEntryAsync(Path, ct) is not { IsDirectory: false } entry) return null;

        _live = _vfs.ResolveOnDisk(Path) is not null;
        var onDisk = _onDisk = await _vfs.MaterializeFileAsync(Path, ct);

        var tail = _tailBytes;
        var opening = await Task.Run(() => Opened(onDisk, chosen, tail, ct), ct);
        if (_disposed)
        {
            opening.Shown?.Dispose();
            opening.History?.Dispose();
            return null;
        }

        Show(opening);
        return new LogOpened(entry.Size, opening.Encoding, opening.Head);
    }

    /// <summary>Shows <paramref name="message"/> — why the log could not be read — in place of whatever was shown.</summary>
    public void ShowFailure(string message) => Show(new Opening(Encoding.UTF8, 0, [], null, null, message));

    /// <summary>
    /// The log on this disk at <paramref name="onDisk"/>, in <paramref name="chosen"/> or what its first bytes say: scanned whole where it is no
    /// longer than <paramref name="tailBytes"/>, and otherwise its end from where a line starts, the history before it opened to be read in
    /// behind. In an encoding a block cannot be cut out of (<see cref="ContentFile.Reads"/>) it is read whole.
    /// </summary>
    [LocalDiskOnly("the log as it is on this disk - MaterializeFileAsync copies an archive's entry or a location's file here first, and a file on this disk is itself")]
    private static Opening Opened(string onDisk, Encoding? chosen, int tailBytes, CancellationToken ct)
    {
        byte[] head;
        Encoding encoding;

        using (var stream = new FileStream(onDisk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            head = new byte[(int)Math.Min(HeadBytes, stream.Length)];
            stream.ReadExactly(head);
            encoding = chosen ?? EncodingDetector.Detect(new MemoryStream(head, writable: false)).Encoding;
        }

        var mark = encoding.GetPreamble();
        var preamble = mark.Length > 0 && head.AsSpan().StartsWith(mark) ? mark.Length : 0;

        if (!ContentFile.Reads(encoding)) return new Opening(encoding, preamble, head, null, null, File.ReadAllText(onDisk, encoding));

        var whole = ContentFile.Open(onDisk, encoding, preamble, ContentFileAccess.ReadOnly);
        try
        {
            var length = new FileInfo(onDisk).Length;
            var start = length - preamble > tailBytes ? whole.LineStartByte(length - tailBytes) : preamble;

            if (start <= preamble)
            {
                whole.Scan(cancel: ct);
                return new Opening(encoding, preamble, head, whole, null, null);
            }

            var tail = ContentFile.OpenStretch(onDisk, encoding, start, ContentFileAccess.ReadOnly);
            try
            {
                tail.Scan(cancel: ct);
            }
            catch
            {
                tail.Dispose();
                throw;
            }

            return new Opening(encoding, preamble, head, tail, whole, null);
        }
        catch
        {
            whole.Dispose();
            throw;
        }
    }

    /// <summary>Shows what opening found in place of whatever was, letting go of the files that showed it.</summary>
    private void Show(Opening opening)
    {
        var before = _files.ToList();
        _files.Clear();

        (_file, _history, _preamble) = (opening.Shown, opening.History, opening.Preamble);
        if (_file is not null) _files.Add(_file);
        if (_history is not null) _files.Add(_history);

        if (_file is { } shown) Document.Load(ContentDocument.Of(shown));
        else Document.Load(opening.Whole ?? string.Empty);

        foreach (var file in before) file.Dispose();
    }

    // ── The history ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads the history before the end shown first, and puts it before it: grown in at the start where the two fit in one document, and
    /// otherwise read on to the end, the whole log then shown through a window standing where the reader was. Either way the page is left on
    /// the lines it stood on.
    /// </summary>
    /// <returns>How many lines were put before the ones shown first — or null where there was no history to read, the log was read again or
    /// let go of meanwhile, or the read was cancelled.</returns>
    public async Task<long?> ReadHistoryAsync(CancellationToken ct)
    {
        if (_history is not { } history || _file is not { } tail) return null;

        var until = tail.From;
        await Task.Run(() => history.Scan(cancel: ct, until: until), ct);
        if (_disposed || ct.IsCancellationRequested || !ReferenceEquals(history, _history)) return null;

        var before = history.LineBreaksOf(0, history.BlockCount);

        if (history.Characters + tail.Characters <= _windowSize)
        {
            var top = Editor.ShownLines.First;
            Document.Grow(ContentDocument.Of(history), atStart: true);
            _history = null;

            Editor.ScrollToLine((int)Math.Min(int.MaxValue, top + before), ShownPlace.Top);
            return before;
        }

        var shift = history.Characters;
        var (caret, first) = (shift + Editor.Caret, shift + Document.Current.OffsetOf(Editor.ShownLines.First));

        // Read on past where the end shown starts, to the end: the whole log, which no document holds.
        await Task.Run(() => history.Scan(cancel: ct), ct);
        if (_disposed || ct.IsCancellationRequested || !ReferenceEquals(history, _history)) return null;

        ContentFileWindow.Open(history, Document, caret, _windowSize);
        _files.Remove(tail);
        tail.Dispose();
        (_file, _history) = (history, null);

        Editor.MoveCaretTo(Shown.DocumentOffset(caret));
        Editor.ScrollToLine(Document.Current.LineOf(Shown.DocumentOffset(first)), ShownPlace.Top);
        return before;
    }

    // ── What a writer adds ────────────────────────────────────────────────────────

    /// <summary>
    /// Whether the log, now <paramref name="size"/> bytes, has to be read again rather than what was added taken up: one not read where it
    /// is, whose copy here is made again, or one shorter than what was read — rotated or cut.
    /// </summary>
    public bool MustReadAgain(long size) => !_live || (_file is { } file && size < file.Scanned);

    /// <summary>
    /// Takes up what has been appended to the log since it was last read: scanned off the page, then grown into what is shown — at its end,
    /// or after a window onto a long log. A log grown past what one document holds moves into a window.
    /// </summary>
    /// <returns>Whether anything was added — false too while the history is still being read, which takes up what landed meanwhile.</returns>
    public async Task<bool> TakeUpAsync()
    {
        if (_file is not { } file || _history is not null) return false;

        var blocks = file.BlockCount;
        await Task.Run(() => file.Scan());
        if (_disposed || !ReferenceEquals(file, _file)) return false;

        if (Document.Window is { } window) window.Grew();
        else if (file.BlockCount > blocks) Document.Grow(ContentDocument.Of(file, blocks));
        else return false;

        if (Document.Window is null && Document.Current.Length > _windowSize) await MoveIntoWindowAsync();
        return true;
    }

    /// <summary>
    /// Shows a log grown past what one document holds through a window onto the whole of it, standing where the reader is: the whole file
    /// scanned once more off the page, its earlier stretches then let go of.
    /// </summary>
    private async Task MoveIntoWindowAsync()
    {
        if (_onDisk is not { } path || _file is not { } shown) return;

        var whole = ContentFile.Open(path, shown.Encoding, _preamble, ContentFileAccess.ReadOnly);
        var caret = Editor.Caret;

        try
        {
            await Task.Run(() => whole.Scan());
        }
        catch
        {
            whole.Dispose();
            throw;
        }

        if (_disposed || !ReferenceEquals(shown, _file))
        {
            whole.Dispose();
            return;
        }

        ContentFileWindow.Open(whole, Document, caret, _windowSize);
        foreach (var file in _files) file.Dispose();
        _files.Clear();
        _files.Add(whole);
        _file = whole;

        Editor.MoveCaretTo(Shown.DocumentOffset(caret));
    }

    /// <summary>Puts the page at the live end: the last line on screen, a window onto a long log moved there first.</summary>
    public void ShowLiveEnd()
    {
        if (Document.Window is { } window && !window.Covers(window.Length, window.Length)) window.MoveTo(window.Length);
        Editor.ScrollToLine(Math.Max(0, Document.Current.LineCount - 1), ShownPlace.Nearest);
    }

    /// <summary>Lets go of every file the log is read over, and of the view of it.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Shown.Dispose();
        Editor.Dispose();

        foreach (var file in _files) file.Dispose();
        _files.Clear();
    }
}
