using Nexaflow.Session;
using Nexaflow.Shell.Platform;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// The shell half of "disable background animations when on battery": the setting and the machine's power state are combined here
/// and pushed onto <see cref="BackgroundAnimationPolicy"/>, which is what a <c>ThemedRegion</c> consults — live, so unplugging stops
/// the scene and plugging back in brings it back. The power source is the shell's seam, so the battery is the test's to pull.
/// </summary>
[TestClass]
[DoNotParallelize]   // the policy it drives is process-wide
[CoversNode("theme-scene-battery-policy")]
public class BatteryAnimationGuardTests
{
    private sealed class Power : IPowerSource
    {
        private bool _onBattery;

        public bool OnBattery
        {
            get => _onBattery;
            set { _onBattery = value; Changed?.Invoke(this, EventArgs.Empty); }
        }

        public event EventHandler? Changed;
    }

    [TestCleanup]
    public void Cleanup() => BackgroundAnimationPolicy.ScenesEnabled = true;

    [TestMethod]
    public void WithTheSettingOff_ScenesRunOnBattery()
    {
        var power = new Power { OnBattery = true };
        new BatteryAnimationGuard(power).SetDisableOnBattery(false);

        Assert.IsTrue(BackgroundAnimationPolicy.ScenesEnabled, "with the setting off the power state is irrelevant");
    }

    [TestMethod]
    public void WithTheSettingOn_ScenesFollowThePower_AsItChanges()
    {
        var power = new Power();
        var guard = new BatteryAnimationGuard(power);
        guard.SetDisableOnBattery(true);
        Assert.IsTrue(BackgroundAnimationPolicy.ScenesEnabled, "on mains the setting changes nothing");

        power.OnBattery = true;
        Assert.IsFalse(BackgroundAnimationPolicy.ScenesEnabled, "unplugged, the scene stops");

        power.OnBattery = false;
        Assert.IsTrue(BackgroundAnimationPolicy.ScenesEnabled, "plugged back in, it comes back");
    }

    [TestMethod]
    public void TurningTheSettingOff_OnBattery_BringsTheScenesBack()
    {
        var power = new Power { OnBattery = true };
        var guard = new BatteryAnimationGuard(power);
        guard.SetDisableOnBattery(true);
        Assert.IsFalse(BackgroundAnimationPolicy.ScenesEnabled);

        guard.SetDisableOnBattery(false);
        Assert.IsTrue(BackgroundAnimationPolicy.ScenesEnabled);

        power.OnBattery = true;
        Assert.IsTrue(BackgroundAnimationPolicy.ScenesEnabled, "with the setting off a power change suppresses nothing");
    }

    [TestMethod]
    public void TheSetting_SavesBatteryOutOfTheBox()
        => Assert.IsTrue(new ShellConfig().DisableAnimationsOnBattery, "a laptop should save power out of the box; on a desktop it is a no-op");
}
