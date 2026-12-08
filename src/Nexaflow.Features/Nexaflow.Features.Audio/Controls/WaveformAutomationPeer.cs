using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace Nexaflow.Features.Audio.Controls;

/// <summary>
/// The waveform as UI Automation sees it: the track's seek bar, a slider from 0 (its start) to 1 (its end) whose value is the
/// playhead. Setting the value seeks there, as a press on the strip does, so a screen reader or an automation client can move the
/// playhead without a pointer.
/// </summary>
internal sealed class WaveformAutomationPeer(WaveformControl owner) : ControlAutomationPeer(owner), IRangeValueProvider
{
    private WaveformControl Waveform => (WaveformControl)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    public bool IsReadOnly => false;

    public double Minimum => 0;

    public double Maximum => 1;

    public double Value => Waveform.Progress;

    public double SmallChange => 0.01;

    public double LargeChange => 0.1;

    public void SetValue(double value) => Waveform.RequestSeek(value);
}
