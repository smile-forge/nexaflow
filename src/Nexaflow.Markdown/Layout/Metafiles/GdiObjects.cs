namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>Something a metafile makes and selects into its device: a pen, a brush or a font — or something it makes and never draws with.</summary>
internal abstract record GdiObject;

/// <summary>
/// A pen: its style — its kind in the low bits (solid, dashed, none…), its ends and corners above them — how wide it is in the metafile's units
/// (nought, or one where it is cosmetic, for a device pixel), and its colour as GDI writes one, 0x00BBGGRR.
/// </summary>
internal sealed record GdiPen(int Style, double Width, uint Colour, bool Geometric, IReadOnlyList<double>? Steps = null) : GdiObject
{
    public const int Solid = 0, Dash = 1, Dot = 2, DashDot = 3, DashDotDot = 4, None = 5, InsideFrame = 6, UserStyle = 7, Alternate = 8;

    public int Kind => Style & 0xF;

    public static GdiPen Black { get; } = new(Solid, 0, 0x000000, Geometric: false);
}

/// <summary>A brush: solid, none, hatched in one of six ways, or a pattern of pixels repeated.</summary>
internal sealed record GdiBrush(int Style, uint Colour, int Hatch, LayoutPicture? Pattern = null, int PatternAcross = 0, int PatternDown = 0) : GdiObject
{
    public const int Solid = 0, None = 1, Hatched = 2, Patterned = 3;

    public static GdiBrush White { get; } = new(Solid, 0xFFFFFF, 0);
}

/// <summary>
/// A font as GDI asks for one: its height in the metafile's units — negative for the height of its characters, positive for their cell —
/// its angle in tenths of a degree, weight, slant, lines and face, and the character set its single-byte words are written in.
/// </summary>
internal sealed record GdiFont(double Height, int Escapement, int Weight, bool Italic, bool Underline, bool Strikeout, string Face, int Charset = 0)
    : GdiObject
{
    public static GdiFont Usual { get; } = new(0, 0, 400, false, false, false, "Arial");
}

/// <summary>A region a Windows metafile makes: its rectangles, in the metafile's units.</summary>
internal sealed record GdiRegion(IReadOnlyList<LayoutRect> Boxes) : GdiObject;

/// <summary>What a metafile makes that draws nothing here — a palette, a colour space — kept only so its slot is taken.</summary>
internal sealed record GdiKept : GdiObject
{
    public static GdiKept Instance { get; } = new();
}

/// <summary>The objects every device holds from the start, named by their index (GDI's stock objects).</summary>
internal static class GdiStock
{
    public static GdiObject? Of(int index) => index switch
    {
        0 => new GdiBrush(GdiBrush.Solid, 0xFFFFFF, 0),
        1 => new GdiBrush(GdiBrush.Solid, 0xC0C0C0, 0),
        2 => new GdiBrush(GdiBrush.Solid, 0x808080, 0),
        3 => new GdiBrush(GdiBrush.Solid, 0x404040, 0),
        4 => new GdiBrush(GdiBrush.Solid, 0x000000, 0),
        5 => new GdiBrush(GdiBrush.None, 0, 0),
        6 => new GdiPen(GdiPen.Solid, 0, 0xFFFFFF, Geometric: false),
        7 => GdiPen.Black,
        8 => new GdiPen(GdiPen.None, 0, 0, Geometric: false),
        10 or 11 or 16 => GdiFont.Usual with { Face = "Courier New" },
        12 or 13 or 14 or 17 => GdiFont.Usual,
        15 => GdiKept.Instance,
        18 => GdiBrush.White,
        19 => GdiPen.Black,
        _ => null,
    };
}
