namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// A value that is a function of where its clock is in the cycle: the seconds since the current repeat began. It is the
/// animation for motion that answers to something larger than one element — a scene whose elements all follow one shared
/// model (a wind, a tide) evaluates that model per frame through this, instead of baking it into a keyframe list per
/// element that has to agree with every other element's list. <see cref="AnimatedScene"/> runs it, forever.
/// <para>
/// The curve must be a pure function of time. It is evaluated on the UI thread every frame the scene draws, so it should cost
/// about what a keyframe lookup costs.
/// </para>
/// </summary>
public sealed class CurveAnimation
{
    private readonly Func<double, double> _curve;

    /// <summary>An animation that follows <paramref name="curve"/> round a cycle of <paramref name="cycle"/>, forever.</summary>
    public CurveAnimation(Func<double, double> curve, TimeSpan cycle)
    {
        _curve = curve;
        Cycle  = cycle;
    }

    /// <summary>How long one repeat lasts.</summary>
    public TimeSpan Cycle { get; }

    /// <summary>
    /// A forever, auto-reversing oscillation from <paramref name="from"/> to <paramref name="to"/> and back, eased in and out
    /// along a sine: <paramref name="each"/> each way, so a cycle is twice that.
    /// </summary>
    public static CurveAnimation Oscillation(double from, double to, TimeSpan each)
    {
        var half = each.TotalSeconds;
        return new CurveAnimation(seconds =>
        {
            var along = half > 0 ? (seconds <= half ? seconds / half : 2 - seconds / half) : 0;
            return from + (to - from) * (1 - Math.Cos(Math.PI * along)) / 2;
        }, each * 2);
    }

    /// <summary>The value <paramref name="time"/> into the animation's run: the curve at the seconds into its current repeat.</summary>
    public double ValueAt(TimeSpan time)
    {
        var cycle = Cycle.TotalSeconds;
        var into  = cycle > 0 ? time.TotalSeconds % cycle : 0;
        return _curve(into < 0 ? into + cycle : into);
    }
}
