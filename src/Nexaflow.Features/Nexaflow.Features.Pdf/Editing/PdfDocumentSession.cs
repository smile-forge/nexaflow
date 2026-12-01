using System.IO;
using System.Windows;
using Nexaflow.Features.Pdf.Document;
using Nexaflow.Features.Pdf.Reading;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.IO.Common;
using UglyToad.PdfPig.Writer;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Interaction;

namespace Nexaflow.Features.Pdf.Editing;

/// <summary>
/// The document a PDF tab shows and edits: the file opened, the PDFs and pictures inserted into it, and its pages in their
/// current order — what the reader and the page thumbnails draw from, page by page, each from its own source.
/// <para>
/// Edits are staged: each makes a new arrangement, kept in a history to undo, and none touches a file until the document
/// is saved. While there are edits the files they depend on are held against writers, and a working copy of the document
/// as it now stands is written in the background for what reads the document whole. The pictures inserted, and the
/// working copies, are written in a draft folder of the session's own, deleted when it is saved or closed.
/// </para>
/// </summary>
internal sealed class PdfDocumentSession : IDisposable
{
    private static readonly PdfSourceId WorkingCopies = new(-1);

    /// <summary>Why the drafts are on the disk directly: they are the session's own, in a folder of its own under the temp folder.</summary>
    private const string DraftFolder = "the session's drafts — inserted pictures, working copies — in its own folder under the temp folder";

    /// <summary>How near its place, in points, a page's content may be and be left where it is.</summary>
    private const double InPlace = 0.05;

    /// <summary>The runtime's file system the documents are read, and saved, through.</summary>
    private readonly IVirtualFileSystem _vfs;

    private readonly Dictionary<PdfSourceId, PdfSourceDocument> _sources = new();
    private readonly Dictionary<PdfSourceId, PdfSourceFile> _files = new();
    private readonly Timer _idleTimer;
    private readonly CurrentDocument _document;
    private SnapshotHistory<PdfPageArrangement> _history = new(PdfPageArrangement.Empty);
    private PdfPageArrangement _saved = PdfPageArrangement.Empty;
    private PdfWorkingCopy? _working;
    private string? _drafts;
    private int _nextSource;
    private int _nextPage;
    private int _nextDraft;
    private bool _disposed;

    /// <summary>Who holds the session open: the tab, and each conversion still reading its pages. It closes once the last lets go.</summary>
    private int _holders = 1;

    /// <summary>The tab has let go of its own hold.</summary>
    private int _tabGone;

    public PdfDocumentSession(string path, IVirtualFileSystem vfs)
    {
        _vfs = vfs;
        Base = AddSource(path, new PdfSourceFile(path, null));
        _document = new CurrentDocument(this);

        // Thread-pool timer, not a DispatcherTimer: closing an idle document is background housekeeping and must not
        // depend on (or touch) the UI thread.
        _idleTimer = new Timer(_ => CloseIdle(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>The file the tab shows.</summary>
    public PdfSourceDocument Base { get; private set; }

    /// <summary>The pages, in order.</summary>
    public PdfPageArrangement Arrangement => _history.Current;

    /// <summary>Whether the pages are not as the file has them.</summary>
    public bool IsDirty => !Arrangement.Equals(_saved);

    public bool CanUndo => _history.CanUndo;

    public bool CanRedo => _history.CanRedo;

    /// <summary>
    /// The document as it now stands, for what reads it whole — its properties and outline, its scans, the assistant's
    /// reads and searches: the file itself, or once it is edited the working copy of the edits.
    /// </summary>
    public IPdfDocumentAccess Document => _document;

    /// <summary>The pages were rearranged: the arrangement before, and now. Raised on the thread that edited.</summary>
    public event Action<PdfPageArrangement, PdfPageArrangement>? Changed;

    /// <summary>What <see cref="Document"/> reads changed. Raised on any thread.</summary>
    public event Action? DocumentChanged;

    /// <summary><see cref="IsDirty"/> changed.</summary>
    public event Action<bool>? DirtyChanged;

    /// <summary>The document was saved as another file, which it now is.</summary>
    public event Action<string>? Moved;

    /// <summary>
    /// Reads the file's pages; false when it cannot be read at all.
    /// </summary>
    public async Task<bool> OpenAsync(CancellationToken ct)
    {
        var slots = await Base.ReadSlotsAsync(ct);
        if (slots is null) return false;

        var pages = PdfPageArrangement.Of(slots.Pages.Select(slot => new PdfArrangedPage(NewPageId(), Base.Id, slot.Number)));
        _history = new SnapshotHistory<PdfPageArrangement>(pages);
        _saved = pages;
        return true;
    }

    public PdfSourceDocument Source(PdfSourceId id)
    {
        lock (_sources) return _sources[id];
    }

    /// <summary>
    /// Every source whose pages are read, as the page source reads them.
    /// </summary>
    public IReadOnlyDictionary<PdfSourceId, PdfOpenedSource> Opened()
    {
        lock (_sources)
        {
            return _sources.Values
                .Where(source => source.Slots is not null)
                .ToDictionary(source => source.Id, source => new PdfOpenedSource(source, source.Slots!));
        }
    }

    /// <summary>
    /// The size, in points, of the page at <paramref name="index"/> as it is shown — of its part, for a part of a page; of
    /// its sheet, for pages merged.
    /// </summary>
    public Size PageSize(int index) => Arrangement[index].Sheet.ShownSize(ShownSize);

    /// <summary>How large page <paramref name="number"/> of <paramref name="source"/> is shown, in points.</summary>
    private Size ShownSize(PdfSourceId source, int number)
    {
        var slots = Source(source).Slots!.Pages;
        var at = number - 1;
        return at >= 0 && at < slots.Count && slots[at].Number == number
            ? slots[at].Size
            : slots.First(slot => slot.Number == number).Size;
    }

    // ── Edits ─────────────────────────────────────────────────────────────

    /// <summary>The pages at <paramref name="indices"/> moved together into <paramref name="gap"/>.</summary>
    public void Move(IReadOnlyCollection<int> indices, int gap) => Commit(Arrangement.Move(indices, gap));

    /// <summary>The pages at <paramref name="indices"/> deleted. A document keeps at least one page.</summary>
    public void Delete(IReadOnlyCollection<int> indices) => Commit(Arrangement.Remove(indices));

    /// <summary>
    /// The pages at <paramref name="indices"/> each cut into <paramref name="count"/> equal parts the way
    /// <paramref name="direction"/> says — a part of a page cut into parts of itself — put in the order
    /// <paramref name="order"/> says: each page's parts in its place, as they lie; or, for a folded booklet's sheets printed two
    /// to a side, unfolded into reading order; or, for sheets printed on both sides and cut into leaves, each leaf's front then
    /// its back — those two where the first of the pages was. One edit.
    /// </summary>
    /// <exception cref="ArgumentException">A booklet is unfolded from parts other than halves, or a grid asked of a count that makes none.</exception>
    public void Split(IReadOnlyCollection<int> indices, int count, PdfSplitDirection direction, PdfSplitOrder order)
    {
        var sheets = indices.Distinct().Order().ToList();
        var layouts = sheets.ToDictionary(index => index, index => Layout(index, count, direction));
        IReadOnlyList<PdfSheet?> PartsOf(int index) => Arrangement[index].Sheet.Split(layouts[index], ShownSize);

        switch (order)
        {
            case PdfSplitOrder.FoldedBooklet:
                if (layouts.Values.Any(layout => layout.Count != 2))
                    throw new ArgumentException("A booklet is unfolded from sheets of two pages.", nameof(order));

                // A blank half — of a booklet's last sheet, padded out — stays in its place until the halves are in reading
                // order, and is no page after.
                Commit(Arrangement.Replace(sheets, Pages(PdfBooklet.Unfold(sheets.SelectMany(PartsOf).ToList()))));
                return;

            case PdfSplitOrder.DoubleSidedCut:
                Commit(Arrangement.Replace(sheets, Pages(PdfCutLeaves.Order(sheets.Select(index => (PartsOf(index), layouts[index].Columns)).ToList()))));
                return;
        }

        // Last first, so the pages before each one replaced are still where the indices say.
        var split = Arrangement;
        for (var at = sheets.Count - 1; at >= 0; at--)
            split = split.Replace([sheets[at]], Pages(PartsOf(sheets[at])));
        Commit(split);
    }

    /// <summary>
    /// How the page at <paramref name="index"/> is cut into <paramref name="count"/> parts the way <paramref name="direction"/>
    /// says: in a row, or for <see cref="PdfSplitDirection.Grid"/> a grid as many down as across.
    /// </summary>
    /// <exception cref="ArgumentException">A grid is asked of a count that makes none.</exception>
    public PdfSplitLayout Layout(int index, int count, PdfSplitDirection direction) => direction == PdfSplitDirection.Grid
        ? PdfSplitLayout.Square(count) ?? throw new ArgumentException($"{count} parts make no grid as many down as across.", nameof(direction))
        : PdfSplitLayout.Strip(count, SplitsAcross(index, direction));

    /// <summary>Each of <paramref name="sheets"/> that holds anything, as a page of its own.</summary>
    private List<PdfArrangedPage> Pages(IEnumerable<PdfSheet?> sheets) =>
        sheets.OfType<PdfSheet>().Select(sheet => new PdfArrangedPage(NewPageId(), sheet)).ToList();

    /// <summary>
    /// Whether the page at <paramref name="index"/> is cut <paramref name="direction"/> into parts side by side — for
    /// <see cref="PdfSplitDirection.Auto"/>, when it is wider than it is tall — rather than one above another.
    /// </summary>
    public bool SplitsAcross(int index, PdfSplitDirection direction) => direction switch
    {
        PdfSplitDirection.Across => true,
        PdfSplitDirection.Down   => false,
        _                        => PageSize(index) is var size && size.Width >= size.Height,
    };

    /// <summary>
    /// The pages at <paramref name="indices"/>, in order, put <paramref name="count"/> to a sheet — each sheet where the
    /// first of its pages was, a last one short of pages leaving its cells empty; or, with <paramref name="booklet"/>, taken
    /// as a booklet's pages in reading order and folded into its sides, two to a sheet, where the first of them was. Each
    /// page is centred in a cell the size of the largest; the sheet is then set on <paramref name="paper"/>. One edit.
    /// </summary>
    public void Merge(IReadOnlyCollection<int> indices, int count, PdfSplitDirection direction, bool booklet, PdfMergePaper paper,
        PdfBookletCut cut = PdfBookletCut.Uncut)
    {
        if (count < 2)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Pages are merged two to a sheet or more.");
        if (booklet && count != 2)
            throw new ArgumentException("A booklet is folded into sheets of two pages.", nameof(booklet));
            if (!booklet && cut != PdfBookletCut.Uncut)
                throw new ArgumentException("Only a booklet's sheets are printed two to a paper and cut.", nameof(cut));

        var pages = indices.Distinct().Order().ToList();
        if (booklet)
        {
            var halves = PdfBooklet.Fold(pages.Select(index => Arrangement[index].Sheet).ToList());
            var cell = Largest(halves);
            var across = PutsSideBySide(cell, direction);
            var sides = halves.Chunk(2).Select(side => PdfSheet.Merged(side, across, cell, ShownSize)).ToList();

            // Two booklet sheets to a paper go across its longer side, so the cut between them runs along it.
            var spread = Largest(sides);
            var printed = PdfBooklet.OnPapers(sides, cut)
                .Select(face => face.Count == 1 ? face[0]! : PdfSheet.Merged(face, PutsSideBySide(spread, PdfSplitDirection.Auto), spread, ShownSize))
                .Select(sheet => new PdfArrangedPage(NewPageId(), OnPaper(sheet, paper, cell)))
                .ToList();
            Commit(Arrangement.Replace(pages, printed));
            return;
        }

        // Last first, so the pages before each group replaced are still where the indices say.
        var groups = pages.Chunk(count).ToList();
        var merged = Arrangement;
        for (var at = groups.Count - 1; at >= 0; at--)
        {
            var sheets = groups[at].Select(index => (PdfSheet?)Arrangement[index].Sheet)
                .Concat(Enumerable.Repeat<PdfSheet?>(null, count - groups[at].Length))
                .ToList();
            var cell = Largest(sheets);
            var sheet = OnPaper(PdfSheet.Merged(sheets, PutsSideBySide(cell, direction), cell, ShownSize), paper, cell);
            merged = merged.Replace(groups[at], [new PdfArrangedPage(NewPageId(), sheet)]);
        }

        Commit(merged);
    }

    /// <summary>The pages at <paramref name="indices"/> each set on paper as <paramref name="sizing"/> says. One edit.</summary>
    public void Resize(IReadOnlyCollection<int> indices, PdfPageSizing sizing)
    {
        var pages = indices.Distinct().Order().ToList();
        var resized = Arrangement;
        foreach (var index in pages)
        {
            var sheet = Arrangement[index].Sheet;
            var (place, paper) = sizing.SetOnPaper(sheet.ShownSize(ShownSize));
            resized = resized.Replace([index], [new PdfArrangedPage(NewPageId(), sheet.Transformed(place, paper, ShownSize))]);
        }

        Commit(resized);
    }

    /// <summary>
    /// The pages at the indices <paramref name="content"/> holds each with its content — the box given for it, in points as
    /// the page is shown, and nothing outside it — moved, and made smaller where it must be, into the room
    /// <paramref name="margins"/> leave on its paper, which keeps its size. With <paramref name="sameScale"/> every page is made as small as the smallest must be.
    /// One edit; a page the margins leave no room on, or whose content is already in place, stays as it is.
    /// </summary>
    public void SetMargins(IReadOnlyDictionary<int, Rect> content, PdfMargins margins, bool sameScale)
    {
        var pages = content.Keys.Order().ToList();
        var placements = margins.Placements(pages.Select(index => (content[index], PageSize(index))).ToList(), sameScale);
        var placed = Arrangement;
        for (var at = 0; at < pages.Count; at++)
        {
            if (placements[at] is not { } place || place.IsCloseTo(PdfPageTransform.Identity, InPlace)) continue;

            // Only the content is moved: what lies outside it — the ends of the marks a sheet was cut by, kept at a page's edges
            // — goes, rather than coming along into the page.
            var index = pages[at];
            var box = content[index];
            if (Arrangement[index].Sheet.Cropped(box, ShownSize) is not { } cropped) continue;
            var moved = cropped.Transformed(PdfPageTransform.Translate(box.X, box.Y).Then(place), PageSize(index), ShownSize);
            placed = placed.Replace([index], [new PdfArrangedPage(NewPageId(), moved)]);
        }

        Commit(placed);
    }

    /// <summary>
    /// <paramref name="replacement"/> put in place of <paramref name="image"/>, wherever the document draws it — the picture
    /// filling the place each drawing of it had. One edit, undone as any other, and saved with the document.
    /// </summary>
    /// <exception cref="InvalidOperationException">The image's source is no longer one of the document's.</exception>
    public void ReplaceImage(PdfImageKey image, PdfImageReplacement replacement)
    {
        lock (_sources)
        {
            if (!_sources.ContainsKey(image.Source))
                throw new InvalidOperationException("The image's document is no longer one this document is made from.");
        }

        Commit(Arrangement.WithImage(image, replacement, NewPageId));
    }

    /// <summary>
    /// Whether pages in cells <paramref name="cell"/> large are merged <paramref name="direction"/> side by side — for
    /// <see cref="PdfSplitDirection.Auto"/>, when they are taller than they are wide, so a sheet of them splits back the
    /// way they were put — rather than one above another.
    /// </summary>
    public static bool PutsSideBySide(Size cell, PdfSplitDirection direction) => direction switch
    {
        PdfSplitDirection.Across => true,
        PdfSplitDirection.Down   => false,
        _                        => cell.Height >= cell.Width,
    };

    /// <summary>The cell every one of <paramref name="sheets"/> fits in: the widest one's width, the tallest one's height.</summary>
    private Size Largest(IEnumerable<PdfSheet?> sheets)
    {
        var sizes = sheets.OfType<PdfSheet>().Select(sheet => sheet.ShownSize(ShownSize)).ToList();
        return new Size(sizes.Max(size => size.Width), sizes.Max(size => size.Height));
    }

    /// <summary><paramref name="sheet"/> set on the paper asked for — the pages' own being one <paramref name="cell"/> large.</summary>
    private PdfSheet OnPaper(PdfSheet sheet, PdfMergePaper paper, Size cell)
    {
        if ((paper.OfThePages ? cell : paper.Paper) is not { } on) return sheet;

        var (place, size) = new PdfPageSizing(on, PdfOrientation.Auto, PdfContentFit.Scale).SetOnPaper(sheet.ShownSize(ShownSize));
        return sheet.Transformed(place, size, ShownSize);
    }

    /// <summary>
    /// Every page of each PDF at <paramref name="paths"/>, in order, inserted into <paramref name="gap"/> — one edit.
    /// </summary>
    /// <exception cref="PdfEditRefusedException">A file cannot be read, has an XFA form, or is open for writing elsewhere.</exception>
    public async Task InsertPdfsAsync(int gap, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var added = new List<PdfSourceDocument>();
        var pages = new List<PdfArrangedPage>();
        try
        {
            foreach (var path in paths)
            {
                var source = new PdfSourceDocument(new PdfSourceId(Interlocked.Increment(ref _nextSource)), path, _vfs);
                added.Add(source);

                if (await source.ReadSlotsAsync(ct) is not { } slots)
                    throw new PdfEditRefusedException(path, PdfEditRefusal.Unreadable);
                if (await source.ReadAsync(scope => PdfDocumentFacts.HasXfa(scope.Document), ct))
                    throw new PdfEditRefusedException(path, PdfEditRefusal.XfaForm);

                pages.AddRange(slots.Pages.Select(slot => new PdfArrangedPage(NewPageId(), source.Id, slot.Number)));
            }

            foreach (var source in added)
                Hold(source);
        }
        catch
        {
            foreach (var source in added)
                source.Dispose();
            throw;
        }

        foreach (var source in added)
            Register(source, new PdfSourceFile(source.Path, null));

        Commit(Arrangement.Insert(gap, pages));
    }

    /// <summary>
    /// Each picture at <paramref name="paths"/>, in order, inserted into <paramref name="gap"/> as a page of its own
    /// the size of its neighbour — one edit. In a tagged document each is a Figure, its file name its alternate text.
    /// </summary>
    /// <exception cref="PdfEditRefusedException">A file is not a picture this machine can decode.</exception>
    public async Task InsertImagesAsync(int gap, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var size = PageSize(gap > 0 ? gap - 1 : gap);
        var folder = Drafts();
        var added = new List<(PdfSourceDocument Source, string Picture)>();
        try
        {
            foreach (var path in paths)
            {
                var page = System.IO.Path.Combine(folder, $"picture-{Interlocked.Increment(ref _nextDraft)}.pdf");
                try
                {
                    var bytes = await _vfs.ReadAllBytesAsync(path, ct);
                    await Task.Run(() => WriteDraftPage(page, bytes, path, size, ct), ct);
                }
                catch (NotSupportedException ex)
                {
                    TryDelete(page);
                    throw new PdfEditRefusedException(path, PdfEditRefusal.NotAPicture, ex);
                }

                var source = new PdfSourceDocument(new PdfSourceId(Interlocked.Increment(ref _nextSource)), page, _vfs);
                added.Add((source, path));
                if (await source.ReadSlotsAsync(ct) is null)
                    throw new PdfEditRefusedException(path, PdfEditRefusal.NotAPicture);
            }
        }
        catch
        {
            foreach (var (source, _) in added)
            {
                source.Dispose();
                TryDelete(source.Path);
            }

            throw;
        }

        foreach (var (source, picture) in added)
            Register(source, new PdfSourceFile(source.Path, new AssembledContentTag("Figure", System.IO.Path.GetFileName(picture))));

        Commit(Arrangement.Insert(gap, added.Select(item => new PdfArrangedPage(NewPageId(), item.Source.Id, 1)).ToList()));
    }

    /// <summary>A picture written as a page of its own, in the drafts.</summary>
    [LocalDiskOnly(DraftFolder)]
    private static void WriteDraftPage(string page, byte[] picture, string from, Size size, CancellationToken ct)
    {
        using var output = new FileStream(page, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        PdfImagePageWriter.Write(picture, from, size, output, ct);
    }

    public void Undo()
    {
        var previous = Arrangement;
        if (_history.Undo()) Settled(previous);
    }

    public void Redo()
    {
        var previous = Arrangement;
        if (_history.Redo()) Settled(previous);
    }

    // ── Saving ────────────────────────────────────────────────────────────

    /// <summary>
    /// What saving changes about the file beyond its pages: an encrypted source is written plain, and a signed document
    /// is written anew, which invalidates its signatures.
    /// </summary>
    public async Task<PdfSaveWarnings> WarningsAsync(CancellationToken ct)
    {
        var warnings = PdfSaveWarnings.None;
        var used = Arrangement.Pages.SelectMany(page => page.Sheet.Pieces).Select(piece => piece.Source).Prepend(Base.Id).Distinct().ToList();
        foreach (var id in used)
        {
            var source = Source(id);
            if (await source.ReadAsync(scope => scope.Document.IsEncrypted, ct))
                warnings |= PdfSaveWarnings.Encrypted;
        }

        if (await Base.ReadAsync(scope => PdfDocumentFacts.IsSigned(scope.Document), ct))
            warnings |= PdfSaveWarnings.Signed;

        return warnings;
    }

    /// <summary>
    /// The document as it now stands — every edit in it — written to <paramref name="path"/>, the file and the tab's own
    /// copies untouched: for a save, and for a reader of the whole document that must not share the tab's copies, such
    /// as a job that runs on after the tab is closed.
    /// </summary>
    [LocalDiskOnly("a copy written beside the file on this disk, or in the session's drafts")]
    public Task WriteCopyAsync(string path, CancellationToken ct)
    {
        var arrangement = Arrangement;
        var files = Files();
        return Task.Run(async () =>
        {
            await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            await PdfArrangementWriter.WriteAsync(_vfs, arrangement, files, Base.Id, output, ct);
        }, ct);
    }

    /// <summary>
    /// Writes the document over its own file, or as <paramref name="target"/>, which it then is. A file inside an
    /// archive is written back into it.
    /// </summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file, or its archive, cannot be written.</exception>
    public async Task SaveAsync(string? target, CancellationToken ct)
    {
        var destination = target ?? Base.Path;
        // On this disk the document is written beside the file and swapped in; anywhere else it is written in the drafts
        // and put in place through the file system, whole — on a location too, though Windows shows it as a folder: Windows
        // cannot swap a file in there, and would not keep its permissions.
        var real = _vfs.IsOnLocation(destination) ? null : _vfs.ResolveOnDisk(destination);
        var written = real is null
            ? System.IO.Path.Combine(Drafts(), $"saving-{Interlocked.Increment(ref _nextDraft)}.pdf")
            : real + ".nexatmp";

        try
        {
            await WriteCopyAsync(written, ct);

            if (string.Equals(destination, Base.Path, StringComparison.OrdinalIgnoreCase))
            {
                await Base.CloseAsync();
                Base.Release();
            }

            if (real is null) await PutInPlaceAsync(written, destination, ct);
            else SwapOnDisk(written, real);
        }
        finally
        {
            TryDelete(written);
        }

        await RebaseAsync(destination, ct);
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
    /// After a save: the file written is the one source, its pages the arrangement's in order, each keeping its id; the
    /// history starts again from it, and everything the edits needed is let go.
    /// </summary>
    private async Task RebaseAsync(string path, CancellationToken ct)
    {
        var moved = !string.Equals(path, Base.Path, StringComparison.OrdinalIgnoreCase);
        var saved = new PdfSourceDocument(new PdfSourceId(Interlocked.Increment(ref _nextSource)), path, _vfs);
        if (await saved.ReadSlotsAsync(ct) is null)
        {
            saved.Dispose();
            throw new IOException($"'{path}' was written but cannot be read back.");
        }

        var previous = Arrangement;
        var rebased = PdfPageArrangement.Of(previous.Pages.Select((page, index) => new PdfArrangedPage(page.Id, saved.Id, index + 1)));

        List<PdfSourceDocument> released;
        lock (_sources)
        {
            released = _sources.Values.ToList();
            _sources.Clear();
            _files.Clear();
        }

        Base = saved;
        Register(saved, new PdfSourceFile(path, null));
        foreach (var source in released)
            source.Dispose();

        _working?.Dispose();
        _working = null;
        DeleteDrafts();

        _history = new SnapshotHistory<PdfPageArrangement>(rebased);
        _saved = rebased;

        Changed?.Invoke(previous, rebased);
        DocumentChanged?.Invoke();
        DirtyChanged?.Invoke(false);
        if (moved) Moved?.Invoke(path);
    }

    /// <summary>The tab lets go of the session: it closes, unless a conversion still reading its pages holds it — then once that lets go.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _tabGone, 1) == 0) LetGo();
    }

    /// <summary>
    /// Holds the session open — its sources and drafts — until the handle is disposed, past the tab's own close: for work that reads
    /// the pages after the tab may be gone.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The session has closed.</exception>
    public IDisposable Hold()
    {
        lock (_sources)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _holders++;
        }
        return new Holding(this);
    }

    /// <summary>Lets go of one hold; the last closes the session — its sources, its working copy and its drafts.</summary>
    private void LetGo()
    {
        lock (_sources)
        {
            if (_disposed || --_holders > 0) return;
            _disposed = true;
        }

        _idleTimer.Dispose();
        _working?.Dispose();
        List<PdfSourceDocument> sources;
        lock (_sources) sources = _sources.Values.ToList();
        foreach (var source in sources)
            source.Dispose();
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

    private void Commit(PdfPageArrangement next)
    {
        if (next.Equals(Arrangement)) return;
        if (!IsDirty) HoldAll();

        var previous = Arrangement;
        _history.Commit(next);
        Settled(previous);
    }

    /// <summary>
    /// After the arrangement changed: the reader rearranges, the working copy is written again — or let go, when the
    /// pages are back as the file has them — and the dirty state follows.
    /// </summary>
    private void Settled(PdfPageArrangement previous)
    {
        var wasDirty = !previous.Equals(_saved);
        Changed?.Invoke(previous, Arrangement);

        if (IsDirty)
        {
            Working().Request(Arrangement);
        }
        else
        {
            _working?.Clear();
            DocumentChanged?.Invoke();
        }

        if (wasDirty != IsDirty) DirtyChanged?.Invoke(IsDirty);
    }

    private PdfWorkingCopy Working()
    {
        if (_working is not null) return _working;

        _working = new PdfWorkingCopy(
            Drafts(),
            (arrangement, output, ct) => Task.Run(() => PdfArrangementWriter.WriteAsync(_vfs, arrangement, Files(), Base.Id, output, ct), ct),
            path => new PdfSourceDocument(WorkingCopies, path, _vfs));
        _working.Written += _ => DocumentChanged?.Invoke();
        return _working;
    }

    /// <summary>
    /// Holds the files the edits depend on against writers — the file and every PDF inserted, never a draft of our own.
    /// </summary>
    /// <exception cref="PdfEditRefusedException">Another program has one open for writing.</exception>
    private void HoldAll()
    {
        List<PdfSourceDocument> sources;
        lock (_sources) sources = _sources.Values.ToList();
        foreach (var source in sources)
            Hold(source);
    }

    private void Hold(PdfSourceDocument source)
    {
        if (_drafts is not null && source.Path.StartsWith(_drafts, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            source.Hold();
        }
        catch (IOException ex)
        {
            throw new PdfEditRefusedException(source.Path, PdfEditRefusal.InUse, ex);
        }
    }

    private IReadOnlyDictionary<PdfSourceId, PdfSourceFile> Files()
    {
        lock (_sources) return new Dictionary<PdfSourceId, PdfSourceFile>(_files);
    }

    private PdfSourceDocument AddSource(string path, PdfSourceFile file)
    {
        var source = new PdfSourceDocument(new PdfSourceId(_nextSource), path, _vfs);
        Register(source, file);
        return source;
    }

    private void Register(PdfSourceDocument source, PdfSourceFile file)
    {
        lock (_sources)
        {
            _sources.Add(source.Id, source);
            _files.Add(source.Id, file);
        }
    }

    private PdfPageId NewPageId() => new(Interlocked.Increment(ref _nextPage));

    /// <summary>The session's own draft folder, made when first needed.</summary>
    private string Drafts() =>
        _drafts ??= System.IO.Path.GetDirectoryName(DraftLocation.NewFile("pages.pdf"))!;

    [LocalDiskOnly(DraftFolder)]
    private void DeleteDrafts()
    {
        if (_drafts is null) return;
        try { Directory.Delete(_drafts, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _drafts = null;
    }

    private void CloseIdle()
    {
        if (_disposed) return;
        List<PdfSourceDocument> sources;
        lock (_sources) sources = _sources.Values.ToList();
        foreach (var source in sources)
            source.CloseIfIdle();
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
                    return await session.Base.ReadAsync(read, ct).ConfigureAwait(false);

                var copy = await working.Current.WaitAsync(ct).ConfigureAwait(false);
                if (copy is null) return default;

                var result = await copy.ReadAsync(read, ct).ConfigureAwait(false);
                if (!copy.IsDisposed) return result;
            }
        }
    }
}
