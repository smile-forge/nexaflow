namespace Nexaflow.Terminal;

/// <summary>How a <see cref="TerminalColor"/> is named.</summary>
public enum TerminalColorKind : byte
{
    /// <summary>The terminal's own colour for text or for the page behind it: what is drawn when a program asks for none.</summary>
    Default,

    /// <summary>One of the 256 colours of the xterm palette: the 16 named ones (0–15), the 6×6×6 cube and the grey ramp.</summary>
    Palette,

    /// <summary>A colour given as its red, green and blue (SGR 38;2 / 48;2).</summary>
    Rgb,
}

/// <summary>
/// A cell's colour as the program asked for it: the terminal's default, an entry of the 256-colour palette, or a 24-bit colour. Which
/// colour a palette entry is drawn in is the surface's to say — the 16 named entries follow the theme — so the engine keeps the name, not
/// a colour. Four bytes, so a cell stays small.
/// </summary>
public readonly record struct TerminalColor
{
    private const int KindShift = 24;

    private readonly uint _packed;

    private TerminalColor(uint packed) => _packed = packed;

    /// <summary>The terminal's own colour.</summary>
    public static TerminalColor Default => default;

    /// <summary>Entry <paramref name="index"/> of the 256-colour palette.</summary>
    public static TerminalColor Palette(byte index) => new(((uint)TerminalColorKind.Palette << KindShift) | index);

    /// <summary>The colour made of <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>.</summary>
    public static TerminalColor Rgb(byte red, byte green, byte blue)
        => new(((uint)TerminalColorKind.Rgb << KindShift) | ((uint)red << 16) | ((uint)green << 8) | blue);

    public TerminalColorKind Kind => (TerminalColorKind)(_packed >> KindShift);

    public bool IsDefault => Kind == TerminalColorKind.Default;

    /// <summary>The palette entry, for a <see cref="TerminalColorKind.Palette"/> colour.</summary>
    public byte Index => (byte)_packed;

    public byte Red => (byte)(_packed >> 16);

    public byte Green => (byte)(_packed >> 8);

    public byte Blue => (byte)_packed;

    /// <summary>The bright twin of one of the eight basic palette colours (0–7), as a bold weight shows them in many terminals; any other
    /// colour as it is.</summary>
    public TerminalColor Brightened => Kind == TerminalColorKind.Palette && Index < 8 ? Palette((byte)(Index + 8)) : this;

    public override string ToString() => Kind switch
    {
        TerminalColorKind.Palette => $"palette {Index}",
        TerminalColorKind.Rgb     => $"#{Red:X2}{Green:X2}{Blue:X2}",
        _                         => "default",
    };
}
