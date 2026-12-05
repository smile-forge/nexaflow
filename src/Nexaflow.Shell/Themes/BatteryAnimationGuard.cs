using Nexaflow.Shell.Platform;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Shell.Themes;

/// <summary>
/// Bridges the shell's "disable background animations when on battery" setting and the machine's power state onto
/// <see cref="BackgroundAnimationPolicy"/>, which is what a <c>ThemedRegion</c> consults before realising a theme's animated
/// backdrop.
/// <para>
/// The two reasons live here rather than in the policy so the policy stays a plain switch: the shell owns what the machine says
/// (<see cref="IPowerSource"/>), and a test can flip scenes off without a battery. Both inputs are re-evaluated together, so a
/// setting change and a charger being unplugged take the same path, live — unplugging stops the scene and plugging back in
/// rebuilds it. A machine with no battery never runs on one, so this is a no-op on a desktop whatever the setting says.
/// </para>
/// </summary>
public sealed class BatteryAnimationGuard(IPowerSource power)
{
    private bool _disableOnBattery;
    private bool _hooked;

    /// <summary>Applies the setting, and from the first time it is on, follows the machine's power state.</summary>
    public void SetDisableOnBattery(bool disableOnBattery)
    {
        _disableOnBattery = disableOnBattery;
        if (_disableOnBattery && !_hooked)
        {
            power.Changed += (_, _) => Reevaluate();
            _hooked = true;
        }
        Reevaluate();
    }

    private void Reevaluate() => BackgroundAnimationPolicy.ScenesEnabled = !(_disableOnBattery && power.OnBattery);
}
