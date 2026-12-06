using System.IO;
using System.Text;
using System.Text.RegularExpressions;

using Nexaflow.IO.Common;
using Nexaflow.Markdown.Editing;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Text.Model;

/// <summary>
/// The file a Text page shows, apart from how it is shown: a document read over its blocks on disk (<see cref="ContentFile"/>) — held through
/// a window onto it that moves as the reader does, where it is too long for one document (<see cref="ContentFileWindow"/>) — or read whole, in
/// an encoding whose characters cannot be told apart a block at a time; held against other writers while it is edited; written back; and read,
/// found in and written a line of the whole file at a time, for replacing and for the assistant's tools.
/// <para>
/// A file in an archive or on a location is read from a copy of it on this disk, and saved back through the file system. A file on this disk
/// is written beside itself and put in its place, so a save that fails leaves it as it was, and the document then stands over the file it
/// was written to, every step that can be taken back kept.
/// </para>
/// </summary>
public sealed class TextFile : IDisposable
{
    /// <summary>The runtime's file system the file is read, saved and split through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>How many characters a window onto a file too long for one document holds.</summary>
    private readonly int _windowSize;

    /// <summary>The file the document is read over — the one last saved to, once it has been — or null for a file read whole.</summary>
    private ContentFile? _file;

    /// <summary>The window onto a file too long for one document, or null where the file is one.</summary>
    private ContentFileWindow? _window;

    /// <summary>Whether the file starts with its encoding's mark, which a save keeps as it was found.</summary>
    private bool _marked;

    /// <param name="path">The file, as the file system names it.</param>
    /// <param name="vfs">The file system it is read and written through.</param>
    /// <param name="windowSize">How many characters a window onto a file too long for one document holds.</param>
    public TextFile(string path, IVirtualFileSystem vfs, int windowSize)
    {
        Path = path;
        _vfs = vfs;
        _windowSize = windowSize;
        Editor = new ContentEditor(Document);
        Shown = new ShownFile(Editor);
    }

    /// <summary>The file, as the file system names it.</summary>
    public string Path { get; }

    /// <summary>The file as it is written in — over its blocks on disk, or the window onto it.</summary>
    public EditedDocument Document { get; } = new();

    /// <summary>The page's view of <see cref="Document"/>: the caret, what is picked out, what a search marks and which lines are on screen.</summary>
    public ContentEditor Editor { get; }

    /// <summary>The whole file the document shows, in its own lines, with the window onto a long one kept round the reader.</summary>
    public ShownFile Shown { get; }

    /// <summary>Whether the file is too long for one document, and is shown through a window onto it that moves as the reader does.</summary>
    public bool IsWindowed => _window is not null;

    /// <summary>How many lines the whole file comes to, as it is written now.</summary>
    public long LineCount => Shown.LineCount;

    /// <summary>What the first line of the document is numbered — one, or the line of the file a window onto it starts at.</summary>
    public long FirstLineNumber => Shown.LinesBefore + 1;

    // ── Reading ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads the file in place of whatever was shown, in <paramref name="chosen"/>, or in what its first bytes say where nothing was chosen —
    /// the caret and the top of the page stood on the lines of the file they stood on, where <paramref name="keep"/> says.
    /// </summary>
    /// <returns>How large the file is, and the encoding it was read in.</returns>
    public async Task<(long Size, Encoding Encoding)> ReadAsync(Encoding? chosen, (long Caret, long Top)? keep, CancellationToken ct)
    {
        var entry = await _vfs.GetEntryAsync(Path, ct) ?? throw new FileNotFoundException($"Could not find file '{Path}'.", Path);
        var onDisk = await _vfs.MaterializeFileAsync(Path, ct);
        var (file, whole, encoding, marked) = await Task.Run(() => Opened(onDisk, chosen, ct), ct);

        _marked = marked;
        Show(file, keep, whole);
        return (entry.Size, encoding);
    }

    /// <summary>Shows <paramref name="why"/> in place of the file, which could not be read, and lets go of the file shown before.</summary>
    public void ShowUnread(string why) => Show(null, null, why);

    /// <summary>
    /// The file on this disk at <paramref name="onDisk"/>, opened and scanned in <paramref name="chosen"/>, or in what its first bytes say where
    /// nothing was chosen — and whether it starts with that encoding's mark. In an encoding whose characters cannot be told apart a block at a
    /// time (<see cref="ContentFile.Reads"/>), it is read whole instead.
    /// </summary>
    [LocalDiskOnly("the file as it is on this disk - MaterializeFileAsync copies an archive's entry or a location's file here first, and a file on this disk is itself")]
    private static (ContentFile? File, string? Whole, Encoding Encoding, bool Marked) Opened(string onDisk, Encoding? chosen, CancellationToken ct)
    {
        Encoding encoding;
        byte[] head;

        using (var stream = new FileStream(onDisk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            encoding = chosen ?? EncodingDetector.Detect(stream).Encoding;
            stream.Position = 0;
            head = new byte[4];
            head = head[..stream.Read(head)];
        }

        var mark = encoding.GetPreamble();
        var marked = mark.Length > 0 && head.AsSpan().StartsWith(mark);

        if (!ContentFile.Reads(encoding)) return (null, File.ReadAllText(onDisk, encoding), encoding, marked);

        var file = ContentFile.Open(onDisk, encoding, marked ? mark.Length : 0, ContentFileAccess.Editable);
        try
        {
            file.Scan(cancel: ct);
        }
        catch
        {
            file.Dispose();
            throw;
        }

        return (file, null, encoding, marked);
    }

    /// <summary>
    /// Shows <paramref name="file"/> in place of whatever was — one document over its blocks, or a window onto it where it is too long for one;
    /// <paramref name="whole"/>, where the file was read whole — and lets go of the file shown before; the caret and the top of the page stood
    /// where <paramref name="keep"/> says.
    /// </summary>
    private void Show(ContentFile? file, (long Caret, long Top)? keep, string? whole = null)
    {
        var before = _file;
        (_file, _window) = (file, null);

        if (file is null) Document.Load(whole ?? string.Empty);
        else if (file.Characters > _windowSize) _window = ContentFileWindow.Open(file, Document, at: 0, size: _windowSize);
        else Document.Load(ContentDocument.Of(file));

        if (!ReferenceEquals(before, file)) before?.Dispose();

        if (keep is not { } place) return;

        Shown.GoToLine(place.Top, ShownPlace.Top);
        if (Shown.OffsetOfLine(Math.Min(place.Caret, Shown.LineCount - 1)) is { } caret) Editor.MoveCaretTo(Shown.DocumentOffset(caret));
    }

    /// <summary>Where the caret and the top of the page stand, as lines of the file — what reading it again keeps.</summary>
    public (long Caret, long Top) Place()
    {
        var document = Document.Current;
        return (Shown.LineOf(Editor.Caret), Shown.LinesBefore + Math.Min(Editor.ShownLines.First, Math.Max(0, document.LineCount - 1)));
    }

    /// <summary>The caret's line of the whole file and its column on it, both from one.</summary>
    public (long Line, long Column) CaretPlace()
    {
        var document = Document.Current;
        var caret = Math.Clamp(Editor.Caret, 0, document.Length);
        var (start, _) = document.LineAt(caret);
        return (Shown.LineOf(caret) + 1, caret - start + 1);
    }

    // ── Editing and saving ───────────────────────────────────────────────────────

    /// <summary>
    /// Holds the file against other writers, so it can be edited: <see cref="ContentFileHold.Changed"/> where it changed since it was read, and
    /// should be read again first; <see cref="ContentFileHold.WrittenElsewhere"/> where another program is writing it. A file read whole, or
    /// not on this disk, has nothing to hold, and is held.
    /// </summary>
    public ContentFileHold HoldForEdit() =>
        _file is not null && _vfs.ResolveOnDisk(Path) is not null ? _file.HoldForEdit() : ContentFileHold.Held;

    /// <summary>
    /// Writes what is written in <paramref name="encoding"/>, its mark kept as it was found, and holds the file written to against other writers
    /// where <paramref name="hold"/> says — editing goes on.
    /// </summary>
    /// <returns>How large the file is now, where the file system says.</returns>
    public async Task<long?> SaveAsync(Encoding encoding, bool hold)
    {
        var marked = _marked;

        if (_vfs.ResolveOnDisk(Path) is { } path && _file is not null)
        {
            // Written beside the file, away from the page, and put in its place, then the document held over the file it was written to. The
            // file it stood over before is let go of once nothing reads it: a step taken back may still.
            if (_window is { } window)
            {
                // The whole of what is written taken here, as it stands, and written away from the page.
                var (writing, access) = (window.Writing(), window.File.Access);
                var saved = await Task.Run(() => ContentFile.WriteOut(writing, path, encoding, marked, access, hold));
                window.StandOver(saved);
                _file = saved;
            }
            else
            {
                var version = Document.Current;
                var saved = await Task.Run(() => ContentFile.WriteOut(version, path, encoding, marked, ContentFileAccess.Editable, hold));
                Document.Rebase(ContentDocument.Of(saved));
                Document.MarkSaved();
                _file = saved;
            }
        }
        else
        {
            // A file in an archive or on a location, written back through the file system as a stream of what is written.
            var writing = _window?.Writing() ?? Document.Current.WriteTo;

            await using (var write = await _vfs.BeginWriteAsync(Path, WriteMode.Replace))
            {
                await Task.Run(() =>
                {
                    if (marked) write.Content.Write(encoding.GetPreamble());

                    using var writer = new StreamWriter(write.Content, ContentFile.Unmarked(encoding), 1 << 16, leaveOpen: true);
                    writing(writer);
                });

                await write.CommitAsync(CancellationToken.None);
            }

            Document.MarkSaved();
        }

        return (await _vfs.GetEntryAsync(Path))?.Size;
    }

    // ── Lines of the whole file ─────────────────────────────────────────────────

    /// <summary>
    /// Up to <paramref name="count"/> lines of the whole file from <paramref name="startLine"/> (from one), as written now, each after its number
    /// and a tab.
    /// </summary>
    public string NumberedLines(int startLine, int count)
    {
        var first = Math.Max(1, startLine) - 1L;
        if (Shown.OffsetOfLine(first) is not { } start) return string.Empty;

        var end = Shown.OffsetOfLine(first + count) ?? Shown.Length;
        var lines = Shown.Text(start, (int)Math.Min(int.MaxValue, end - start)).Split('\n');
        var text = new StringBuilder();

        for (var at = 0; at < lines.Length && at < count; at++)
        {
            if (at == lines.Length - 1 && lines[at].Length == 0 && first + at >= Shown.LineCount) break;
            text.Append(first + at + 1).Append('\t').Append(lines[at].TrimEnd('\r')).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// Writes <paramref name="newText"/> in place of lines <paramref name="startLine"/> to <paramref name="endLine"/> of the whole file (from
    /// nought, both kept), or before <paramref name="startLine"/> where <paramref name="endLine"/> comes before it — one step to take back.
    /// False, where the lines reach further than one window onto a file too long for one document holds.
    /// </summary>
    public bool WriteLines(long startLine, long endLine, string newText)
    {
        var start = Shown.OffsetOfLine(Math.Clamp(startLine, 0, Shown.LineCount)) ?? Shown.Length;
        var end = endLine < startLine ? start : Shown.OffsetOfLine(endLine + 1) ?? Shown.Length;

        if (_window is { } window)
        {
            if (end - start > window.Size / 2) return false;
            window.Reach(start, end);
        }

        var from = (int)(start - (_window?.Start ?? 0));
        Document.Write(ContentChange.Write(from, (int)(end - start), newText));
        return true;
    }

    /// <summary>
    /// Replaces <paramref name="pattern"/> — a regular expression where <paramref name="regex"/> says, otherwise the characters as written — on
    /// lines <paramref name="fromLine"/> to <paramref name="toLine"/> of the whole file, from nought; how many it replaced.
    /// </summary>
    public int Replace(string pattern, string replacement, bool regex, bool caseSensitive, long fromLine, long toLine)
    {
        var expression = regex ? new Regex(pattern, caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) : null;
        var compared = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        IEnumerable<(int Index, int Length, string With)> Replacements(string text)
        {
            if (expression is not null)
            {
                foreach (Match match in expression.Matches(text)) yield return (match.Index, match.Length, match.Result(replacement));
                yield break;
            }

            for (var at = text.IndexOf(pattern, compared); at >= 0 && pattern.Length > 0; at = text.IndexOf(pattern, at + pattern.Length, compared))
                yield return (at, pattern.Length, replacement);
        }

        return ReplaceAcross(fromLine, toLine, Replacements);
    }

    /// <summary>
    /// Writes what <paramref name="replacements"/> says for each line from <paramref name="fromLine"/> to <paramref name="toLine"/> of the whole
    /// file, counting from nought — one step that can be taken back for the file, or for each window onto a file too long for one — and says
    /// how many it replaced.
    /// </summary>
    public int ReplaceAcross(long fromLine, long toLine, Func<string, IEnumerable<(int Index, int Length, string With)>> replacements)
    {
        if (fromLine > toLine || Shown.OffsetOfLine(fromLine) is not { } at) return 0;

        var stop = Shown.OffsetOfLine(toLine + 1) ?? Shown.Length;
        var count = 0;

        while (at < stop)
        {
            // Over a file too long for one document, a window at a time from where the last left off; the window stands on whole lines.
            if (_window is { } window) window.MoveTo(at + (window.Size / 2));

            var (start, document) = (_window?.Start ?? 0, Document.Current);
            var (from, to) = ((int)(at - start), (int)Math.Min(stop - start, document.Length));
            var writes = new List<ContentWrite>();
            var grown = 0L;

            document.LinesFrom(document.LineOf(from), (_, lineStart, text) =>
            {
                if (lineStart >= to) return false;
                if (lineStart < from) return true;

                foreach (var (index, length, with) in replacements(text))
                {
                    writes.Add(new ContentWrite(lineStart + index, length, with));
                    grown += with.Length - length;
                    count++;
                }

                return true;
            });

            if (writes.Count > 0) Document.Write(new ContentChange(writes, writes[0].Start));

            at = start + to + grown;
            stop += grown;
            if (_window is null) break;
        }

        return count;
    }

    public void Dispose()
    {
        Shown.Dispose();
        Editor.Dispose();
        _file?.Dispose();
    }
}
