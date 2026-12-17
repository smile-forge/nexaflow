namespace Nexaflow.Fonts;

/// <summary>The fields of a face's <c>head</c> table that are read, by name. A field read past the table's end throws; a <c>Has…</c> says whether the table reaches it.</summary>
public static class HeadFields
{
    public static bool HasRevision(ReadOnlySpan<byte> head) => head.Length >= 8;

    /// <summary>The font's revision, a 16.16 fixed-point number.</summary>
    public static int Revision(ReadOnlySpan<byte> head) => SfntBytes.I32(head, 4);

    public static bool HasUnitsPerEm(ReadOnlySpan<byte> head) => head.Length >= 20;

    /// <summary>How many design units make the em.</summary>
    public static int UnitsPerEm(ReadOnlySpan<byte> head) => SfntBytes.U16(head, 18);

    public static bool HasMacStyle(ReadOnlySpan<byte> head) => head.Length >= 46;

    /// <summary>Bold (1) and italic (2), as the Mac reads a face's style.</summary>
    public static int MacStyle(ReadOnlySpan<byte> head) => SfntBytes.U16(head, 44);

    public static bool HasLocationFormat(ReadOnlySpan<byte> head) => head.Length >= 54;

    /// <summary>Whether the <c>loca</c> table holds 32-bit offsets rather than 16-bit halves.</summary>
    public static bool LongLocations(ReadOnlySpan<byte> head) => SfntBytes.I16(head, 50) == 1;
}
