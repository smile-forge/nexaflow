using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.TrueType;
using UglyToad.PdfPig.Fonts.TrueType.Parser;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// The faces installed on this machine, standing in for the fonts a document names without carrying: the installed family of a
/// font's name (<see cref="PdfStandIns.Family"/>), its weight and slant, then families of the kind it asks for
/// (<see cref="PdfStandInKinds"/>), each letter drawn from the first face that has it. The faces are read by PdfPig's TrueType
/// parser from the fonts folders — no toolkit's text stack — and known by the family names their own name tables give, so a
/// face is found however its file is named.
/// <para>
/// The folders are looked through once, the first time a stand-in is needed, each file's name table read and nothing else; a face
/// is read whole only when it is first drawn from.
/// </para>
/// </summary>
internal sealed class PdfInstalledFaces
{
    /// <summary>Where a symbol face (Symbol, Wingdings) keeps the glyphs a document sets by single-byte codes.</summary>
    private const int SymbolPage = 0xF000;

    /// <summary>The faces installed on this machine, read when first asked about.</summary>
    public static PdfInstalledFaces Shared { get; } = new(Folders());

    private readonly Lazy<IReadOnlyDictionary<string, FaceFile[]>> _families;
    private readonly ConcurrentDictionary<FaceFile, Lazy<StandInFace?>> _faces = new();
    /// <summary>The faces standing in for each font, nearest first, as the files they are in: found once, each read only when drawn from.</summary>
    private readonly ConcurrentDictionary<(string Name, bool Bold, bool Italic, PdfStandInKind Kind), FaceFile[]> _chains = new();

    private PdfInstalledFaces(IReadOnlyList<string> folders) => _families = new(() => Index(folders));

    /// <summary>
    /// <paramref name="text"/> drawn by the faces standing in for a font named <paramref name="name"/>, in text space, an em to the
    /// unit: each letter from the first face that has it, one code's letters together stretched to the <paramref name="advance"/>
    /// the document gives the code. Empty for text that is only space; null where nothing says what the code is, or no face has
    /// any of its letters.
    /// </summary>
    public PdfContour? Outline(string name, bool bold, bool italic, PdfStandInKind kind, string text, int code, double advance)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (string.IsNullOrWhiteSpace(text)) return PdfContour.Empty;

        var faces = _chains.GetOrAdd((name, bold, italic, kind), static (key, self) => self.Chain(key.Name, key.Bold, key.Italic, key.Kind), this);
        if (faces.Length == 0) return null;

        var writer = new PdfContour.Writer();
        var x = 0.0;
        var any = false;
        var single = text.EnumerateRunes().Count() == 1;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Glyph(faces, rune.Value, single ? code : -1) is not { } found || found.Face.Drawn(found.Index) is not { } glyph) continue;
            any = true;

            // A face's outline is in its own units, y up as text space is. The whole text of one code (a ligature's letters, say)
            // shares the code's advance.
            var stretch = advance > 0 && glyph.Width > 0 && single ? advance / glyph.Width : 1;
            PdfSubpathWriting.Write(glyph.Path, writer, new LayoutMatrix(stretch / found.Face.UnitsPerEm, 0, 0, 1 / found.Face.UnitsPerEm, x, 0));
            x += glyph.Width * stretch;
        }

        return any ? writer.Take() : null;
    }

    /// <summary>
    /// The first face holding <paramref name="character"/>, each read only once those before it lack it — so a page of Latin text never
    /// reads the CJK faces at the end of its chain. A symbol face keeps its glyphs at U+F000 plus the code a document sets them by rather
    /// than at their Unicode meaning, so for a one-letter code it is asked for that too.
    /// </summary>
    private (StandInFace Face, int Index)? Glyph(FaceFile[] files, int character, int code)
    {
        foreach (var file in files)
        {
            if (Face(file) is not { } face) continue;

            var index = face.Unicode(character);
            if (index > 0) return (face, index);
            if (code is >= 0 and <= 0xFF && (index = face.Symbol(SymbolPage + code)) > 0) return (face, index);
        }

        return null;
    }

    /// <summary>The files of the faces that stand in for a font, nearest first: the installed family of its name, then those of its kind.</summary>
    private FaceFile[] Chain(string name, bool bold, bool italic, PdfStandInKind kind)
    {
        var files = new List<FaceFile>();
        foreach (var family in PdfStandInKinds.Families(kind).Prepend(PdfStandIns.Family(name)))
            if (Nearest(family, bold, italic) is { } file && !files.Contains(file))
                files.Add(file);
        return [.. files];
    }

    /// <summary>The file of <paramref name="family"/>'s installed face nearest the weight and slant asked for, or null where none is installed.</summary>
    private FaceFile? Nearest(string family, bool bold, bool italic) =>
        _families.Value.TryGetValue(family, out var files) ? files.MinBy(file => (file.Bold == bold ? 0 : 2) + (file.Italic == italic ? 0 : 1)) : null;

    /// <summary>The face <paramref name="file"/> holds, read the first time anything is drawn from it; null where it cannot be read.</summary>
    private StandInFace? Face(FaceFile file) => _faces.GetOrAdd(file, static file => new Lazy<StandInFace?>(() => Read(file))).Value;

    [LocalDiskOnly("fonts installed on this machine")]
    private static StandInFace? Read(FaceFile file)
    {
        try
        {
            // A face in a collection is read where its table directory is; its tables are placed from the start of the file.
            var data = new TrueTypeDataBytes(File.ReadAllBytes(file.Path));
            data.Seek(file.Offset);
            return new StandInFace(TrueTypeFontParser.Parse(data));
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The folders fonts are installed in: the machine's, and the user's own.</summary>
    private static IReadOnlyList<string> Folders() =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts"),
    ];

    /// <summary>Every face in <paramref name="folders"/>, by the family its name table gives it.</summary>
    [LocalDiskOnly("fonts installed on this machine")]
    private static IReadOnlyDictionary<string, FaceFile[]> Index(IReadOnlyList<string> folders)
    {
        var families = new Dictionary<string, List<FaceFile>>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            string[] files;
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
                files = Directory.GetFiles(folder);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var path in files)
            {
                if (Path.GetExtension(path).ToLowerInvariant() is not (".ttf" or ".otf" or ".ttc" or ".otc")) continue;

                foreach (var face in FaceNames.Read(path))
                {
                    if (!families.TryGetValue(face.Family, out var list)) families[face.Family] = list = [];
                    list.Add(face);
                }
            }
        }

        return families.ToDictionary(static family => family.Key, static family => family.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>One installed face: the file it is in, where its table directory starts there, its family, weight and slant.</summary>
    private readonly record struct FaceFile(string Path, long Offset, string Family, bool Bold, bool Italic);

    /// <summary>
    /// One installed face, shared by every document that draws from it. PdfPig reads a face's tables as it is asked, so it is asked
    /// one question at a time; what it answers about a letter is kept, so each is asked once and every later page reads it without
    /// waiting on the others.
    /// </summary>
    private sealed class StandInFace(TrueTypeFont font)
    {
        private readonly TrueTypeFont _font = font;
        private readonly Lock _reading = new();
        private readonly ConcurrentDictionary<int, int> _unicode = new();
        private readonly ConcurrentDictionary<int, int> _symbol = new();
        private readonly ConcurrentDictionary<int, (IReadOnlyList<PdfSubpath> Path, double Width)?> _drawn = new();

        /// <summary>How many of the face's units make an em.</summary>
        public double UnitsPerEm { get; } = Math.Max(1, font.GetUnitsPerEm());

        /// <summary>The glyph the face draws <paramref name="character"/> with, by its Unicode map; 0 where it has none.</summary>
        public int Unicode(int character) => _unicode.GetOrAdd(character, static (asked, self) =>
        {
            lock (self._reading) return self._font.WindowsUnicodeCMap?.CharacterCodeToGlyphIndex(asked) ?? 0;
        }, this);

        /// <summary>The glyph a symbol face keeps at <paramref name="code"/>; 0 where it is no symbol face, or has none there.</summary>
        public int Symbol(int code) => _symbol.GetOrAdd(code, static (asked, self) =>
        {
            lock (self._reading) return self._font.WindowsSymbolCMap?.CharacterCodeToGlyphIndex(asked) ?? 0;
        }, this);

        /// <summary>Glyph <paramref name="index"/>'s outline in the face's units, and its advance in ems; null where it has no outline.</summary>
        public (IReadOnlyList<PdfSubpath> Path, double Width)? Drawn(int index) => _drawn.GetOrAdd(index, static (asked, self) =>
        {
            lock (self._reading)
            {
                // Asked by its index, the code is not looked up: the mapping given answers it.
                if (!self._font.TryGetPath(0, _ => asked, out var path) || path is null) return null;
                return (path, self._font.TryGetAdvanceWidth(0, _ => asked, out var width) ? width / self.UnitsPerEm : 0);
            }
        }, this);
    }

    /// <summary>
    /// The faces a font file holds, read from their name tables (OpenType <c>name</c>, <c>OS/2</c>) without reading their glyphs: a
    /// collection's every face, by where its table directory is.
    /// </summary>
    private static class FaceNames
    {
        private const uint Collection = 0x74746366;    // 'ttcf'
        private const uint NameTable = 0x6E616D65;     // 'name'
        private const uint StyleTable = 0x4F532F32;    // 'OS/2'
        private const int FamilyName = 1;
        private const int StyleName = 2;
        private const int EnglishUs = 0x0409;

        [LocalDiskOnly("fonts installed on this machine")]
        public static List<FaceFile> Read(string path)
        {
            var faces = new List<FaceFile>();
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
                var head = Bytes(file, 0, 12);
                var offsets = new List<long>();
                if (BinaryPrimitives.ReadUInt32BigEndian(head) == Collection)
                {
                    var count = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(8));
                    var listed = Bytes(file, 12, (int)Math.Min(count, 1024) * 4);
                    for (var at = 0; at + 4 <= listed.Length; at += 4) offsets.Add(BinaryPrimitives.ReadUInt32BigEndian(listed.AsSpan(at)));
                }
                else
                {
                    offsets.Add(0);
                }

                foreach (var offset in offsets)
                    if (Face(file, path, offset) is { } face)
                        faces.Add(face);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }

            return faces;
        }

        private static FaceFile? Face(FileStream file, string path, long offset)
        {
            var directory = Bytes(file, offset, 12);
            var tables = BinaryPrimitives.ReadUInt16BigEndian(directory.AsSpan(4));
            var records = Bytes(file, offset + 12, tables * 16);

            (uint Offset, uint Length)? names = null, style = null;
            for (var at = 0; at + 16 <= records.Length; at += 16)
            {
                var tag = BinaryPrimitives.ReadUInt32BigEndian(records.AsSpan(at));
                var place = (BinaryPrimitives.ReadUInt32BigEndian(records.AsSpan(at + 8)), BinaryPrimitives.ReadUInt32BigEndian(records.AsSpan(at + 12)));
                if (tag == NameTable) names = place;
                else if (tag == StyleTable) style = place;
            }

            if (names is not { } nameTable || nameTable.Length is 0 or > 1 << 20) return null;
            var table = Bytes(file, nameTable.Offset, (int)nameTable.Length);
            if (Name(table, FamilyName) is not { Length: > 0 } family) return null;

            bool bold, italic;
            if (style is { Length: >= 64 } styleTable)
            {
                // OS/2: usWeightClass at 4, fsSelection at 62 — bit 0 italic, bit 5 bold.
                var said = Bytes(file, styleTable.Offset, 64);
                var weight = BinaryPrimitives.ReadUInt16BigEndian(said.AsSpan(4));
                var selection = BinaryPrimitives.ReadUInt16BigEndian(said.AsSpan(62));
                bold = (selection & 0x20) != 0 || weight >= 600;
                italic = (selection & 0x01) != 0;
            }
            else
            {
                var styled = Name(table, StyleName) ?? string.Empty;
                bold = styled.Contains("Bold", StringComparison.OrdinalIgnoreCase);
                italic = styled.Contains("Italic", StringComparison.OrdinalIgnoreCase) || styled.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
            }

            return new FaceFile(path, offset, family, bold, italic);
        }

        /// <summary>
        /// Name <paramref name="id"/> of a name table: Windows' in US English first, then Windows' in any language, then the Mac's
        /// in Roman; null where it has none.
        /// </summary>
        private static string? Name(byte[] table, int id)
        {
            if (table.Length < 6) return null;
            var count = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(2));
            var strings = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(4));

            string? windows = null, mac = null;
            for (var record = 6; record + 12 <= table.Length && count-- > 0; record += 12)
            {
                if (BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 6)) != id) continue;

                var platform = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record));
                var language = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 4));
                var length = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 8));
                var start = strings + BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 10));
                if (start + length > table.Length) continue;

                var text = table.AsSpan(start, length);
                if (platform == 3)
                {
                    var name = Encoding.BigEndianUnicode.GetString(text);
                    if (language == EnglishUs) return name;
                    windows ??= name;
                }
                else if (platform == 1)
                {
                    mac ??= Encoding.Latin1.GetString(text);
                }
            }

            return windows ?? mac;
        }

        private static byte[] Bytes(FileStream file, long at, int count)
        {
            var bytes = new byte[count];
            file.Seek(at, SeekOrigin.Begin);
            file.ReadExactly(bytes);
            return bytes;
        }
    }
}
