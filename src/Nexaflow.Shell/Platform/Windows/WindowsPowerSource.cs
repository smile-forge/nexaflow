using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// The machine's power as Windows reports it: on battery only when it has a battery and the charger is out. An unknown or
/// unreadable state counts as mains — a scene that quietly refuses to render is a worse failure than one that keeps running on a
/// desktop that misreports itself.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPowerSource : IPowerSource
{
    /// <summary>ACLineStatus value from <c>SYSTEM_POWER_STATUS</c> meaning the charger is out.</summary>
    private const byte AcOffline = 0;

    /// <summary>BatteryFlag bit meaning the machine has no system battery at all.</summary>
    private const byte NoSystemBattery = 128;

    private EventHandler? _changed;
    private bool _hooked;

    public bool OnBattery
    {
        get
        {
            if (!GetSystemPowerStatus(out var status)) return false;
            if ((status.BatteryFlag & NoSystemBattery) != 0) return false;
            return status.ACLineStatus == AcOffline;
        }
    }

    // Only a listener pays for the subscription, and it is never unhooked: SystemEvents holds a process-lifetime listener thread
    // either way, and subscribing again would churn it.
    public event EventHandler? Changed
    {
        add
        {
            _changed += value;
            if (_hooked) return;
            SystemEvents.PowerModeChanged += (_, _) => _changed?.Invoke(this, EventArgs.Empty);
            _hooked = true;
        }
        remove => _changed -= value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int  BatteryLifeTime;
        public int  BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
