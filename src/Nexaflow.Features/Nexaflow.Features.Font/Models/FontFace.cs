using System.Globalization;
using Nexaflow.Localization;
using Nexaflow.Fonts;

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

    private readonly SfntFace _face;
    private readonly Lazy<IReadOnlyList<int>> _codePoints;
    private readonly Lazy<byte[]> _sfnt;

    internal FontFace(SfntFace face, string? filePath)
    {
        _face = face;
        IndexInFile = face.Index;
        IsInCollection = face.InCollection;
        FilePath = filePath;

        var names = FontNames.Read(Table(SfntTags.Name));
        FamilyName = names.Get(FontNames.Family) ?? names.Get(FontNames.TypographicFamily)
                     ?? (filePath is null ? "Font" : Path.GetFileNameWithoutExtension(filePath));
        TypographicFamilyName = names.Get(FontNames.TypographicFamily);
        FaceName = names.Get(FontNames.WwsSubfamily) ?? names.Get(FontNames.TypographicSubfamily)
                   ?? names.Get(FontNames.Subfamily) ?? Str.Get("Font.Detail.Regular");
        FullName = names.Get(FontNames.FullName);
        Copyright = names.Get(FontNames.Copyright);
        Trademark = names.Get(FontNames.Trademark);
        Manufacturer = names.Get(FontNames.Manufacturer);
        Designer = names.Get(FontNames.Designer);
        Description = names.Get(FontNames.Description);
        VendorUrl = names.Get(FontNames.VendorUrl);
        DesignerUrl = names.Get(FontNames.DesignerUrl);
        License = names.Get(FontNames.License);
        SampleText = names.Get(FontNames.SampleText);

        var head = Table(SfntTags.Head);
        UnitsPerEm = HeadFields.HasUnitsPerEm(head) && HeadFields.UnitsPerEm(head) is > 0 and var em ? em : 1000;
        int macStyle = HeadFields.HasMacStyle(head) ? HeadFields.MacStyle(head) : 0;

        var os2 = Table(SfntTags.Os2);
        bool hasOs2 = Os2Fields.HasWindowsMetrics(os2);
        int fsSelection = hasOs2 ? Os2Fields.Selection(os2) : 0;
        Weight = hasOs2 && Os2Fields.WeightClass(os2) is > 0 and <= 1000 and var weight ? weight : (macStyle & 1) != 0 ? 700 : RegularWeight;
        WidthClass = hasOs2 && Os2Fields.WidthClass(os2) is >= 1 and <= 9 and var width ? width : NormalWidth;
        Slant = (fsSelection & Os2Fields.Oblique) != 0 ? FontSlant.Oblique
              : (fsSelection & Os2Fields.Italic) != 0 || (macStyle & 0x2) != 0 ? FontSlant.Italic
              : FontSlant.Upright;
        EmbeddingFlags = hasOs2 ? Os2Fields.EmbeddingFlags(os2) : 0;

        // The ascent and descent a renderer lays lines out by: the typographic pair where the font asks for it, Windows' pair
        // otherwise, and hhea's where there is no OS/2 table at all.
        var hhea = Table(SfntTags.Hhea);
        double ascent, descent;
        if (hasOs2 && (fsSelection & Os2Fields.UseTypoMetrics) != 0) { ascent = Os2Fields.TypoAscender(os2); descent = -Os2Fields.TypoDescender(os2); }
        else if (hasOs2) { ascent = Os2Fields.WinAscent(os2); descent = Os2Fields.WinDescent(os2); }
        else if (HheaFields.HasAscentDescent(hhea)) { ascent = HheaFields.Ascender(hhea); descent = -HheaFields.Descender(hhea); }
        else { ascent = UnitsPerEm * 0.8; descent = UnitsPerEm * 0.2; }
        Baseline = ascent / UnitsPerEm;
        Height = (ascent + descent) / UnitsPerEm;

        if (Os2Fields.HasStrikeout(os2))
        {
            StrikethroughThickness = Os2Fields.StrikeoutSize(os2) / (double)UnitsPerEm;
            StrikethroughPosition = Os2Fields.StrikeoutPosition(os2) / (double)UnitsPerEm;
        }
        if (Os2Fields.HasHeights(os2))
        {
            XHeight = Os2Fields.XHeight(os2) / (double)UnitsPerEm;
            CapHeight = Os2Fields.CapHeight(os2) / (double)UnitsPerEm;
        }

        var post = Table(SfntTags.Post);
        if (PostFields.HasUnderline(post))
        {
            UnderlinePosition = PostFields.UnderlinePosition(post) / (double)UnitsPerEm;
            UnderlineThickness = PostFields.UnderlineThickness(post) / (double)UnitsPerEm;
        }

        var maxp = Table(SfntTags.Maxp);
        GlyphCount = MaxpFields.HasGlyphCount(maxp) ? MaxpFields.GlyphCount(maxp) : 0;

        IsCff = face.Flavor == SfntTags.CffFlavor || face.Tables.ContainsKey(SfntTags.Cff) || face.Tables.ContainsKey(SfntTags.Cff2);
        IsSymbol = CharacterMapTable.HasSymbolEncoding(Table(SfntTags.Cmap));
        Version = names.Get(FontNames.Version)
                  ?? (HeadFields.HasRevision(head) ? (HeadFields.Revision(head) / 65536.0).ToString("0.0##", CultureInfo.InvariantCulture) : null);

        _codePoints = new(() => CharacterMapTable.CodePoints(Table(SfntTags.Cmap)), LazyThreadSafetyMode.ExecutionAndPublication);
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


    internal ReadOnlySpan<byte> Table(uint tag) => _face.Table(tag);

    private byte[] BuildSfnt()
    {
        if (!IsInCollection) return _face.File;
        return SfntWriter.Build(_face.Flavor, _face.Tables.Values
            .Select(t => new SfntWriter.Entry(t.Tag, t.Checksum, _face.File.AsMemory(t.Offset, t.Length)))
            .ToList());
    }

    public override string ToString() => $"{FamilyName} {FaceName}";
}
