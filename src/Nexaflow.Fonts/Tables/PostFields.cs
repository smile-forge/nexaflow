namespace Nexaflow.Fonts;

/// <summary>The fields of a face's <c>post</c> table that are read, by name. A field read past the table's end throws; a <c>Has…</c> says whether the table reaches it.</summary>
public static class PostFields
{
    public static bool HasUnderline(ReadOnlySpan<byte> post) => post.Length >= 12;

    /// <summary>Where the top of an underline stands above the baseline, in design units: less than nothing for below.</summary>
    public static short UnderlinePosition(ReadOnlySpan<byte> post) => SfntBytes.I16(post, 8);

    public static short UnderlineThickness(ReadOnlySpan<byte> post) => SfntBytes.I16(post, 10);
}
