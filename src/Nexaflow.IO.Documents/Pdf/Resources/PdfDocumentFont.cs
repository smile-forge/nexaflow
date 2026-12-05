using System.Collections.Concurrent;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Encodings;
using UglyToad.PdfPig.Parser.Parts;
using UglyToad.PdfPig.PdfFonts;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;
using FontEncoding = UglyToad.PdfPig.Fonts.Encodings.Encoding;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// A document's font as the engine sets it (<see cref="IPdfFont"/>), read by PdfPig: the codes its strings are read as, and what each
/// code draws — its outline in text space, an em to the unit, what it says and how far it moves the pen — worked out the first time
/// it is drawn and kept.
/// <para>
/// A glyph the document carries is drawn from its own outline. One it only names — the standard 14, a font the writer did not
/// embed, a letter a subset left out — is drawn by an installed face standing in (<see cref="PdfInstalledFaces"/>), stretched to the
/// advance the document gives it. A Type 3 glyph is drawn by the procedure the font names for it (<see cref="Procedure"/>), which
/// the engine runs.
/// </para>
/// </summary>
internal sealed class PdfDocumentFont : IPdfFont
{
    /// <summary>The most bytes one code of a composite font takes (9.7.6.2).</summary>
    private const int LongestCode = 4;

    private static readonly NameToken Subtype = NameToken.Create("Subtype");
    private static readonly NameToken Composite = NameToken.Create("Type0");
    private static readonly NameToken CharProcs = NameToken.Create("CharProcs");
    private static readonly NameToken EncodingKey = NameToken.Create("Encoding");
    private static readonly NameToken BaseEncoding = NameToken.Create("BaseEncoding");
    private static readonly NameToken Differences = NameToken.Create("Differences");
    private static readonly NameToken FontDescriptor = NameToken.Create("FontDescriptor");
    private static readonly NameToken DescendantFonts = NameToken.Create("DescendantFonts");
    private static readonly NameToken Flags = NameToken.Create("Flags");

    private readonly PdfDocumentResources _document;
    private readonly IFont _font;
    private readonly IToken _written;
    private readonly bool _composite;
    private readonly string?[]? _procedures;
    private readonly PdfStandInKind _kind;
    private readonly ConcurrentDictionary<int, PdfGlyphShape> _glyphs = new();
    private readonly ConcurrentDictionary<int, int> _codeLengths = new();

    /// <summary>
    /// <paramref name="font"/>, the font <paramref name="written"/> names, its dictionary <paramref name="dictionary"/>, the objects it
    /// was read from <paramref name="scanner"/>; read while <paramref name="document"/>'s reading is held.
    /// </summary>
    public PdfDocumentFont(PdfDocumentResources document, IFont font, IToken written, DictionaryToken? dictionary, IPdfTokenScanner scanner)
    {
        _document = document;
        _font = font;
        _written = written;

        var named = font.Name?.Data ?? font.Details?.Name;
        Name = Unprefixed(named);
        Vertical = font.IsVertical;
        var matrix = font.GetFontMatrix();
        FontMatrix = new LayoutMatrix(matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F);
        Ascent = font.GetAscent();
        Descent = font.GetDescent();

        _composite = dictionary is not null && dictionary.Data.TryGetValue(Subtype.Data, out var subtype) && Composite.Equals(subtype);
        _procedures = font is IType3Font type3 && dictionary is not null ? Procedures(type3, dictionary, scanner) : null;
        _kind = PdfStandInKinds.Of(DescriptorFlags(dictionary, scanner), named);
    }

    public string Name { get; }

    public bool Vertical { get; }

    public LayoutMatrix FontMatrix { get; }

    public double Ascent { get; }

    public double Descent { get; }

    public int Code(ReadOnlySpan<byte> bytes, out int code)
    {
        if (bytes.IsEmpty)
        {
            code = 0;
            return 1;
        }

        // A simple font reads one byte a code (9.6.2); a composite font as its CMap's code space ranges say (9.7.6.2).
        if (!_composite)
        {
            code = bytes[0];
            return 1;
        }

        try
        {
            var input = new MemoryInputBytes(bytes[..Math.Min(bytes.Length, LongestCode)].ToArray());
            input.MoveNext();
            code = _font.ReadCharacterCode(input, out var length);
            length = Math.Clamp(length, 1, bytes.Length);
            if (Vertical) _codeLengths.TryAdd(code, length);
            return length;
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            code = bytes[0];
            return 1;
        }
    }

    public PdfGlyphShape Glyph(int code) => _glyphs.GetOrAdd(code, static (asked, self) => self.Shape(asked), this);

    public string? Procedure(int code) => _procedures is { } names && code is >= 0 and < 256 ? names[code] : null;

    private PdfGlyphShape Shape(int code)
    {
        string text;
        double advance;
        PdfContour? outline = null;
        lock (_document.ReadingLock)
        {
            try
            {
                text = _font.TryGetUnicode(code, out var unicode) && unicode is not null ? unicode : string.Empty;
                advance = _font.GetBoundingBox(code).Width;
                if (_procedures is null && _font.TryGetNormalisedPath(code, out var path))
                    outline = PdfSubpathWriting.Contour(path, LayoutMatrix.Identity);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return PdfGlyphShape.Missing;
            }
        }

        if (_procedures is null && outline is null)
        {
            var details = _font.Details;
            outline = PdfInstalledFaces.Shared.Outline(Name, details?.IsBold ?? false, details?.IsItalic ?? false, _kind, text, code, advance);
        }

        if (outline is { IsEmpty: true }) outline = null;
        if (!Vertical) return new PdfGlyphShape(outline, text, advance);

        var (origin, down) = _document.Measured(_written, CodeBytes(code));
        return new PdfGlyphShape(outline, text, advance, down, origin);
    }

    /// <summary>The bytes <paramref name="code"/> was read from: as many as it took, its high byte first.</summary>
    private byte[] CodeBytes(int code)
    {
        if (!_codeLengths.TryGetValue(code, out var length))
            length = code > 0xFFFFFF ? 4 : code > 0xFFFF ? 3 : code > 0xFF ? 2 : 1;

        var bytes = new byte[length];
        for (var at = length - 1; at >= 0; at--, code >>= 8) bytes[at] = (byte)code;
        return bytes;
    }

    /// <summary>A font's name without the six capitals and a plus a subset of it is named with (9.6.4).</summary>
    private static string Unprefixed(string? name)
    {
        if (string.IsNullOrEmpty(name)) return string.Empty;
        return name.Length > 7 && name[6] == '+' && !name.AsSpan(0, 6).ContainsAnyExceptInRange('A', 'Z') ? name[7..] : name;
    }

    /// <summary>
    /// The name of the procedure each code of a Type 3 font is drawn by: the glyph name its encoding gives the code, where its
    /// <c>/CharProcs</c> has a procedure of that name and PdfPig finds one for the code (9.6.5).
    /// </summary>
    private static string?[] Procedures(IType3Font font, DictionaryToken dictionary, IPdfTokenScanner scanner)
    {
        var names = new string?[256];
        if (!dictionary.TryGet(CharProcs, scanner, out DictionaryToken? procedures) || EncodingOf(dictionary, scanner) is not { } encoding)
            return names;

        for (var code = 0; code < names.Length; code++)
        {
            var name = encoding.GetName(code);
            if (procedures.Data.ContainsKey(name) && font.TryGetCharProc(code, out _)) names[code] = name;
        }

        return names;
    }

    /// <summary>A Type 3 font's encoding: a named one, or a base encoding with its differences laid over it (9.6.6.1).</summary>
    private static FontEncoding? EncodingOf(DictionaryToken dictionary, IPdfTokenScanner scanner)
    {
        if (dictionary.TryGet(EncodingKey, scanner, out NameToken? named))
            return FontEncoding.TryGetNamedEncoding(named, out var namedEncoding) ? namedEncoding : null;

        if (!dictionary.TryGet(EncodingKey, scanner, out DictionaryToken? said)) return null;

        var under = said.TryGet(BaseEncoding, scanner, out NameToken? baseName)
                    && FontEncoding.TryGetNamedEncoding(baseName, out var found) && found is not null
            ? found
            : StandardEncoding.Instance;

        var differences = new List<(int, string)>();
        if (said.TryGet(Differences, scanner, out ArrayToken? array))
        {
            var code = 0;
            foreach (var item in array.Data)
            {
                switch (item)
                {
                    case NumericToken number:
                        code = number.Int;
                        break;
                    case NameToken name:
                        differences.Add((code++, name.Data));
                        break;
                }
            }
        }

        return new DifferenceBasedEncoding(under, differences);
    }

    /// <summary>The flags of the font's descriptor — a composite font's, its descendant's (9.7.4) — or null where it has none.</summary>
    private static FontDescriptorFlags? DescriptorFlags(DictionaryToken? dictionary, IPdfTokenScanner scanner)
    {
        if (dictionary is null) return null;

        if (dictionary.TryGet(DescendantFonts, scanner, out ArrayToken? descendants) && descendants.Length > 0 &&
            DirectObjectFinder.TryGet(descendants.Data[0], scanner, out DictionaryToken? descendant))
            dictionary = descendant;

        return dictionary.TryGet(FontDescriptor, scanner, out DictionaryToken? descriptor) &&
               descriptor.TryGet(Flags, scanner, out NumericToken? flags)
            ? (FontDescriptorFlags)flags.Int
            : null;
    }
}
