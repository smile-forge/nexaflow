using System.Globalization;
using Nexaflow.Localization;

namespace Nexaflow.Features.Font.Models;

/// <summary>How a face leans: upright, italic (a cursive drawn for it) or oblique (the upright, slanted).</summary>
public enum FontSlant
{
    Upright,
    Italic,
    Oblique,
}

/// <summary>
/// One face of a font — Regular, Bold, Condensed Italic — as its own OpenType tables declare it: its names, its style, its
/// metrics in ems, its licensing and the characters it maps. Read by <see cref="OpenTypeReader"/> from the bytes of the file
/// that holds it (a single font, or one face of a collection), which it keeps, so it can hand whoever draws it a font of its
/// own (<see cref="ToSfnt"/>). Safe to read from any thread: what it reads lazily, it reads once.
/// </summary>
public sealed class FontFace
{
    private const int RegularWeight = 400;
    private const int NormalWidth = 5;

    private readonly byte[] _file;
    private readonly uint _flavor;
    private readonly IReadOnlyDictionary<uint, SfntTable> _tables;
    private readonly Lazy<IReadOnlyList<int>> _codePoints;
    private readonly Lazy<byte[]> _sfnt;

    internal FontFace(byte[] file, uint flavor, IReadOnlyDictionary<uint, SfntTable> tables, int indexInFile, bool inCollection, string? filePath)
    {
        _file = file;
        _flavor = flavor;
        _tables = tables;
        IndexInFile = indexInFile;
        IsInCollection = inCollection;
        FilePath = filePath;

        var names = OpenTypeNames.Read(Table(SfntTags.Name));
        FamilyName = names.Get(OpenTypeNames.Family) ?? names.Get(OpenTypeNames.TypographicFamily)
                     ?? (filePath is null ? "Font" : Path.GetFileNameWithoutExtension(filePath));
        TypographicFamilyName = names.Get(OpenTypeNames.TypographicFamily);
        FaceName = names.Get(OpenTypeNames.WwsSubfamily) ?? names.Get(OpenTypeNames.TypographicSubfamily)
                   ?? names.Get(OpenTypeNames.Subfamily) ?? Str.Get("Font.Detail.Regular");
        FullName = names.Get(OpenTypeNames.FullName);
        Copyright = names.Get(OpenTypeNames.Copyright);
        Trademark = names.Get(OpenTypeNames.Trademark);
        Manufacturer = names.Get(OpenTypeNames.Manufacturer);
        Designer = names.Get(OpenTypeNames.Designer);
        Description = names.Get(OpenTypeNames.Description);
        VendorUrl = names.Get(OpenTypeNames.VendorUrl);
        DesignerUrl = names.Get(OpenTypeNames.DesignerUrl);
        License = names.Get(OpenTypeNames.License);
        SampleText = names.Get(OpenTypeNames.SampleText);

        var head = Table(SfntTags.Head);
        UnitsPerEm = head.Length >= 20 && SfntBytes.U16(head, 18) is > 0 and var em ? em : 1000;
        int macStyle = head.Length >= 46 ? SfntBytes.U16(head, 44) : 0;

        var os2 = Table(SfntTags.Os2);
        bool hasOs2 = os2.Length >= 78;
        int fsSelection = hasOs2 ? SfntBytes.U16(os2, 62) : 0;
        Weight = hasOs2 && SfntBytes.U16(os2, 4) is > 0 and <= 1000 and var weight ? weight : (macStyle & 1) != 0 ? 700 : RegularWeight;
        WidthClass = hasOs2 && SfntBytes.U16(os2, 6) is >= 1 and <= 9 and var width ? width : NormalWidth;
        Slant = (fsSelection & 0x200) != 0 ? FontSlant.Oblique
              : (fsSelection & 0x1) != 0 || (macStyle & 0x2) != 0 ? FontSlant.Italic
              : FontSlant.Upright;
        EmbeddingFlags = hasOs2 ? SfntBytes.U16(os2, 8) : 0;

        // The ascent and descent a renderer lays lines out by: the typographic pair where the font asks for it, Windows' pair
        // otherwise, and hhea's where there is no OS/2 table at all.
        var hhea = Table(SfntTags.Hhea);
        double ascent, descent;
        if (hasOs2 && (fsSelection & 0x80) != 0) { ascent = SfntBytes.I16(os2, 68); descent = -SfntBytes.I16(os2, 70); }
        else if (hasOs2) { ascent = SfntBytes.U16(os2, 74); descent = SfntBytes.U16(os2, 76); }
        else if (hhea.Length >= 8) { ascent = SfntBytes.I16(hhea, 4); descent = -SfntBytes.I16(hhea, 6); }
        else { ascent = UnitsPerEm * 0.8; descent = UnitsPerEm * 0.2; }
        Baseline = ascent / UnitsPerEm;
        Height = (ascent + descent) / UnitsPerEm;

        if (os2.Length >= 30)
        {
            StrikethroughThickness = SfntBytes.I16(os2, 26) / (double)UnitsPerEm;
            StrikethroughPosition = SfntBytes.I16(os2, 28) / (double)UnitsPerEm;
        }
        if (os2.Length >= 90 && SfntBytes.U16(os2, 0) >= 2)
        {
            XHeight = SfntBytes.I16(os2, 86) / (double)UnitsPerEm;
            CapHeight = SfntBytes.I16(os2, 88) / (double)UnitsPerEm;
        }

        var post = Table(SfntTags.Post);
        if (post.Length >= 12)
        {
            UnderlinePosition = SfntBytes.I16(post, 8) / (double)UnitsPerEm;
            UnderlineThickness = SfntBytes.I16(post, 10) / (double)UnitsPerEm;
        }

        var maxp = Table(SfntTags.Maxp);
        GlyphCount = maxp.Length >= 6 ? SfntBytes.U16(maxp, 4) : 0;

        IsCff = flavor == SfntTags.CffFlavor || tables.ContainsKey(SfntTags.Cff) || tables.ContainsKey(SfntTags.Cff2);
        IsSymbol = CharacterMap.HasSymbolEncoding(Table(SfntTags.Cmap));
        Version = names.Get(OpenTypeNames.Version)
                  ?? (head.Length >= 8 ? (SfntBytes.I32(head, 4) / 65536.0).ToString("0.0##", CultureInfo.InvariantCulture) : null);

        _codePoints = new(() => CharacterMap.CodePoints(Table(SfntTags.Cmap)), LazyThreadSafetyMode.ExecutionAndPublication);
        _sfnt = new(BuildSfnt, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    // ── Names ────────────────────────────────────────────────────────────────

    /// <summary>The family the face belongs to as Windows groups it (name ID 1) — what a file's faces are listed under.</summary>
    public string FamilyName { get; }

    /// <summary>The designer's wider family (name ID 16), which can gather faces Windows lists apart; null when not given.</summary>
    public string? TypographicFamilyName { get; }

    /// <summary>The face within its family — "Bold Italic", "Semibold" — or the word for Regular when the font names none.</summary>
    public string FaceName { get; }

    public string? FullName { get; }
    public string? Copyright { get; }
    public string? Trademark { get; }
    public string? Manufacturer { get; }
    public string? Designer { get; }
    public string? Description { get; }
    public string? VendorUrl { get; }
    public string? DesignerUrl { get; }
    public string? License { get; }
    public string? SampleText { get; }
    public string? Version { get; }

    // ── Style ────────────────────────────────────────────────────────────────

    /// <summary>The OpenType weight, 1–1000: 400 regular, 700 bold.</summary>
    public int Weight { get; }

    /// <summary>The OpenType width class, 1 (ultra-condensed) to 9 (ultra-expanded); 5 is normal.</summary>
    public int WidthClass { get; }

    public FontSlant Slant { get; }

    /// <summary>A face of normal weight, width and slant — the one a family is represented by.</summary>
    public bool IsRegular => Weight == RegularWeight && WidthClass == NormalWidth && Slant == FontSlant.Upright;

    // ── Metrics, in ems ──────────────────────────────────────────────────────

    public int UnitsPerEm { get; }
    public double Height { get; }
    public double Baseline { get; }
    public double? CapHeight { get; }
    public double? XHeight { get; }
    public double UnderlinePosition { get; }
    public double UnderlineThickness { get; }
    public double StrikethroughPosition { get; }
    public double StrikethroughThickness { get; }

    // ── Technical ────────────────────────────────────────────────────────────

    /// <summary>Outlines drawn as PostScript (CFF) curves rather than TrueType's.</summary>
    public bool IsCff { get; }

    /// <summary>The face maps the symbol range rather than Unicode text.</summary>
    public bool IsSymbol { get; }

    public int GlyphCount { get; }

    /// <summary>The OS/2 <c>fsType</c> bits: what the font's licence lets a document embedding it do.</summary>
    public int EmbeddingFlags { get; }

    /// <summary>Where the face is in its file: its place in a collection, or 0.</summary>
    public int IndexInFile { get; }

    public bool IsInCollection { get; }

    /// <summary>The file the face came from, where it is known — a font file opened, or an installed font's file in the font store.</summary>
    public string? FilePath { get; internal set; }

    /// <summary>Every character the face maps to a glyph, in order. Read from its cmap the first time it is asked for.</summary>
    public IReadOnlyList<int> CodePoints => _codePoints.Value;

    /// <summary>
    /// The face as a font of its own: the file's bytes where the face is the whole file, or — for one face of a collection — its
    /// tables laid out behind an offset table of their own. Built once, when first asked for.
    /// </summary>
    public byte[] ToSfnt() => _sfnt.Value;

    internal ReadOnlySpan<byte> Table(uint tag) =>
        _tables.TryGetValue(tag, out var table) ? _file.AsSpan(table.Offset, table.Length) : default;

    private byte[] BuildSfnt()
    {
        if (!IsInCollection) return _file;
        return SfntWriter.Build(_flavor, _tables.Values
            .Select(t => new SfntWriter.Entry(t.Tag, t.Checksum, _file.AsMemory(t.Offset, t.Length)))
            .ToList());
    }

    public override string ToString() => $"{FamilyName} {FaceName}";
}

/// <summary>Where one table of a face sits in the file that holds it.</summary>
internal readonly record struct SfntTable(uint Tag, uint Checksum, int Offset, int Length);
