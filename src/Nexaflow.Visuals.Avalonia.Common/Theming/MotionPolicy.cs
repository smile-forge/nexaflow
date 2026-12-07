using System.Runtime.InteropServices;

namespace Nexaflow.Visuals.Avalonia.Common.Theming;

/// <summary>
/// Whether controls move to show what changed — a selection's wash fading in, a sort's chevron turning, columns sliding aside
/// for one being dragged. Windows' own "Show animations in Windows" setting decides it until something sets it, so a reader
/// who has turned animation off sees none here either; a test, or the shell, may set it outright. A plain switch with a
/// <see cref="Changed"/> event, as <see cref="BackgroundAnimationPolicy"/> is for scenes: controls follow it live.
/// </summary>
public static class MotionPolicy
{
    private static bool? _enabled;

    /// <summary>Raised when <see cref="Enabled"/> changes.</summary>
    public static event EventHandler? Changed;

    /// <summary>Whether controls animate their changes.</summary>
    public static bool Enabled
    {
        get => _enabled ??= ReadWindows();
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>
    /// How long a small change takes to show: long enough to be seen as a movement, short enough never to stand between a
    /// reader and what they asked for.
    /// </summary>
    public static TimeSpan Brief { get; } = TimeSpan.FromMilliseconds(120);

    private const uint SpiGetClientAreaAnimation = 0x1042;

    private static bool ReadWindows()
    {
        try
        {
            return !OperatingSystem.IsWindows() || !SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var on, 0) || on;
        }
        catch (DllNotFoundException)
        {
            return true;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, [MarshalAs(UnmanagedType.Bool)] out bool value, uint winIni);
}
