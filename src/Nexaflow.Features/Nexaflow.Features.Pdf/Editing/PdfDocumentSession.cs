using System.IO;
using Nexaflow.Features.Pdf.Reading;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;
using UglyToad.PdfPig;
using Nexaflow.IO.Documents.Pdf.Resources;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Printing;

namespace Nexaflow.Features.Pdf.Editing;

/// <summary>
/// The document a PDF tab shows and edits: the file, read as the text of the <c>pdf</c> language (<see cref="PdfAsText"/>), which is
/// the document — what the reader shows, the page thumbnails draw and a save writes. Every edit of its pages is an edit of that text
/// (<see cref="PdfPageEdits"/>), one step of its history to undo, and none touches a file until the document is saved, when the text
/// is written out as the file it says (<see cref="PdfFromText"/>).
/// <para>
/// The file stays open while the tab is: what its text holds back — pictures, fonts, colour profiles — is read from it as pages are
/// drawn, and handed back as the document is written. What an edit brings — another PDF's streams, a picture made a page or put in an
/// image's place — is held beside it (<see cref="PdfHeldStreams"/>), so nothing an edit needs is a file of its own. While there are
/// edits the file is held against writers, and a working copy of the document as it now stands is written in the background for what
/// reads the document whole.
/// </para>
/// <para>
/// An edit is worked out off the thread it is asked on, from the version the pages were when it was asked, and written on that thread
/// once it is — refused when the document has moved on meanwhile, since the pages it names are not the pages it would edit.
/// </para>
/// </summary>
internal sealed class PdfDocumentSession : IDisposable
{
    /// <summary>Why the drafts are on the disk directly: they are the session's own, in a folder of its own under the temp folder.</summary>
    private const string DraftFolder = "the session's drafts — working copies, a save under way — in its own folder under the temp folder";

    /// <summary>The runtime's file system the document is read, and saved, through.</summary>
    private readonly IVirtualFileSystem _vfs;

    private readonly Timer _idleTimer;
    private readonly CurrentDocument _document;
    private readonly Lock _gate = new();

    /// <summary>The file read whole, for what reads the document as a file: its properties, outline, scans, the assistant's reads.</summary>
    private PdfSourceDocument _base;

    /// <summary>The file the text was read from, open while the text holds back what it keeps.</summary>
    private PdfShownFile? _shown;

    /// <summary>The pages of the version last asked for, drawn as they are asked for.</summary>
    private PdfPageFacts? _pages;

    /// <summary>The version laid for anything but a printer last, and it as something to lay for paper (<see cref="PrintableOf"/>).</summary>
    private (ContentDocument Version, ContentPrint Print)? _printable;

    /// <summary>The thread the document's pages are laid, pictured and worked over on, once something has asked (<see cref="Paper"/>).</summary>
    private PaperThread? _paper;

    /// <summary>
    /// How many pages the document's paper keeps laid, the last asked for: as many as the Pages tab shows at once and a little more, so the
    /// margins, the cut lines and what a page draws, asked of a page just pictured, find it laid.
    /// </summary>
    private const int PagesKept = 24;

    /// <summary>Pages inserted from encrypted documents, by their objects: a save writes them plain.</summary>
    private readonly HashSet<long> _encrypted = [];

    private PdfWorkingCopy? _working;
    private string? _drafts;
    private int _nextDraft;
    private bool _disposed;

    /// <summary>Who holds the session open: the tab, and each conversion still reading its pages. It closes once the last lets go.</summary>
    private int _holders = 1;

    /// <summary>The tab has let go of its own hold.</summary>
    private int _tabGone;

    public PdfDocumentSession(string path, IVirtualFileSystem vfs)
    {
        _vfs = vfs;
        Path = path;
        _base = new PdfSourceDocument(path, vfs);
        _document = new CurrentDocument(this);
        Text.Changed += (_, _) => Settled();
        Text.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditedDocument.IsDirty)) DirtyChanged?.Invoke(Text.IsDirty);
        };

        // Thread-pool timer, not a DispatcherTimer: closing an idle document is background housekeeping and must not
        // depend on (or touch) the UI thread.
        _idleTimer = new Timer(_ => _base.CloseIfIdle(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>The file the tab shows.</summary>
    public string Path { get; private set; }

    /// <summary>The document: its text as it now stands, what was written so it can be taken back, and whether it was saved.</summary>
    public EditedDocument Text { get; } = new();

    /// <summary>What the file serves the pages that the text names and does not carry; null until it is open.</summary>
    public IPdfResources? Resources => _shown?.Resources;

    /// <summary>Whether the pages are not as the file has them.</summary>
    public bool IsDirty => Text.IsDirty;

    public bool CanUndo => Text.CanUndo;

    public bool CanRedo => Text.CanRedo;

    /// <summary>
    /// The document as it now stands, for what reads it whole — its properties and outline, its scans, the assistant's
    /// reads and searches: the file itself, or once it is edited the working copy of the edits.
    /// </summary>
    public IPdfDocumentAccess Document => _document;

    /// <summary>The pages of the document as it now stands, each drawn alone as it is asked for.</summary>
    public PdfPageFacts Pages
    {
        get
        {
            var current = Text.Current;
            lock (_gate)
            {
                if (_pages is { } kept && ReferenceEquals(kept.Document, current)) return kept;
                return _pages = new PdfPageFacts(current);
            }
        }
    }

    /// <summary>
    /// <paramref name="version"/> of the document as something to lay for paper, with what whoever read it serves (<see cref="Resources"/>): what
    /// its pages are pictured and worked over from on <see cref="Paper"/>. Made once for the version asked for last.
    /// </summary>
    public ContentPrint PrintableOf(ContentDocument version)
    {
        lock (_gate)
        {
            if (_printable is { } kept && ReferenceEquals(kept.Version, version)) return kept.Print;

            var print = new ContentPrint(System.IO.Path.GetFileName(Path), version, AvaloniaStyles.Light, new ContentInputs(PdfResources: Resources), PdfParser.Language)
            {
                PagesKept = PagesKept,
            };

            _printable = (version, print);
            return print;
        }
    }

    /// <summary>
    /// The thread the document's pages are laid, pictured and worked over on for anything but a printer — one request at a time, off the window's
    /// thread — made when something first asks, and let go of with the document.
    /// </summary>
    public PaperThread Paper
    {
        get
        {
            lock (_gate) return _paper ??= new PaperThread($"PDF pages of {System.IO.Path.GetFileName(Path)}");
        }
    }

    /// <summary>
    /// The pictures page <paramref name="index"/> of <paramref name="pages"/> — a version of the document — draws that are objects of it, in the
    /// order it draws them, each where it draws it, in points on the page as shown: the page as the engine works it over on <see cref="Paper"/>,
    /// once every picture it draws has arrived (<see cref="PdfPlacedPicture.On"/>).
    /// </summary>
    public async Task<IReadOnlyList<PdfPlacedPicture>> PicturesAsync(PdfPageFacts pages, int index, CancellationToken ct) =>
        PdfPlacedPicture.On((await this.Paper.WorkedOverAsync(this.PrintableOf(pages.Document), index, ct).ConfigureAwait(false)).Root);

    /// <summary>How many pages the document now has.</summary>
    public int PageCount => Pages.Count;

    /// <summary>The size, in points, page <paramref name="index"/> is shown at.</summary>
    public LayoutSize PageSize(int index) => Pages.Size(index);

    /// <summary>What <see cref="Document"/> reads changed. Raised on any thread.</summary>
    public event Action? DocumentChanged;

    /// <summary><see cref="IsDirty"/> changed.</summary>
    public event Action<bool>? DirtyChanged;

    /// <summary>The document was saved as another file, which it now is.</summary>
    public event Action<string>? Moved;

    /// <summary>
    /// The file was read — on opening, or again after a save — and what serves its pages is now its (<see cref="Resources"/>): raised
    /// before its text is the document, so whatever draws the pages has what they name before it draws them.
    /// </summary>
    public event Action? Opened;

    /// <summary>Reads the file as the text the tab shows; false when it cannot be read at all.</summary>
    public async Task<bool> OpenAsync(CancellationToken ct)
    {
        if (await PdfShownFile.OpenAsync(_vfs, Path, ct) is not { } shown) return false;

        lock (_gate)
        {
            if (_disposed)
            {
                shown.Dispose();
                return false;
            }

            _shown = shown;
        }

        Opened?.Invoke();
        Text.Load(shown.Text);
        return true;
    }

    // ── Edits ─────────────────────────────────────────────────────────────

    /// <summary>The pages at <paramref name="indices"/> moved together into <paramref name="gap"/>.</summary>
    /// <exception cref="PdfEditRefusedException">The file is open for writing elsewhere, or the document changed while the edit was worked out.</exception>
    public Task MoveAsync(IReadOnlyCollection<int> indices, int gap) =>
        EditAsync(version => PdfPageEdits.Moved(version, indices, gap));

    /// <summary>The pages at <paramref name="indices"/> deleted. A document keeps at least one page.</summary>
    /// <exception cref="PdfEditRefusedException">As <see cref="MoveAsync"/>.</exception>
    public Task DeleteAsync(IReadOnlyCollection<int> indices) =>
        EditAsync(version => PdfPageEdits.Deleted(version, indices));

    /// <summary>
    /// The pages at <paramref name="indices"/> each cut into <paramref name="count"/> equal parts the way <paramref name="direction"/>
    /// says, put in the order <paramref name="order"/> says (<see cref="PdfPageEdits.Split"/>). One edit.
    /// </summary>
    /// <exception cref="ArgumentException">A booklet is unfolded from parts other than halves, or a grid asked of a count that makes none.</exception>
    /// <exception cref="PdfEditRefusedException">As <see cref="MoveAsync"/>.</exception>
    public Task SplitAsync(IReadOnlyCollection<int> indices, int count, PdfSplitDirection direction, PdfSplitOrder order) =>
        EditAsync(version => PdfPageEdits.Split(version, indices, count, direction, order, Resources));

    /// <summary>
    /// How the page at <paramref name="index"/> is cut into <paramref name="count"/> parts the way <paramref name="direction"/> says: in
    /// a row, or for <see cref="PdfSplitDirection.Grid"/> a grid as many down as across.
    /// </summary>
    /// <exception cref="ArgumentException">A grid is asked of a count that makes none.</exception>
    public PdfSplitLayout Layout(int index, int count, PdfSplitDirection direction) => PdfPageEdits.Layout(PageSize(index), count, direction);

    /// <summary>
    /// The pages at <paramref name="indices"/>, in order, put <paramref name="count"/> to a sheet, or folded into a booklet's sides with
    /// <paramref name="booklet"/>, each sheet set on <paramref name="paper"/> (<see cref="PdfPageEdits.Merged"/>). One edit.
    /// </summary>
    /// <exception cref="ArgumentException">A count, booklet or cut the pages cannot be merged by.</exception>
    /// <exception cref="PdfEditRefusedException">As <see cref="MoveAsync"/>.</exception>
    public Task MergeAsync(IReadOnlyCollection<int> indices, int count, PdfSplitDirection direction, bool booklet, PdfMergePaper paper,
        PdfBookletCut cut = PdfBookletCut.Uncut) =>
        EditAsync(version => PdfPageEdits.Merged(version, indices, count, direction, booklet, paper, cut, Resources));

    /// <summary>The pages at <paramref name="indices"/> each set on paper as <paramref name="sizing"/> says. One edit.</summary>
    /// <exception cref="PdfEditRefusedException">As <see cref="MoveAsync"/>.</exception>
    public Task ResizeAsync(IReadOnlyCollection<int> indices, PdfPageSizing sizing) =>
        EditAsync(version => PdfPageEdits.OnPaper(version, indices, sizing, Resources));

    /// <summary>
    /// The pages at the indices <paramref name="content"/> holds each with its content — the box given for it, in points as the page is
    /// shown — moved, and made smaller where it must be, into the room <paramref name="margins"/> leave on its paper
    /// (<see cref="PdfPageEdits.WithinMargins"/>). One edit.
    /// </summary>
    /// <exception cref="PdfEditRefusedException">As <see cref="MoveAsync"/>.</exception>
    public Task SetMarginsAsync(IReadOnlyDictionary<int, LayoutRect> content, PdfMargins margins, bool sameScale) =>
        EditAsync(version => PdfPageEdits.WithinMargins(version, content, margins, sameScale, Resources));

    /// <summary>
    /// <paramref name="picture"/> put in place of image <paramref name="image"/>, wherever the document draws it. One edit, undone as
    /// any other, and saved with the document.
    /// </summary>
    /// <exception cref="ArgumentException">The document has no image <paramref name="image"/>.</exception>
    /// <exception cref="PdfEditRefusedException">As <see cref="MoveAsync"/>.</exception>
    public Task ReplaceImageAsync(long image, PdfHeldImage picture) =>
        EditAsync(version => PdfPageEdits.ImageReplaced(version, image, picture));

    /// <summary>What a picture made a page, or put in an image's place, is held by: the streams beside the file's.</summary>
    /// <exception cref="InvalidOperationException">The file is not open.</exception>
    public PdfHeldStreams Held => _shown?.Held ?? throw new InvalidOperationException("The document is not open.");

    /// <summary>
    /// Every page of each PDF at <paramref name="paths"/>, in order, inserted into <paramref name="gap"/> — one edit.
    /// </summary>
    /// <exception cref="PdfEditRefusedException">A file cannot be read or has an XFA form, the file is open for writing elsewhere, or the document changed meanwhile.</exception>
    public async Task InsertPdfsAsync(int gap, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var held = Held;
        var texts = new List<string>();
        var encrypted = new List<bool>();
        foreach (var path in paths)
        {
            var read = await Task.Run<(string Text, bool Encrypted)?>(async () =>
            {
                Stream stream;
                try
                {
                    stream = await _vfs.OpenReadAsync(path, ReadIntent.Random, ct).ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    return null;
                }

                using var other = PdfOpening.TryOpen(stream, ct);
                return other is null ? null : (PdfAsText.Read(other, held, ct).Text, other.IsEncrypted);
            }, ct);

            if (read is not var (text, locked)) throw new PdfEditRefusedException(path, PdfEditRefusal.Unreadable);
            texts.Add(text);
            encrypted.Add(locked);
        }

        var before = Pages;
        try
        {
            await EditAsync(version => PdfPageEdits.Inserted(version, gap, texts, Resources));
        }
        catch (PdfInsertRefusedException refused)
        {
            throw new PdfEditRefusedException(refused.Document is { } which ? paths[which] : Path, PdfEditRefusal.XfaForm, refused);
        }

        if (!encrypted.Contains(true)) return;

        // The pages each document brought, in order, stand where they were put: those of an encrypted one are written plain.
        var now = Pages;
        var at = Math.Clamp(gap, 0, before.Count);
        for (var source = 0; source < texts.Count; source++)
        {
            var count = PdfObjects.Of(ContentDocument.Of(texts[source])).PageCount;
            if (encrypted[source])
            {
                for (var page = at; page < at + count; page++)
                    if (now.PageObject(page) is { } made) _encrypted.Add(made);
            }

            at += count;
        }
    }

    /// <summary>
    /// Each picture at <paramref name="paths"/>, in order, inserted into <paramref name="gap"/> as a page of its own the size of its
    /// neighbour — one edit. In a tagged document each is a figure, its file name what it says it shows.
    /// </summary>
    /// <exception cref="PdfEditRefusedException">A file is not a picture this machine can decode, the file is open for writing elsewhere, or the document changed meanwhile.</exception>
    public async Task InsertImagesAsync(int gap, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var held = Held;
        var count = PageCount;
        var size = count == 0 ? PdfPaper.A4.Size : PageSize(Math.Clamp(gap > 0 ? gap - 1 : gap, 0, count - 1));
        var pictures = new List<PdfPicturePage>();
        foreach (var path in paths)
        {
            try
            {
                var bytes = await _vfs.ReadAllBytesAsync(path, ct);
                pictures.Add(await Task.Run(() => PdfHeldPictures.Page(held, bytes, size, System.IO.Path.GetFileName(path)), ct));
            }
            catch (NotSupportedException notAPicture)
            {
                throw new PdfEditRefusedException(path, PdfEditRefusal.NotAPicture, notAPicture);
            }
        }

        await EditAsync(version => PdfPageEdits.PicturesInserted(version, gap, pictures));
    }

    public void Undo()
    {
        if (Text.CanUndo) Text.Undo(EditState.For(Text.Current));
    }

    public void Redo()
    {
        if (Text.CanRedo) Text.Redo(EditState.For(Text.Current));
    }

    /// <summary>
    /// An edit worked out by <paramref name="make"/> from the document as it is asked, off this thread, then written on it as one step to
    /// undo — the file held against writers first, when it is the first. Nothing, where the edit changes nothing.
    /// </summary>
    /// <exception cref="PdfEditRefusedException">The file is open for writing elsewhere, or the document changed while the edit was worked out.</exception>
    private async Task EditAsync(Func<ContentDocument, ContentChange?> make)
    {
        var version = Text.Current;
        var change = await Task.Run(() => make(version));
        if (change is null) return;
        if (!ReferenceEquals(Text.Current, version)) throw new PdfEditRefusedException(Path, PdfEditRefusal.Superseded);

        if (!Text.IsDirty) HoldFile();
        Text.Write(change);
    }

    // ── Saving ────────────────────────────────────────────────────────────

    /// <summary>
    /// What saving changes about the file beyond its pages: an encrypted document is written plain, and a signed one is written anew,
    /// which invalidates its signatures.
    /// </summary>
    public async Task<PdfSaveWarnings> WarningsAsync(CancellationToken ct)
    {
        var warnings = PdfSaveWarnings.None;
        var pages = Pages;
        if (_shown is { Document.IsEncrypted: true }
            || Enumerable.Range(0, pages.Count).Any(index => pages.PageObject(index) is { } page && _encrypted.Contains(page)))
            warnings |= PdfSaveWarnings.Encrypted;

        if (await _base.ReadAsync(scope => PdfDocumentFacts.IsSigned(scope.Document), ct))
            warnings |= PdfSaveWarnings.Signed;

        return warnings;
    }

    /// <summary>
    /// The document as it now stands — every edit in it — written to <paramref name="path"/>, the file untouched: for a save, and for a
    /// reader of the whole document that must not share the tab's file, such as a job that runs on after the tab is closed.
    /// </summary>
    [LocalDiskOnly("a copy written beside the file on this disk, or in the session's drafts")]
    public async Task WriteCopyAsync(string path, CancellationToken ct)
    {
        var version = Text.Current;
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        await WriteAsync(version, output, ct);
    }

    /// <summary><paramref name="version"/> of the text written into <paramref name="output"/> as the file it says, off this thread.</summary>
    private Task WriteAsync(ContentDocument version, Stream output, CancellationToken ct)
    {
        var held = Held;
        return Task.Run(() => PdfFromText.Write(version.ToString(), held, output, ct), ct);
    }

    /// <summary>
    /// Writes the document over its own file, or as <paramref name="target"/>, which it then is. A file inside an archive is written
    /// back into it. The file is read again once written: its text, as the tab now shows it, with nothing to take back.
    /// </summary>
    /// <exception cref="IOException">The file could not be written, or read back.</exception>
    /// <exception cref="UnauthorizedAccessException">The file, or its archive, cannot be written.</exception>
    public async Task SaveAsync(string? target, CancellationToken ct)
    {
        var destination = target ?? Path;
        var over = string.Equals(destination, Path, StringComparison.OrdinalIgnoreCase);

        // On this disk the document is written beside the file and swapped in; anywhere else it is written in the drafts and put in
        // place through the file system, whole — on a location too, though Windows shows it as a folder: Windows cannot swap a file in
        // there, and would not keep its permissions.
        var real = _vfs.IsOnLocation(destination) ? null : _vfs.ResolveOnDisk(destination);
        var written = real is null
            ? System.IO.Path.Combine(Drafts(), $"saving-{Interlocked.Increment(ref _nextDraft)}.pdf")
            : real + ".nexatmp";

        try
        {
            await WriteCopyAsync(written, ct);

            // The file written over is read whole no longer, and held against writers no longer, so it can be swapped. The text's own
            // reading of it lets it be (PdfShownFile), and goes on reading it until the file written is read in its place.
            if (over)
            {
                await _base.CloseAsync();
                _base.Release();
            }

            try
            {
                if (real is null) await PutInPlaceAsync(written, destination, ct);
                else SwapOnDisk(written, real);
            }
            catch when (over && IsDirty)
            {
                // Not written over: the file is as it was, and held again while the edits depend on it.
                try { _base.Hold(); }
                catch (IOException) { }
                throw;
            }
        }
        finally
        {
            TryDelete(written);
        }

        await ReopenAsync(destination, ct);
    }

    /// <summary>The copy written in the drafts made <paramref name="destination"/>'s content, whole or not at all.</summary>
    private async Task PutInPlaceAsync(string written, string destination, CancellationToken ct)
    {
        await using var write = await _vfs.BeginWriteAsync(destination, WriteMode.Replace, ct: ct);
        await using (var copy = await _vfs.OpenReadAsync(written, ReadIntent.Sequential, ct))
            await copy.CopyToAsync(write.Content, ct);
        await write.CommitAsync(ct);
    }

    /// <summary>The copy written beside a file on this disk swapped in for it.</summary>
    [LocalDiskOnly("a file on this disk and the copy written beside it")]
    private static void SwapOnDisk(string written, string real)
    {
        if (File.Exists(real)) File.Replace(written, real, null);
        else File.Move(written, real);
    }


    /// <summary>
    /// After a save: the file written is read as the text the tab shows, every step before it let go — the history starts again from
    /// it — along with what the edits needed: the file before, its working copy and the drafts.
    /// </summary>
    private async Task ReopenAsync(string path, CancellationToken ct)
    {
        var moved = !string.Equals(path, Path, StringComparison.OrdinalIgnoreCase);
        var shown = await PdfShownFile.OpenAsync(_vfs, path, ct) ?? throw new IOException($"'{path}' was written but cannot be read back.");

        PdfShownFile? before;
        PdfSourceDocument read;
        lock (_gate)
        {
            before = _shown;
            _shown = shown;
            _pages = null;
            _printable = null;
            read = _base;
            _base = new PdfSourceDocument(path, _vfs);
            Path = path;
        }

        read.Dispose();
        _working?.Dispose();
        _working = null;
        _encrypted.Clear();
        DeleteDrafts();

        // What serves the pages first, then the text it serves, so the two are never shown apart; the file before is let go of once
        // nothing reads it.
        Opened?.Invoke();
        Text.Load(shown.Text);
        before?.Dispose();
        if (moved) Moved?.Invoke(path);
    }

    /// <summary>The tab lets go of the session: it closes, unless a conversion still reading its pages holds it — then once that lets go.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _tabGone, 1) == 0) LetGo();
    }

    /// <summary>
    /// Holds the session open — its file and drafts — until the handle is disposed, past the tab's own close: for work that reads the
    /// pages after the tab may be gone.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The session has closed.</exception>
    public IDisposable Hold()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _holders++;
        }

        return new Holding(this);
    }

    /// <summary>Lets go of one hold; the last closes the session — its file, its working copy and its drafts.</summary>
    private void LetGo()
    {
        PdfShownFile? shown;
        lock (_gate)
        {
            if (_disposed || --_holders > 0) return;
            _disposed = true;
            shown = _shown;
            _shown = null;
        _pages = null;
        _printable = null;
        }

        _paper?.Dispose();

        _idleTimer.Dispose();
        _working?.Dispose();
        _base.Dispose();
        shown?.Dispose();
        DeleteDrafts();
    }

    /// <summary>A hold on the session, let go once.</summary>
    private sealed class Holding(PdfDocumentSession session) : IDisposable
    {
        private int _letGo;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _letGo, 1) == 0) session.LetGo();
        }
    }

    // ── Inside ────────────────────────────────────────────────────────────

    /// <summary>
    /// After the text changed: the working copy is written again — or let go, when the pages are back as the file has them.
    /// </summary>
    private void Settled()
    {
        if (_disposed || _shown is null) return;

        if (IsDirty)
        {
            Working().Request(Text.Current);
        }
        else
        {
            _working?.Clear();
            DocumentChanged?.Invoke();
        }
    }

    private PdfWorkingCopy Working()
    {
        if (_working is not null) return _working;

        _working = new PdfWorkingCopy(Drafts(), WriteAsync, path => new PdfSourceDocument(path, _vfs));
        _working.Written += _ => DocumentChanged?.Invoke();
        return _working;
    }

    /// <summary>Holds the file the text holds back against writers: its pictures and fonts are read from it until it is saved.</summary>
    /// <exception cref="PdfEditRefusedException">Another program has it open for writing.</exception>
    private void HoldFile()
    {
        try
        {
            _base.Hold();
        }
        catch (IOException ex)
        {
            throw new PdfEditRefusedException(Path, PdfEditRefusal.InUse, ex);
        }
    }

    /// <summary>The session's own draft folder, made when first needed.</summary>
    private string Drafts() =>
        _drafts ??= System.IO.Path.GetDirectoryName(DraftLocation.NewFile("pages.pdf"))!;

    /// <summary>The session's draft folder while it has one — working copies, a save under way; null once they are let go.</summary>
    internal string? DraftsFolder => _drafts;

    [LocalDiskOnly(DraftFolder)]
    private void DeleteDrafts()
    {
        if (_drafts is null) return;
        try { Directory.Delete(_drafts, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _drafts = null;
    }

    [LocalDiskOnly(DraftFolder)]
    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The document as it now stands, for every whole-document reader to hold: each read goes to the file, or to the
    /// working copy of the edits once it is written — and again to the next copy should the one it found be replaced
    /// while it waited.
    /// </summary>
    private sealed class CurrentDocument(PdfDocumentSession session) : IPdfDocumentAccess
    {
        public async Task<T?> ReadAsync<T>(Func<PdfDocumentScope, T> read, CancellationToken ct)
        {
            while (true)
            {
                if (!session.IsDirty || session._working is not { } working)
                    return await session._base.ReadAsync(read, ct).ConfigureAwait(false);

                var copy = await working.Current.WaitAsync(ct).ConfigureAwait(false);
                if (copy is null || copy.IsDisposed)
                {
                    if (working.Current.IsCompleted && working.Current.Result is null)
                        return await session._base.ReadAsync(read, ct).ConfigureAwait(false);
                    continue;
                }

                var result = await copy.ReadAsync(read, ct).ConfigureAwait(false);
                if (!copy.IsDisposed) return result;
            }
        }
    }
}

/// <summary>
/// The file a document's text was read from, open for as long as the text is shown: its text, what it holds back (<see cref="Held"/>),
/// and what serves its pages from it (<see cref="Resources"/>).
/// </summary>
internal sealed class PdfShownFile : IDisposable
{
    private PdfShownFile(PdfDocument document, string text)
    {
        Document = document;
        Text = text;
        Held = PdfHeldStreams.Of(document);
        Resources = PdfDocumentResources.Of(document);
    }

    /// <summary>The file, as PdfPig reads it.</summary>
    public PdfDocument Document { get; }

    /// <summary>The file written out as the text of the <c>pdf</c> language.</summary>
    public string Text { get; }

    /// <summary>The streams the text holds back, and those edits add beside them.</summary>
    public PdfHeldStreams Held { get; }

    /// <summary>What serves the pages what the text names and does not carry.</summary>
    public PdfDocumentResources Resources { get; }

    /// <summary>
    /// The file at <paramref name="path"/> read as text, open; null where it cannot be read as a PDF at all. A file on this disk is read
    /// letting another write it in place whole (<see cref="Shared"/>), so the document's own save can swap the file it writes in.
    /// </summary>
    public static Task<PdfShownFile?> OpenAsync(IVirtualFileSystem vfs, string path, CancellationToken ct) => Task.Run(async () =>
    {
        Stream stream;
        try
        {
            stream = (!vfs.IsOnLocation(path) && vfs.ResolveOnDisk(path) is { } real ? Shared(real) : null)
                     ?? await vfs.OpenReadAsync(path, ReadIntent.Random, ct).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }

        if (PdfOpening.TryOpen(stream, ct) is not { } document) return null;
        try
        {
            return new PdfShownFile(document, PdfAsText.Read(document, ct).Text);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            document.Dispose();
            return null;
        }
    }, ct);

    /// <summary>
    /// A file on this disk opened to be read at random, letting others read it, write it, and swap another in for it: Windows keeps what
    /// this reads as it was until it is closed, so the file a save writes takes its place while the text read from it is still shown.
    /// Null where no file is there.
    /// </summary>
    [LocalDiskOnly("the PDF a tab shows, read where it is on this disk while a save swaps the file written in for it")]
    private static FileStream? Shared(string real) =>
        File.Exists(real) ? new(real, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess) : null;

    public void Dispose()
    {
        try { Document.Dispose(); }
        catch (ObjectDisposedException) { }
    }
}
