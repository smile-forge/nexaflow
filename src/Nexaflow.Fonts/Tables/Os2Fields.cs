namespace Nexaflow.Fonts;

/// <summary>The fields of a face's <c>OS/2</c> table that are read, by name. A field read past the table's end throws; a <c>Has…</c> says whether the table reaches it.</summary>
public static class Os2Fields
{
    /// <summary>The <c>fsSelection</c> bit of an italic face.</summary>
    public const int Italic = 0x1;

    /// <summary>The <c>fsSelection</c> bit by which a face asks to be measured by its typographic metrics.</summary>
    public const int UseTypoMetrics = 0x80;

    /// <summary>The <c>fsSelection</c> bit of an oblique face.</summary>
    public const int Oblique = 0x200;

    public static int Version(ReadOnlySpan<byte> os2) => SfntBytes.U16(os2, 0);

    public static bool HasStrikeout(ReadOnlySpan<byte> os2) => os2.Length >= 30;

    public static short StrikeoutSize(ReadOnlySpan<byte> os2) => SfntBytes.I16(os2, 26);

    /// <summary>Where the top of a strike through stands above the baseline, in design units.</summary>
    public static short StrikeoutPosition(ReadOnlySpan<byte> os2) => SfntBytes.I16(os2, 28);

    /// <summary>Whether the table holds the whole of version 0, through <c>usWinDescent</c>: every field from the weight to the Windows descent.</summary>
    public static bool HasWindowsMetrics(ReadOnlySpan<byte> os2) => os2.Length >= 78;

    /// <summary>The weight, 1–1000: 400 regular, 700 bold.</summary>
    public static int WeightClass(ReadOnlySpan<byte> os2) => SfntBytes.U16(os2, 4);

    /// <summary>The width class, 1 (ultra-condensed) to 9 (ultra-expanded); 5 is normal.</summary>
    public static int WidthClass(ReadOnlySpan<byte> os2) => SfntBytes.U16(os2, 6);

    /// <summary>The <c>fsType</c> bits: what the font's licence lets a document embedding it do.</summary>
    public static int EmbeddingFlags(ReadOnlySpan<byte> os2) => SfntBytes.U16(os2, 8);

    /// <summary>The <c>fsSelection</c> bits: <see cref="Italic"/>, <see cref="UseTypoMetrics"/>, <see cref="Oblique"/> and the rest.</summary>
    public static int Selection(ReadOnlySpan<byte> os2) => SfntBytes.U16(os2, 62);

    public static short TypoAscender(ReadOnlySpan<byte> os2) => SfntBytes.I16(os2, 68);

    /// <summary>The typographic descender, less than nothing for below the baseline.</summary>
    public static short TypoDescender(ReadOnlySpan<byte> os2) => SfntBytes.I16(os2, 70);

    public static short TypoLineGap(ReadOnlySpan<byte> os2) => SfntBytes.I16(os2, 72);

    public static int WinAscent(ReadOnlySpan<byte> os2) => SfntBytes.U16(os2, 74);

    /// <summary>The Windows descent, more than nothing for below the baseline.</summary>
    public static int WinDescent(ReadOnlySpan<byte> os2) => SfntBytes.U16(os2, 76);

    /// <summary>Whether the table, version 2 or later, reaches the x-height and cap height.</summary>
    public static bool HasHeights(ReadOnlySpan<byte> os2) => os2.Length >= 90 && Version(os2) >= 2;

    public static short XHeight(ReadOnlySpan<byte> os2) => SfntBytes.I16(os2, 86);

    public static short CapHeight(ReadOnlySpan<byte> os2) => SfntBytes.I16(os2, 88);
}
