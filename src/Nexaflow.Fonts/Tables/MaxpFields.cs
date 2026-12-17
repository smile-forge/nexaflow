namespace Nexaflow.Fonts;

/// <summary>The fields of a face's <c>maxp</c> table that are read, by name. A field read past the table's end throws; a <c>Has…</c> says whether the table reaches it.</summary>
public static class MaxpFields
{
    public static bool HasGlyphCount(ReadOnlySpan<byte> maxp) => maxp.Length >= 6;

    public static int GlyphCount(ReadOnlySpan<byte> maxp) => SfntBytes.U16(maxp, 4);
}
