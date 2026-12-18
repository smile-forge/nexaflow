using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Shell.Themes;

/// <summary>
/// The shell settings that decide how windows look, applied together — at start-up before the first window is built, and live
/// from Options: the theme; whether the theme's backdrop animates on battery; and the text size every text surface lays out at.
/// One per process, made by the app and handed to every window.
/// </summary>
public sealed class ShellAppearance(ThemeManager themes, BatteryAnimationGuard battery) : IThemeHost
{
    /// <summary>The themes, and which is on screen.</summary>
    public ThemeManager Themes { get; } = themes;

    public void Apply(ShellConfig shell)
    {
        Themes.Apply(shell.Theme);
        battery.SetDisableOnBattery(shell.DisableAnimationsOnBattery);
        TextTypography.BaseFontSize = shell.TextFontSize;
        RowDensity.IsCompact        = shell.CompactView;
    }

    /// <summary>The features' theme dictionaries, merged below every theme as each feature activates.</summary>
    public void ApplyContributions(IReadOnlyList<Uri> contributions) => Themes.ApplyContributions(contributions);
}
