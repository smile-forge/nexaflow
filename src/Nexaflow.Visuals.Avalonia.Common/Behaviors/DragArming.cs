using System.Runtime.InteropServices;
using Avalonia;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A press that may become a drag: where it landed, and whether it is still live.
/// <para>
/// It exists because "still live" is the part that kept going wrong. Arming was a bare bool set on the press and cleared
/// only when a drag actually fired, so it outlived the gesture that set it — and a press whose release the control never
/// saw left it armed indefinitely, pointing at a position the pointer had long since left. A menu holding the pointer
/// swallows exactly that release, so dismissing a menu re-armed nothing but woke what was already armed: the next move was
/// instantly "far enough" from a stale origin, a drag began that nobody started, and it landed wherever the button came up.
/// </para>
/// <para>
/// So the rule is stated once, here: arming does not survive the button coming back up, whether or not the release was seen.
/// <see cref="ObserveButton"/> is what makes an unseen release harmless, because a move reporting the button up says the same
/// thing the release would have.
/// </para>
/// </summary>
public sealed class DragArming
{
    private Point _origin;

    /// <summary>True while a press could still turn into a drag.</summary>
    public bool IsArmed { get; private set; }

    /// <summary>Notes a press at <paramref name="at"/>, in whatever coordinates the caller compares in.</summary>
    public void Arm(Point at)
    {
        _origin = at;
        IsArmed = true;
    }

    public void Disarm() => IsArmed = false;

    /// <summary>Takes the button's word for it: anything but held disarms — the guard a release consumed elsewhere cannot get past.</summary>
    public void ObserveButton(bool held)
    {
        if (!held) IsArmed = false;
    }

    /// <summary>
    /// True exactly once: when the pointer has travelled far enough from the press for Windows to call it a drag. Disarms
    /// as it says so, so one press cannot start two drags.
    /// </summary>
    public bool ShouldStart(Point now)
    {
        if (!IsArmed || !DragThreshold.Exceeded(_origin, now)) return false;
        IsArmed = false;
        return true;
    }
}

/// <summary>How far a pressed pointer travels before Windows calls it a drag rather than a click — the system's own
/// setting, so a press here starts a drag exactly where it would in Explorer.</summary>
public static class DragThreshold
{
    private const int DragWidth = 68, DragHeight = 69;   // SM_CXDRAG, SM_CYDRAG

    private static readonly Lazy<Size> Box = new(() =>
    {
        int width = GetSystemMetrics(DragWidth), height = GetSystemMetrics(DragHeight);
        return new Size(width > 0 ? width : 4, height > 0 ? height : 4);
    });

    /// <summary>True once <paramref name="now"/> has left the box around <paramref name="pressed"/>.</summary>
    public static bool Exceeded(Point pressed, Point now)
        => Math.Abs(now.X - pressed.X) >= Box.Value.Width || Math.Abs(now.Y - pressed.Y) >= Box.Value.Height;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
