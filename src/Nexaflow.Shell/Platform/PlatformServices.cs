using Avalonia.Controls;

using Nexaflow.Shell.Platform.Windows;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Input;
using Nexaflow.Visuals.Avalonia.Text.Printing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Shell.Platform;

/// <summary>
/// What the shell asks of the operating system that Avalonia does not answer: the monitors by their stable ids and where the
/// pointer is, whether the machine runs on battery, when the clipboard changes, the taskbar's jump list, handing the foreground
/// to the instance a launch is forwarded to, a window's placement as the user meant it, hiding a built window from sight, and how
/// long the user has been away from the machine, how the user has text smoothed, how they have input and motion set, sampling the screen,
/// its printers, the pictures only it reads, and answering screen readers.
/// One per process, picked by <see cref="ForThisMachine"/>; nothing outside <c>Platform/</c> knows which operating system answers.
/// </summary>
/// <param name="Placement">Makes the placement tracking of one window, installed before it is first shown.</param>
/// <param name="Cloak">Makes the means of hiding one window from sight while it is laid out and drawn.</param>
/// <param name="UserIdle">How long since the user last touched the machine — an idle text box stops its caret blinking.</param>
/// <param name="FontSmoothing">Subpixel or grayscale text, which every window the shell builds follows.</param>
/// <param name="Input">The wheel's lines, whether windows animate, and the buttons held, which every control reads.</param>
/// <param name="ScreenSampling">Sampling a pixel off the screen for the colour picker's eyedropper; null where the system offers none.</param>
/// <param name="PrintSpooler">The printers a print is offered and where its job goes; null where the system prints nowhere.</param>
/// <param name="Pictures">The picture formats and metafiles the text surface draws that Avalonia does not read; null where the system reads none.</param>
/// <param name="Accessibility">Screen readers answered by Nexaflow's own bridge; null where Avalonia's own answers them.</param>
public sealed record PlatformServices(
    IMonitors Monitors,
    IPowerSource Power,
    Func<IClipboardWatch> ClipboardWatch,
    IJumpList JumpList,
    IForegroundHandoff Foreground,
    Func<Window, IWindowPlacement> Placement,
    Func<Window, IWindowCloak> Cloak,
    IUserIdleClock UserIdle,
    IFontSmoothing FontSmoothing,
    IPointerPassThrough PointerPassThrough,
    ISystemInput Input,
    IScreenSampling? ScreenSampling,
    IPrintSpooler? PrintSpooler,
    ISystemPictures? Pictures,
    IAccessibilityBridge? Accessibility)
{
    /// <summary>The implementations for the operating system this process runs on.</summary>
    public static PlatformServices ForThisMachine()
        => OperatingSystem.IsWindows()
            ? WindowsPlatform.Create()
            : throw new PlatformNotSupportedException(
                $"Nexaflow.Shell has platform services for Windows only; {Environment.OSVersion} needs its own under Platform/.");
}
