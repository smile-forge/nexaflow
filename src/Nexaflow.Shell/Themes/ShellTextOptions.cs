using Avalonia;
using Avalonia.Media;
using Nexaflow.Shell.Lifetime;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Shell.Themes;

/// <summary>
/// How the shell sets text, applied to each of its windows as it is built, before its first frame: smoothed as the user has the
/// system smooth text — subpixel (ClearType) or grayscale, which WPF follows in every window — with every baseline on a whole
/// pixel. Avalonia keeps these as render options a window hands down to everything it draws, not as properties a style can set.
/// </summary>
internal static class ShellTextOptions
{
    public static void ApplyTo(Visual window)
    {
        var subpixel = ShellLifetime.Running?.Platform.FontSmoothing.IsSubpixel == true;
        var letters = AvaloniaPainter.ScreenLetters(subpixel ? TextRenderingMode.SubpixelAntialias : TextRenderingMode.Antialias);
        TextOptions.SetTextRenderingMode(window, letters.TextRenderingMode);
        TextOptions.SetBaselinePixelAlignment(window, letters.BaselinePixelAlignment);
    }
}
