
using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Session;

public enum ThemeOption { Dark, Light, Flowers, Sunny, Ocean, Nature, Sandstone, Gothic, Arctic, Desert }

/// <summary>
/// Shell-level configuration. Registered manually in App.xaml.cs since it is not
/// part of any feature assembly scanned by FeatureManager.
/// </summary>

[Nexaflow.Features.Common.MandatorySetup]   // shown in the setup wizard (theme/language/start-with-windows)
public sealed class ShellConfig : IFeatureConfig
{
    public string ConfigName   => "shell";
    public string FriendlyName => Str.Get("Shell.Config.Shell");

    [ConfigDisplayName("Shell.Config.Shell.Theme")]
    public ThemeOption Theme { get; set; } = ThemeOption.Dark;

    /// <summary>
    /// The UI language, as the culture code of an installed language pack (<c>Languages\Nexaflow.Language.&lt;code&gt;.dll</c>):
    /// "en", "fr", "pt-BR". A code with no pack runs in English — as does the "English" an earlier build stored here,
    /// back when this was an enum. Applied like the theme: saving a change restarts the window.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.Language")]
    public string Language { get; set; } = "en";

    /// <summary>The point size text content is read at until the person chooses another: the size the visuals start at.</summary>
    public const double DefaultTextFontSize = 13.0;

    /// <summary>
    /// Point size text content is read at across the shell's text surfaces — the text/code editor, the
    /// markdown document, the hex grid. A viewer's own zoom multiplies this rather than replacing it, so
    /// changing it moves them all together and each keeps its own proportions (markdown's heading ladder,
    /// the hex grid's column metrics). Applies live, no restart.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.TextFontSize")]
    public double TextFontSize { get; set; } = DefaultTextFontSize;

    /// <summary>
    /// Whether the rows of the file lists and their folder trees sit close together, as they were drawn; off, each row is a tenth
    /// taller. Applies live, no restart.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.CompactView")]
    public bool CompactView { get; set; } = true;

    /// <summary>
    /// When true, Nexaflow registers itself to launch at login with <c>--prestart</c> as a windowless
    /// daemon so windows open instantly. Synced to the HKCU Run key on save; takes effect next login.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.PrestartAtLogin")]
    public bool PrestartAtLogin { get; set; }

    /// <summary>
    /// While the resident app (<see cref="PrestartAtLogin"/>) has no window open, keeps the next one built and drawn out of
    /// sight (<see cref="StandbyWindow"/>) so a click shows it at once, for the memory a window holds meanwhile. On by default.
    /// Read each time a standby would be built, so a change applies from the next time the last window closes.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.KeepWindowReady")]
    public bool KeepWindowReady { get; set; } = true;

    /// <summary>
    /// How many minutes a workspace stays dormant once its last window has gone — switched away from, or closed — before it ends:
    /// meanwhile its providers are back in the pool, but coming back to it is instant, its tabs as they were. Zero ends it at once.
    /// Read each time a workspace turns dormant, so a change applies from the next.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.DormantWorkspaceMinutes")]
    public int DormantWorkspaceMinutes { get; set; } = 5;


    /// <summary>
    /// When true, a theme's animated backdrop (the <c>Scene.{Region}</c> layer a <c>ThemedRegion</c>
    /// renders behind the shell) is not rendered while the machine is running on battery. Applies
    /// live - unplugging drops the scene, plugging back in restores it - and is a no-op on a machine
    /// with no battery. Themes that ship no scene (Dark/Light) are unaffected either way.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.DisableAnimationsOnBattery")]
    public bool DisableAnimationsOnBattery { get; set; } = true;

    /// <summary>
    /// Enhanced AI protection: while it is on, nothing meant for adults only is offered — not an image style made for it,
    /// to a person or to the assistant — and the assistant is kept from adult and sensitive content. On by default.
    /// App-wide, read where a choice is offered, so a change applies the next time one is made.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.EnhancedAiProtection")]
    public bool EnhancedAiProtection { get; set; } = true;

    /// <summary>
    /// Safety logging: while it is on, each session's startup and shutdown, and every load or activation failure the shell
    /// meets, are written to a file of their own under <c>%LOCALAPPDATA%\Smile\nexaflow\logs</c> (<c>SessionLogProvider</c>), and
    /// the AI host keeps its log beside them. Off by default. Applies live; the AI host follows the next time it starts.
    /// </summary>
    [ConfigDisplayName("Shell.Config.Shell.SafetyLogging")]
    public bool SafetyLogging { get; set; }

    /// <summary>
    /// Assembly version of the last run that reached the main window. Compared to the current version
    /// to decide whether to show the "What's New" wizard step after an update. Not user-editable
    /// (ShellConfig renders via <c>ShellConfigControl</c>, so this property never appears in the grid);
    /// written by App on launch. Null until the first run completes.
    /// </summary>
    public string? LastRunVersion { get; set; }
}
