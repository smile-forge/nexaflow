using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Shell.Themes.Scenes;

/// <summary>
/// The motions the theme scenes are made of, as the curves <see cref="AnimatedScene"/> runs: a ramp that starts again, a swing
/// there and back, a keyframed cycle — each forever, each a pure function of time into its cycle. And the small conveniences the
/// scenes share: a relative point, the easings.
/// </summary>
internal static class SceneMotion
{
    /// <summary>From <paramref name="from"/> to <paramref name="to"/> over <paramref name="seconds"/>, then from the start again.</summary>
    public static CurveAnimation Ramp(double from, double to, double seconds, Func<double, double>? ease = null)
    {
        var shape = ease ?? Linear;
        return new CurveAnimation(t => from + (to - from) * shape(t / seconds), TimeSpan.FromSeconds(seconds));
    }

    /// <summary>From <paramref name="from"/> to <paramref name="to"/> over <paramref name="seconds"/> and back the same way, forever.</summary>
    public static CurveAnimation Swing(double from, double to, double seconds, Func<double, double>? ease = null)
    {
        var shape = ease ?? Linear;
        return new CurveAnimation(t =>
        {
            var along = t <= seconds ? t / seconds : 2 - t / seconds;
            return from + (to - from) * shape(along);
        }, TimeSpan.FromSeconds(seconds * 2));
    }

    /// <summary>A cycle of <paramref name="seconds"/> through <paramref name="keys"/> — each at a fraction of the cycle — straight from
    /// one to the next; the keys are in order, the first at 0.</summary>
    public static CurveAnimation Keys(double seconds, params (double At, double Value)[] keys)
        => new(t => Between(keys, t / seconds), TimeSpan.FromSeconds(seconds));

    /// <summary>A cycle through <paramref name="keys"/>, each at a time in seconds, straight from one to the next; the cycle is as long
    /// as the last key's time.</summary>
    public static CurveAnimation KeysAt(params (double Seconds, double Value)[] keys)
    {
        var cycle = keys[^1].Seconds;
        var fractions = keys.Select(k => (k.Seconds / cycle, k.Value)).ToArray();
        return new CurveAnimation(t => Between(fractions, t / cycle), TimeSpan.FromSeconds(cycle));
    }

    private static double Between((double At, double Value)[] keys, double at)
    {
        if (at <= keys[0].At) return keys[0].Value;
        for (var i = 1; i < keys.Length; i++)
        {
            if (at > keys[i].At) continue;
            var (a, b) = (keys[i - 1], keys[i]);
            var span = b.At - a.At;
            return span <= 0 ? b.Value : a.Value + (b.Value - a.Value) * (at - a.At) / span;
        }
        return keys[^1].Value;
    }

    public static double Linear(double t) => t;

    /// <summary>Eased in and out along a sine.</summary>
    public static double SineInOut(double t) => (1 - Math.Cos(Math.PI * t)) / 2;

    /// <summary>Eased out along a sine: quick, then settling.</summary>
    public static double SineOut(double t) => Math.Sin(Math.PI * t / 2);

    /// <summary>Eased in along a sine: settling, then quick.</summary>
    public static double SineIn(double t) => 1 - Math.Cos(Math.PI * t / 2);

    /// <summary>A point as a fraction of the box it is in — how the scenes place a gradient's centre and origin.</summary>
    public static RelativePoint Rel(double x, double y) => new(x, y, RelativeUnit.Relative);

    /// <summary>A gradient's radius as a fraction of the box it fills.</summary>
    public static RelativeScalar Radius(double fraction) => new(fraction, RelativeUnit.Relative);

    /// <summary><paramref name="transform"/> applied about the point (<paramref name="cx"/>, <paramref name="cy"/>) of the element it moves
    /// — for a scale or a skew, which Avalonia applies about the element's origin only.</summary>
    public static Transform About(Transform transform, double cx, double cy)
        => new TransformGroup { Children = { new TranslateTransform(-cx, -cy), transform, new TranslateTransform(cx, cy) } };

    /// <summary>A solid colour as an immutable brush the renderer can share.</summary>
    public static IImmutableBrush Solid(Color color) => new ImmutableSolidColorBrush(color);
}
