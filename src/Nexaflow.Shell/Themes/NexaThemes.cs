using Avalonia.Styling;

namespace Nexaflow.Shell.Themes;

/// <summary>
/// Each of the shell's themes as an Avalonia theme variant: its own key into the application's theme dictionaries, inheriting the
/// light or dark base its palette is drawn on, so the base controls (Fluent's) follow it.
/// </summary>
public static class NexaThemes
{
    public static readonly ThemeVariant Dark      = ThemeVariant.Dark;
    public static readonly ThemeVariant Light     = ThemeVariant.Light;
    public static readonly ThemeVariant Ocean     = new(nameof(ThemeOption.Ocean),     ThemeVariant.Dark);
    public static readonly ThemeVariant Sunny     = new(nameof(ThemeOption.Sunny),     ThemeVariant.Light);
    public static readonly ThemeVariant Arctic    = new(nameof(ThemeOption.Arctic),    ThemeVariant.Dark);
    public static readonly ThemeVariant Desert    = new(nameof(ThemeOption.Desert),    ThemeVariant.Light);
    public static readonly ThemeVariant Gothic    = new(nameof(ThemeOption.Gothic),    ThemeVariant.Dark);
    public static readonly ThemeVariant Nature    = new(nameof(ThemeOption.Nature),    ThemeVariant.Dark);
    public static readonly ThemeVariant Flowers   = new(nameof(ThemeOption.Flowers),   ThemeVariant.Light);
    public static readonly ThemeVariant Sandstone = new(nameof(ThemeOption.Sandstone), ThemeVariant.Light);

    /// <summary>The variant <paramref name="theme"/> is shown as.</summary>
    public static ThemeVariant VariantOf(ThemeOption theme) => theme switch
    {
        ThemeOption.Light     => Light,
        ThemeOption.Ocean     => Ocean,
        ThemeOption.Sunny     => Sunny,
        ThemeOption.Arctic    => Arctic,
        ThemeOption.Desert    => Desert,
        ThemeOption.Gothic    => Gothic,
        ThemeOption.Nature    => Nature,
        ThemeOption.Flowers   => Flowers,
        ThemeOption.Sandstone => Sandstone,
        _                     => Dark,
    };
}
