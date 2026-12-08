using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Nexaflow.Terminal;

namespace Nexaflow.Visuals.Avalonia.Terminal;

/// <summary>
/// The brushes a terminal is drawn in, read from the theme: the page and its text, the selection and the cursor, and the colour of every
/// palette entry a program may ask for. The sixteen named entries follow the theme — the six hues are its categorical <c>Swatch.*</c> bank,
/// which every theme retunes to read on its own page; black and white are the darker and the lighter of its page and its text, so they keep
/// their meaning on a light theme as on a dark one; grey is its muted text; and the bright eight are the six hues and the two neutrals moved
/// towards the text's contrast. The 6×6×6 cube and the grey ramp (16–255), and a colour given as red, green and blue, are the program's own.
/// Read once for a theme; a palette entry or an RGB colour becomes its brush once and is kept.
/// </summary>
internal sealed class TerminalInks
{
    private static readonly string[] Hues = ["Swatch.Red", "Swatch.Green", "Swatch.Amber", "Swatch.Blue", "Swatch.Purple", "Swatch.Teal"];

    // How far a bright entry moves towards the text's contrast.
    private const double Brighten = 0.4;

    private readonly IImmutableBrush[] _palette = new IImmutableBrush[256];
    private readonly Dictionary<uint, IImmutableBrush> _rgb = [];

    private TerminalInks(Color text, Color page, Color muted, Color accent, Color[] hues)
    {
        Text = Solid(text);
        Page = Solid(page);
        Selection = Solid(Color.FromArgb(0x66, accent.R, accent.G, accent.B));
        Cursor = Solid(text);

        bool dark = Luminance(page) < Luminance(text);
        var black = dark ? page : text;
        var white = dark ? text : page;

        _palette[0] = Solid(Mix(black, white, 0.08));
        for (int at = 0; at < hues.Length; at++) _palette[at + 1] = Solid(hues[at]);
        _palette[7] = Solid(Mix(white, black, 0.15));
        _palette[8] = Solid(muted);
        for (int at = 0; at < hues.Length; at++) _palette[at + 9] = Solid(Mix(hues[at], text, Brighten));
        _palette[15] = Solid(white);

        // The 6×6×6 cube and the 24-step grey ramp, as xterm draws them.
        for (int index = 16; index < 232; index++)
        {
            int cube = index - 16;
            _palette[index] = Solid(Color.FromRgb(Level(cube / 36), Level(cube / 6 % 6), Level(cube % 6)));
        }
        for (int index = 232; index < 256; index++)
        {
            var grey = (byte)(8 + (10 * (index - 232)));
            _palette[index] = Solid(Color.FromRgb(grey, grey, grey));
        }

        static byte Level(int step) => (byte)(step == 0 ? 0 : 55 + (40 * step));
    }

    /// <summary>The terminal's own text colour.</summary>
    public IImmutableBrush Text { get; }

    /// <summary>The page behind it — what an inverted default background is drawn in.</summary>
    public IImmutableBrush Page { get; }

    /// <summary>What is picked out is washed with this.</summary>
    public IImmutableBrush Selection { get; }

    /// <summary>The cursor's block.</summary>
    public IImmutableBrush Cursor { get; }

    /// <summary>The theme's colours as <paramref name="from"/> finds them now, under <paramref name="variant"/>.</summary>
    public static TerminalInks Read(Control from, ThemeVariant variant)
    {
        var text = Find(from, variant, "TextBrush", Colors.Gainsboro);
        return new TerminalInks(text, Find(from, variant, "BgBrush", Colors.Black), Find(from, variant, "TextMutedBrush", Colors.Gray),
                                Find(from, variant, "AccentBrush", Colors.SteelBlue),
                                [.. Hues.Select(key => Find(from, variant, key, text))]);
    }

    /// <summary>The brush a run's characters are drawn in: its foreground, or — inverted — its background, the page's where that is the
    /// default; faint text halfway to the page.</summary>
    public IImmutableBrush Foreground(TerminalStyle style)
    {
        var brush = style.Has(TerminalAttributes.Inverse) ? Of(style.Background) ?? Page : Of(style.Foreground) ?? Text;
        return style.Has(TerminalAttributes.Faint) ? Faded(brush) : brush;
    }

    /// <summary>The brush behind a run: its background, or — inverted — its foreground, the text's where that is the default; null where
    /// it is the page's own.</summary>
    public IImmutableBrush? Background(TerminalStyle style)
        => style.Has(TerminalAttributes.Inverse) ? Of(style.Foreground) ?? Text : Of(style.Background);

    /// <summary>The brush <paramref name="color"/> names; null for the default, which the caller knows the meaning of.</summary>
    private IImmutableBrush? Of(TerminalColor color) => color.Kind switch
    {
        TerminalColorKind.Palette => _palette[color.Index],
        TerminalColorKind.Rgb     => Rgb(color),
        _                         => null,
    };

    private IImmutableBrush Rgb(TerminalColor color)
    {
        uint key = ((uint)color.Red << 16) | ((uint)color.Green << 8) | color.Blue;
        if (!_rgb.TryGetValue(key, out var brush))
        {
            // A program painting with thousands of colours does not keep them all.
            if (_rgb.Count >= 4096) _rgb.Clear();
            _rgb[key] = brush = Solid(Color.FromRgb(color.Red, color.Green, color.Blue));
        }
        return brush;
    }

    private IImmutableBrush Faded(IImmutableBrush brush)
        => brush is ISolidColorBrush solid && Page is ISolidColorBrush page ? Solid(Mix(solid.Color, page.Color, 0.45)) : brush;

    private static Color Find(Control from, ThemeVariant variant, string key, Color fallback)
        => from.TryFindResource(key, variant, out var found) ? found switch
        {
            ISolidColorBrush brush => brush.Color,
            Color color            => color,
            _                      => fallback,
        } : fallback;

    private static ImmutableSolidColorBrush Solid(Color color) => new(color);

    private static Color Mix(Color from, Color to, double share)
        => Color.FromArgb(from.A, Step(from.R, to.R, share), Step(from.G, to.G, share), Step(from.B, to.B, share));

    private static double Luminance(Color color) => (0.2126 * color.R) + (0.7152 * color.G) + (0.0722 * color.B);

    private static byte Step(byte from, byte to, double share) => (byte)Math.Round(from + ((to - from) * share));
}
