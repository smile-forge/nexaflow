namespace Nexaflow.Shell.Platform;

/// <summary>
/// How the user has the system smooth text: subpixel (ClearType on Windows) or grayscale. WPF follows it in every window, so the
/// shell's text follows it too and reads like the system's other windows.
/// </summary>
public interface IFontSmoothing
{
    /// <summary>True when text is smoothed per subpixel; read as each window is built, so a change shows in the next one.</summary>
    bool IsSubpixel { get; }
}
