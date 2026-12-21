using System.IO;
using System.Text;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Writing.Model;

/// <summary>
/// The file a Writing page is open on, as it is read, held, and written — the same for every format, which says only what its bytes are read
/// in, how it ends its lines and what it is packed in (<see cref="IWritingFormat"/>).
/// <para>
/// <strong>Read whole.</strong> A document a page lays out is read whole: through the runtime's file system, so one in an archive or on a
/// location opens too, decoded in the format's encoding or the one found from the file, its mark kept as it was found. A package is read
/// as its format reads one: its parts where they stand, or unpacked into a folder of its own while it is open. A file longer than <see cref="MostCharacters"/> is refused, with the reason.
/// </para>
/// <para>
/// <strong>Held only while saved.</strong> Read whole, the document never reads its file again, so editing it holds nothing: another program
/// may go on writing the file, which the page hears of and says. A save on this disk holds the file against other writers for as long as it
/// writes (<see cref="FileHold"/>), after making sure it is still what was read — one another program changed meanwhile is written over only
/// when that is meant, and one another program is writing is not written at all — and writes it beside itself and puts that in its place, so
/// a save that fails leaves it as it was. A file not on this disk cannot be held, so it is written back through the file system.
/// </para>
/// <para>
/// Nothing here is the page's: no view, no shell, no thread. The page reads and writes through it, off the UI thread.
/// </para>
/// </summary>
public sealed class WritingSession : IDisposable
{
    /// <summary>The most characters a document a page lays out is read as; a longer file is one to read as text.</summary>
    public const int MostCharacters = 32 * 1024 * 1024;

    private readonly IVirtualFileSystem _vfs;

    /// <summary>What the file was read in, and whether it opened with that encoding's mark.</summary>
    private (Encoding Encoding, bool Marked) _written = (new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), false);

    /// <summary>How the file ended its lines, where the format reads them as line feeds: what a save writes them back as.</summary>
    private string _lineEnd = "\n";

    /// <summary>The file on this disk as it was last read or written, which a hold makes sure it still is.</summary>
    private FileAsRead? _read;

    /// <summary>
    /// The folder of the page's own a package was read with — what it was unpacked into, or copied into from a location — let go of with the
    /// document.
    /// </summary>
    private string? _unpacked;

    /// <summary>The parts of a package read as text, as they were read: what a save writes back as the bytes they were read from where nothing changed them.</summary>
    private IReadOnlyList<PackageTextPart> _parts = [];

    public WritingSession(IVirtualFileSystem vfs, IWritingFormat format, string path)
    {
        _vfs = vfs;
        Format = format;
        Path = path;
        Folder = FolderOf(path);
    }

    /// <summary>What kind of document it is.</summary>
    public IWritingFormat Format { get; }

    /// <summary>The file it is: the one it was opened from, then the one it was last saved as.</summary>
    public string Path { get; private set; }

    /// <summary>
    /// Where the files the document shows or links to are read from: the file's own folder; for a package, the package itself — a folder to the
    /// file system — or the folder it is unpacked in while it is open. Null for a file named without one.
    /// </summary>
    public string? Folder { get; private set; }

    /// <summary>How long the file is, in bytes, as it was last read or written.</summary>
    public long Bytes { get; private set; }

    /// <summary>
    /// Whether the file may not be what was last read or written here: one on this disk whose length or time of writing has moved since — what
    /// a save of the page's own leaves as it was — and any file somewhere else, which cannot be told.
    /// </summary>
    public bool MayHaveChanged => OnDisk is not { } onDisk || _read is not { } read || FileAsRead.Of(onDisk) != read;

    /// <summary>Whether it is a package, worked on unpacked.</summary>
    private bool IsPackage => Format.Package?.Names(Path) == true;

    /// <summary>The file as this disk names it, where it is on this disk.</summary>
    private string? OnDisk => _vfs.ResolveOnDisk(Path);

    /// <summary>
    /// Reads the document: as its package reads it, for a package; decoded, for anything else — its line ends made line feeds where the format
    /// reads them so. Null where there is no file there, which is a new document.
    /// </summary>
    /// <exception cref="WritingTooLongException">The file is longer than a page lays out.</exception>
    /// <exception cref="WritingRefusedException">The file is not a document of its format.</exception>
    public async Task<ContentDocument?> ReadAsync(CancellationToken ct = default)
    {
        if (!await _vfs.ExistsAsync(Path, ct)) return null;

        ContentDocument document;
        if (Format.Package is { } package && IsPackage)
        {
            // A folder of the page's own, as a draft is kept, for whatever the package has to have on this disk to be read: Windows' clean-up of
            // the temp folder would take it while it is open.
            Release();
            var unpacked = _unpacked = DraftLocation.NewFolder();
            var read = await package.UnpackAsync(_vfs, Path, unpacked, ct);
            (Folder, _parts) = (read.Folder, read.Parts);
            document = Ended(read.Document);
        }
        else
        {
            var bytes = await _vfs.ReadAllBytesAsync(Path, ct);
            document = ContentDocument.Of(Ended(Decoded(bytes)));
            Bytes = bytes.LongLength;
            _parts = [];
        }

        if (document.Length > MostCharacters) throw new WritingTooLongException(Path, document.Length);
        if (Format.ReasonNotOpened(document) is { } refused) throw new WritingRefusedException(refused);

        await StampAsync(ct);
        return document;
    }

    /// <summary>Whether the file on this disk is no longer as it was last read or written: what editing starts by reading again.</summary>
    public bool ChangedSinceRead => OnDisk is { } onDisk && (_read is not { } read || FileAsRead.Of(onDisk) != read);

    /// <summary>
    /// Writes <paramref name="document"/> to the file, holding it against other writers while it does. Throws
    /// <see cref="WritingChangedOnDiskException"/> where another program changed the file since it was read, unless
    /// <paramref name="overChanges"/> says to write over what it wrote, and <see cref="WritingInUseException"/> where another program is writing it.
    /// </summary>
    public async Task<IReadOnlyList<string>> WriteAsync(ContentDocument document, bool overChanges = false, CancellationToken ct = default)
    {
        IReadOnlyList<string> missing;

        using (Claim(overChanges))
        {
            if (Format.Package is { } package && IsPackage)
            {
                missing = await package.PackAsync(_vfs, document, _parts, Folder!, Path, ct);
            }
            else
            {
                await WriteFileAsync(Path, Spelled(document.ToString()), ct);
                missing = [];
            }
        }

        await StampAsync(ct);
        return missing;
    }

    /// <summary>The file on this disk, held for a save; null where it is not on this disk, so nothing can hold it.</summary>
    private FileHold? Claim(bool overChanges)
    {
        if (OnDisk is not { } onDisk) return null;

        var read = overChanges || _read is null ? FileAsRead.Of(onDisk) : _read.Value;
        return FileHold.Take(onDisk, read, out var hold) switch
        {
            ContentFileHold.Changed          => throw new WritingChangedOnDiskException(Path),
            ContentFileHold.WrittenElsewhere => throw new WritingInUseException(Path),
            _                                => hold,
        };
    }

    /// <summary>
    /// Writes <paramref name="document"/> as <paramref name="target"/>, which it is from then on: respelled where that file type writes it
    /// another way, packed where it is a package. A package whose files are read from inside itself has them read from the one just written.
    /// </summary>
    public async Task<WritingSavedAs> WriteAsAsync(ContentDocument document, string target, CancellationToken ct = default)
    {
        var packs = Format.Package?.Names(target) == true;
        var folder = Folder;
        var parts = _parts;
        string? respelled = null;
        string? unpacked = null;
        IReadOnlyList<string> missing;

        try
        {
            if (Format.Respelling is { } respelling && !respelling.Alike(Path, target))
            {
                // Written into a working copy of its own, for a package — as one read is unpacked — else beside the new file.
                var into = packs ? unpacked = DraftLocation.NewFolder() : FolderOf(target) ?? string.Empty;
                respelled = await respelling.RespellAsync(_vfs, document.ToString(), Path, folder, target, into, ct);
                (document, parts) = (ContentDocument.Of(respelled), []);
                if (packs) folder = into;
            }

            if (packs)
            {
                missing = await Format.Package!.PackAsync(_vfs, document, parts, folder ?? FolderOf(target) ?? string.Empty, target, ct);
            }
            else
            {
                var to = FolderOf(target);
                var text = document.ToString();
                missing = Folder is { } from && to is not null && Format.Attachments is { } attachments
                    ? await attachments.CarryAsync(_vfs, text, from, to, ct)
                    : [];

                await WriteFileAsync(target, Spelled(text), ct);
                Folder = to;
            }
        }
        catch when (unpacked is not null)
        {
            Discard(unpacked);
            throw;
        }

        if (unpacked is not null)
        {
            Release();
            _unpacked = Folder = unpacked;
        }
        else if (packs && Folder == Path)
        {
            Folder = target;
        }

        _parts = parts;
        Path = target;
        await StampAsync(ct);
        return new WritingSavedAs(missing, respelled is null ? null : Ended(respelled));
    }

    /// <summary>Lets go of the hold, and of the folder a package was unpacked in.</summary>
    public void Dispose()
    {
        Release();
    }

    /// <summary>The file's bytes as text: in the format's encoding, or the one found from them, past the mark that names it.</summary>
    private string Decoded(byte[] bytes)
    {
        Encoding encoding;
        if (Format.Encoding is { } fixedEncoding) encoding = fixedEncoding;
        else
        {
            using var stream = new MemoryStream(bytes, writable: false);
            encoding = EncodingDetector.Detect(stream).Encoding;
        }

        var mark = encoding.GetPreamble();
        var marked = mark.Length > 0 && bytes.AsSpan().StartsWith(mark);
        _written = (encoding, marked);

        return encoding.GetString(bytes, marked ? mark.Length : 0, bytes.Length - (marked ? mark.Length : 0));
    }

    /// <summary><paramref name="text"/> as the document holds it: its line ends made line feeds, where the format reads them so, and how the file ended them kept.</summary>
    private string Ended(string text)
    {
        if (Format.LineEnds != WritingLineEnds.LineFeeds) return text;

        _lineEnd = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return text.ReplaceLineEndings("\n");
    }

    /// <summary><paramref name="document"/> as the document holds it: as <see cref="Ended(string)"/> says, where the format reads its line ends as line feeds.</summary>
    private ContentDocument Ended(ContentDocument document) =>
        Format.LineEnds == WritingLineEnds.LineFeeds ? ContentDocument.Of(Ended(document.ToString())) : document;

    /// <summary><paramref name="text"/> as the file writes it: its line ends as the file ended them, where the document holds them as line feeds.</summary>
    private string Spelled(string text) =>
        Format.LineEnds == WritingLineEnds.LineFeeds && _lineEnd != "\n" ? text.Replace("\n", _lineEnd, StringComparison.Ordinal) : text;

    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="path"/> in what the file was read in: on this disk, beside it and put in its place — which
    /// a hold on it allows — and anywhere else, back through the file system.
    /// </summary>
    private async Task WriteFileAsync(string path, string text, CancellationToken ct)
    {
        var (encoding, marked) = _written;

        // A new file on this disk is put there as one already there is: whole, beside where it goes.
        var onDisk = _vfs.ResolveOnDisk(path) ?? (IsLocal(path) && !await _vfs.ExistsAsync(path, ct) ? path : null);
        if (onDisk is not null)
        {
            await Task.Run(() => ContentFile.Replace(onDisk, encoding, marked, writer => writer.Write(text)), ct);
            return;
        }

        Bytes = encoding.GetByteCount(text) + (marked ? encoding.GetPreamble().Length : 0);
        await using var write = await _vfs.BeginWriteAsync(path, WriteMode.Replace);
        if (marked) write.Content.Write(encoding.GetPreamble());
        await using (var writer = new StreamWriter(write.Content, ContentFile.Unmarked(encoding), 1 << 16, leaveOpen: true))
            await writer.WriteAsync(text.AsMemory(), ct);

        await write.CommitAsync(CancellationToken.None);
    }

    /// <summary>Whether <paramref name="path"/> names a place on this disk — not inside an archive, nor on a location — where a new file can be put.</summary>
    private static bool IsLocal(string path) => !path.StartsWith("::", StringComparison.Ordinal) && System.IO.Path.IsPathFullyQualified(path);

    /// <summary>
    /// The file as it now is, kept: what a hold makes sure it still is, and its size — where the file system finds it, and finds it on this disk,
    /// which is the one place a file can be held.
    /// </summary>
    private async Task StampAsync(CancellationToken ct)
    {
        _read = OnDisk is { } onDisk && await _vfs.ExistsAsync(Path, ct) ? FileAsRead.Of(onDisk) : null;
        if (_read is { } read) Bytes = read.Length;
    }

    /// <summary>Lets go of the folder of the page's own a package was read with, if it was.</summary>
    private void Release()
    {
        if (_unpacked is not { } unpacked) return;

        _unpacked = null;
        Discard(unpacked);
    }

    /// <summary>Deletes a working copy of the app's own, whatever it holds; one that will not go is left for the temp folder's clean-up.</summary>
    [LocalDiskOnly("the folder a package was unpacked into, a draft folder of the app's own")]
    private static void Discard(string folder)
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>The folder <paramref name="path"/> is in, or null for a path named without one.</summary>
    private static string? FolderOf(string path) =>
        System.IO.Path.GetDirectoryName(path.StartsWith("::", StringComparison.Ordinal) || !System.IO.Path.IsPathFullyQualified(path) ? path : System.IO.Path.GetFullPath(path))
            is { Length: > 0 } folder ? folder : null;
}

/// <summary>What saving a document as another file did: the files it names that could not be found, and — where that file type holds it written
/// another way — the text the document is from then on.</summary>
public sealed record WritingSavedAs(IReadOnlyList<string> Missing, string? Text);

/// <summary>A file too long for a page to lay out, which is read as text instead.</summary>
public sealed class WritingTooLongException(string path, long characters)
    : IOException($"{System.IO.Path.GetFileName(path)} is {characters:N0} characters long, more than a page lays out ({WritingSession.MostCharacters:N0}).")
{
    /// <summary>How many characters it holds.</summary>
    public long Characters { get; } = characters;
}

/// <summary>A file its format says is not a document of it (<see cref="IWritingFormat.ReasonNotOpened"/>), and why.</summary>
public sealed class WritingRefusedException(string reason) : IOException(reason);

/// <summary>A save refused because another program changed the file since it was read, which it would write over.</summary>
public sealed class WritingChangedOnDiskException(string path) : IOException($"{System.IO.Path.GetFileName(path)} changed on disk since it was read.");

/// <summary>A save refused because another program is writing the file.</summary>
public sealed class WritingInUseException(string path) : IOException($"Another program is writing {System.IO.Path.GetFileName(path)}.");
