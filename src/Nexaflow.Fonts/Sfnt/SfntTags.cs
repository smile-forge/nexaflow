namespace Nexaflow.Fonts;

/// <summary>The four-byte tags a font file and its tables are known by.</summary>
public static class SfntTags
{
    public const uint CollectionTag  = 0x74746366; // 'ttcf'
    public const uint TrueTypeFlavor = 0x00010000;
    public const uint CffFlavor      = 0x4F54544F; // 'OTTO'
    public const uint AppleTrueType  = 0x74727565; // 'true'

    public const uint Cff  = 0x43464620; // 'CFF '
    public const uint Cff2 = 0x43464632;
    public const uint Cmap = 0x636D6170;
    public const uint Glyf = 0x676C7966;
    public const uint Head = 0x68656164;
    public const uint Hhea = 0x68686561;
    public const uint Hmtx = 0x686D7478;
    public const uint Loca = 0x6C6F6361;
    public const uint Math = 0x4D415448; // 'MATH'
    public const uint Maxp = 0x6D617870;
    public const uint Name = 0x6E616D65;
    public const uint Os2  = 0x4F532F32; // 'OS/2'
    public const uint Post = 0x706F7374;

    /// <summary>Whether <paramref name="tag"/> opens a single font: TrueType outlines, CFF outlines, or Apple's TrueType.</summary>
    public static bool IsFontFlavor(uint tag) => tag is TrueTypeFlavor or CffFlavor or AppleTrueType;

    /// <summary>The tag four characters spell, as a font file stores it.</summary>
    public static uint Of(string tag)
    {
        if (tag.Length != 4) throw new ArgumentException("A table's tag is four characters.", nameof(tag));
        return (uint)((tag[0] << 24) | (tag[1] << 16) | (tag[2] << 8) | tag[3]);
    }
}
