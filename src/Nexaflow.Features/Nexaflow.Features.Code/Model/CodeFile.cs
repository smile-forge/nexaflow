using System.IO;
using System.Text;
using System.Text.RegularExpressions;

using Nexaflow.IO.Common;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Code;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Syntax;

namespace Nexaflow.Features.Code.Model;

/// <summary>What reading a file came to: held whole, read over its blocks on disk, too long for a document, or not there yet.</summary>
public enum CodeFileShape { Whole, OverItsBlocks, TooLong, Missing }

/// <summary>A file read: what it came to, how large it is on disk, and what its first bytes said it was written in — none, for a file not there.</summary>
public readonly record struct CodeFileRead(CodeFileShape Shape, long Size, EncodingProbe? Found);

/// <summary>
/// The file an As Code page shows, apart from how it is shown: read through the runtime's file system in an encoding the page chooses — whole,
/// or read over its blocks on disk where it is past the editable ceiling, never made one string — written back with the line endings and
/// encoding it is saved in, and compared with what is on disk when the disk says it changed. Its <see cref="Document"/> is what is shown,
/// searched, edited and handed to the assistant; its <see cref="Editor"/> is the page's view of it.
/// </summary>
public sealed class CodeFile : IDisposable
{
    /// <summary>
    /// How much of a file read over its blocks its line endings are judged by: its start — reading all of it to say is what reading it over
    /// its blocks is for not doing.
    /// </summary>
    private const int LineEndingSample = 64 * 1024;

    /// <summary>The runtime's file system the file is read and saved through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    /// <summary>The file a document past the editable ceiling is read over, block by block — null while the document is held whole.</summary>
    private ContentFile? _file;

    /// <param name="path">The file, as the file system names it — empty, or a file not yet there, for a new one.</param>
    /// <param name="vfs">The file system it is read and written through.</param>
    public CodeFile(string path, IVirtualFileSystem vfs)
    {
        Path = path;
        _vfs = vfs;
        Grammar = TreeSitterLanguages.ForEdit(System.IO.Path.GetFileName(path));
        Editor = new ContentEditor(Document);
        if (Grammar is not null) Editor.Marks.Add(new ColourSwatchMarks(Grammar));
        Shown = new ShownFile(Editor);
    }

    /// <summary>The file, as the file system names it.</summary>
    public string Path { get; }

    /// <summary>The folder the file sits in, or null for a file named without one.</summary>
    public string? Folder => System.IO.Path.GetDirectoryName(Path) is { Length: > 0 } folder ? folder : null;

    /// <summary>The tree-sitter grammar the file is read in, or null where no grammar reads it.</summary>
    public string? Grammar { get; }

    /// <summary>What the file is written in, as a text surface reads it: its grammar, or plain text where no grammar reads it.</summary>
    public string WrittenIn => Grammar ?? TextParser.Language;

    /// <summary>The file as it is written in: what is shown, saved, searched and handed to the assistant.</summary>
    public EditedDocument Document { get; } = new();

    /// <summary>The page's view of <see cref="Document"/>: its caret, what is picked out, what a search found, and which lines are on screen.</summary>
    public ContentEditor Editor { get; }

    /// <summary>The file as a search reads it: the whole of it, a line at a time.</summary>
    public ShownFile Shown { get; }

    /// <summary>Whether the document is held whole — false for a file read over its blocks, which is read-only and never made one string.</summary>
    public bool IsWhole => _file is null;

    /// <summary>The whole document as one string — null for a file read over its blocks, which is never made one.</summary>
    public string? WholeText() => _file is null ? Document.ToString() : null;

    // ── Reading ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads the file in place of whatever was shown, in the encoding <paramref name="decodeIn"/> chooses once it is told what the file's first
    /// bytes say — whole up to <paramref name="maxEditableBytes"/>, over its blocks on disk past it. A file not there is shown empty, to be
    /// written in and saved as a new one.
    /// </summary>
    public async Task<CodeFileRead> ReadAsync(Func<EncodingProbe, Encoding> decodeIn, long maxEditableBytes, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(Path) || await _vfs.GetEntryAsync(Path, ct) is not { IsDirectory: false } entry)
        {
            ShowText(string.Empty);
            return new CodeFileRead(CodeFileShape.Missing, 0, null);
        }

        if (entry.Size > maxEditableBytes) return await ReadOverItsBlocksAsync(entry.Size, decodeIn, ct);

        // Read once — on a location every open is a round trip — then probe and decode the same bytes.
        var bytes = await _vfs.ReadAllBytesAsync(Path, ct);
        EncodingProbe probe;
        using (var head = new MemoryStream(bytes, writable: false))
            probe = EncodingDetector.Detect(head);

        string text;
        using (var stream = new MemoryStream(bytes, writable: false))
        using (var reader = new StreamReader(stream, decodeIn(probe)))
            text = await reader.ReadToEndAsync(ct);

        ShowText(text);
        return new CodeFileRead(CodeFileShape.Whole, entry.Size, probe);
    }

    /// <summary>
    /// Shows the file read over its blocks on disk — a copy on disk first, for an archive's entry or a location's file — its blocks found off
    /// this thread, so a file of any length opens holding a screen's worth of it. One longer than a document can hold is not shown.
    /// </summary>
    [LocalDiskOnly("the file as it is on this disk - MaterializeFileAsync copies an archive's entry or a location's file here first, and a file on this disk is itself")]
    private async Task<CodeFileRead> ReadOverItsBlocksAsync(long size, Func<EncodingProbe, Encoding> decodeIn, CancellationToken ct)
    {
        var onDisk = await _vfs.MaterializeFileAsync(Path, ct);

        EncodingProbe probe;
        await using (var head = new FileStream(onDisk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            probe = EncodingDetector.Detect(head);

        var encoding = decodeIn(probe);
        var file = ContentFile.Open(onDisk, encoding, probe.HadBom ? encoding.GetPreamble().Length : 0, ContentFileAccess.ReadOnly);

        try
        {
            await Task.Run(() => file.Scan(cancel: ct), ct);
        }
        catch
        {
            file.Dispose();
            throw;
        }

        if (file.Characters > int.MaxValue)
        {
            file.Dispose();
            ShowText(string.Empty);
            return new CodeFileRead(CodeFileShape.TooLong, size, probe);
        }

        Show(ContentDocument.Of(file), file);
        return new CodeFileRead(CodeFileShape.OverItsBlocks, size, probe);
    }

    /// <summary>Shows <paramref name="text"/> as the file's new saved baseline, held whole, nothing before it to take back.</summary>
    public void ShowText(string text) => Show(ContentDocument.Of(text), null);

    /// <summary>
    /// Shows <paramref name="document"/> as the file's new saved baseline, nothing before it to take back — over <paramref name="file"/>, where it
    /// is read over its blocks — and lets go of the file the document before it was read over.
    /// </summary>
    private void Show(ContentDocument document, ContentFile? file)
    {
        var before = _file;
        _file = file;

        Document.Load(document);
        before?.Dispose();
    }

    /// <summary>
    /// What the file now holds on disk, read in <paramref name="encoding"/>, where it is not what the document holds — null where the two agree
    /// (the page's own save) or the file cannot be read just now (locked or briefly gone, mid-write by another program).
    /// </summary>
    public async Task<string?> ChangedOnDiskAsync(Encoding encoding)
    {
        string onDisk;
        try
        {
            onDisk = await _vfs.ReadAllTextAsync(Path, encoding);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return onDisk == Document.ToString() ? null : onDisk;
    }

    /// <summary>How large the file is on disk now, or null where the file system cannot say just now.</summary>
    public async Task<long?> SizeOnDiskAsync()
    {
        try
        {
            return (await _vfs.GetEntryAsync(Path))?.Size;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ── Writing ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Writes what is written in <paramref name="encoding"/> with every line ended as <paramref name="eol"/> says — a plain file write for a file on
    /// disk, an archive rewrite for an entry in one, a whole-file write on a location — and takes it as the saved state.
    /// </summary>
    /// <returns>How large the file is now, where the file system says.</returns>
    /// <exception cref="InvalidOperationException">The file is read over its blocks, and is read-only.</exception>
    public async Task<long?> SaveAsync(Encoding encoding, LineEnding eol)
    {
        var written = WholeText() ?? throw new InvalidOperationException("A file read over its blocks is read-only.");

        await _vfs.WriteAllTextAsync(Path, TextTransforms.NormalizeLineEndings(written, eol), encoding);
        Document.MarkSaved();
        return await SizeOnDiskAsync();
    }

    /// <summary>Writes <paramref name="text"/> in place of everything, as one step that can be taken back.</summary>
    public void WriteAll(string text) => Document.Write(ContentChange.Write(0, Document.Current.Length, text));

    /// <summary>Writes <paramref name="inserted"/> in place of <paramref name="length"/> characters from <paramref name="offset"/> — one step to take back.</summary>
    public void Write(int offset, int length, string inserted) => Document.Write(ContentChange.Write(offset, length, inserted));

    /// <summary>
    /// Replaces every <paramref name="find"/> — a regular expression where <paramref name="regex"/> says, otherwise the characters as written —
    /// with <paramref name="replacement"/>, as one step to take back; how many it replaced. Nothing, for a file read over its blocks.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="find"/> is not a regular expression.</exception>
    public int ReplaceEvery(string find, string replacement, bool regex, bool caseSensitive)
    {
        if (WholeText() is not { } original) return 0;

        var expression = new Regex(regex ? find : Regex.Escape(find), caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        var count = expression.Matches(original).Count;
        if (count > 0) WriteAll(expression.Replace(original, regex ? replacement : replacement.Replace("$", "$$")));
        return count;
    }

    // ── What the document holds ──────────────────────────────────────────────────

    /// <summary>The line endings the document is written with — judged from its start, for a file read over its blocks.</summary>
    public LineEndingKind LineEndings()
    {
        var document = Document.Current;
        return TextTransforms.DetectLineEnding(WholeText() ?? document.Slice(0, Math.Min(document.Length, LineEndingSample)));
    }

    /// <summary>
    /// Puts the caret at the start of <paramref name="line"/> (from one) and brings it onto the page — the code map's jump to a member, a
    /// search's step to its next match. Nothing, for a line the document does not have.
    /// </summary>
    public void MoveCaretToLine(int line)
    {
        var document = Document.Current;
        if (line < 1 || line > document.LineCount) return;

        Editor.MoveCaretTo(document.OffsetOf(line - 1));
        Editor.ScrollToLine(line - 1);
    }

    public void Dispose()
    {
        Shown.Dispose();
        Editor.Dispose();
        _file?.Dispose();
        _file = null;
    }
}
