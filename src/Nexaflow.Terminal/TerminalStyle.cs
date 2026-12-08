namespace Nexaflow.Terminal;

/// <summary>How a cell's character is drawn, beyond its colours (SGR 1–9 and their resets).</summary>
[Flags]
public enum TerminalAttributes : ushort
{
    None          = 0,
    Bold          = 1 << 0,
    Faint         = 1 << 1,
    Italic        = 1 << 2,
    Underline     = 1 << 3,
    Blink         = 1 << 4,
    Inverse       = 1 << 5,
    Hidden        = 1 << 6,
    Strikethrough = 1 << 7,
    Overline      = 1 << 8,
}

/// <summary>
/// The pen a cell was written with: its colours and attributes, as Select Graphic Rendition (<c>ESC [ … m</c>) last set them. A value,
/// compared whole, so the cells of a line written with one pen are drawn as one run.
/// </summary>
public readonly record struct TerminalStyle(TerminalColor Foreground, TerminalColor Background, TerminalAttributes Attributes)
{
    /// <summary>The pen a terminal starts with and SGR 0 goes back to: the default colours, nothing else.</summary>
    public static TerminalStyle Default => default;

    public bool Has(TerminalAttributes attributes) => (Attributes & attributes) == attributes;

    /// <summary>This pen with <paramref name="attributes"/> set or cleared.</summary>
    public TerminalStyle With(TerminalAttributes attributes, bool on)
        => this with { Attributes = on ? Attributes | attributes : Attributes & ~attributes };

    /// <summary>What a cell erased with this pen keeps: its background only, as terminals erase (background colour erase).</summary>
    public TerminalStyle Erased => new(TerminalColor.Default, Background, TerminalAttributes.None);
}

/// <summary>One character cell of the screen: the character written there (<c>'\0'</c> for none) and the pen it was written with.</summary>
public readonly record struct TerminalCell(char Glyph, TerminalStyle Style)
{
    /// <summary>A cell nothing was ever written to.</summary>
    public static TerminalCell Empty => default;

    /// <summary>Whether the cell draws nothing at all: no character, and the page's own background.</summary>
    public bool IsBlank => Glyph is '\0' or ' ' && Style.Background.IsDefault && !Style.Has(TerminalAttributes.Inverse)
                           && (Style.Attributes & (TerminalAttributes.Underline | TerminalAttributes.Strikethrough | TerminalAttributes.Overline)) == 0;
}

/// <summary>A stretch of one <see cref="TerminalLine"/> written with one pen: from <see cref="Start"/>, <see cref="Length"/> characters.</summary>
public readonly record struct TerminalRun(int Start, int Length, TerminalStyle Style)
{
    public int End => Start + Length;
}
