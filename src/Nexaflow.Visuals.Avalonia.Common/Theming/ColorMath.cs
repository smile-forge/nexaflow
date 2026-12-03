using Avalonia.Media;

namespace Nexaflow.Visuals.Avalonia.Common.Theming;

/// <summary>WCAG contrast between two colours, for warning when a label would be hard to read on its background.</summary>
public static class ColorContrast
{
    /// <summary>The ratio from 1 (identical) to 21 (black on white). Alpha is ignored — both are taken as opaque.</summary>
    public static double Ratio(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Below this, large text (a ribbon label, an icon) stops being comfortably readable.</summary>
    public const double MinimumForLargeText = 3.0;

    private static double Luminance(Color c)
        => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);

    private static double Channel(byte value)
    {
        var s = value / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }
}

/// <summary>
/// A colour as the app writes it down: <c>#AARRGGBB</c>, upper-case — the form a saved setting holds, whichever toolkit wrote
/// it, so a colour saved by the WPF shell reads back here and the other way about.
/// </summary>
public static class ColorHex
{
    public static string Format(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}
