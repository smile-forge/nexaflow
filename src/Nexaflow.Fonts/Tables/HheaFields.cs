namespace Nexaflow.Fonts;

/// <summary>The fields of a face's horizontal header (<c>hhea</c>) that are read, by name. A field read past the table's end throws; a <c>Has…</c> says whether the table reaches it.</summary>
public static class HheaFields
{
    public static bool HasAscentDescent(ReadOnlySpan<byte> hhea) => hhea.Length >= 8;

    /// <summary>How far above the baseline the face reaches, in design units.</summary>
    public static short Ascender(ReadOnlySpan<byte> hhea) => SfntBytes.I16(hhea, 4);

    /// <summary>How far below the baseline the face reaches, in design units: less than nothing for below.</summary>
    public static short Descender(ReadOnlySpan<byte> hhea) => SfntBytes.I16(hhea, 6);

    public static bool HasLineGap(ReadOnlySpan<byte> hhea) => hhea.Length >= 10;

    /// <summary>The gap between one line's descender and the next one's ascender, in design units.</summary>
    public static short LineGap(ReadOnlySpan<byte> hhea) => SfntBytes.I16(hhea, 8);

    public static bool HasMetricCount(ReadOnlySpan<byte> hhea) => hhea.Length >= 36;

    /// <summary>How many glyphs the <c>hmtx</c> table gives an advance of their own; the rest take the last one's.</summary>
    public static int MetricCount(ReadOnlySpan<byte> hhea) => SfntBytes.U16(hhea, 34);
}
