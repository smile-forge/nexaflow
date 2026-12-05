using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// A column whose children stand one under another at their own height — except those marked <see cref="SharesHeightProperty"/>,
/// which share the height left over: each is given no more than its content wants, and what one does not want goes to the others,
/// so two open sections split the room only where both need it and a short one leaves no gap. A shared child given less than it
/// wants shows the rest by scrolling within itself. With no height to share (inside something that scrolls), every child stands at
/// its own height.
/// </summary>
public sealed class SharingStack : Panel
{
    /// <summary>Whether a child shares the height left over, rather than standing at its own.</summary>
    public static readonly AttachedProperty<bool> SharesHeightProperty =
        AvaloniaProperty.RegisterAttached<SharingStack, Control, bool>("SharesHeight");

    public static bool GetSharesHeight(Control child) => child.GetValue(SharesHeightProperty);

    public static void SetSharesHeight(Control child, bool shares) => child.SetValue(SharesHeightProperty, shares);

    static SharingStack() => AffectsParentMeasure<SharingStack>(SharesHeightProperty);

    /// <summary>The height each sharing child was given at the last measure, which places it.</summary>
    private readonly Dictionary<Control, double> _given = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        _given.Clear();
        var width    = 0.0;
        var standing = 0.0;
        var sharing  = new List<Control>();
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            if (!child.IsVisible) continue;
            width = Math.Max(width, child.DesiredSize.Width);
            if (GetSharesHeight(child)) sharing.Add(child);
            else standing += child.DesiredSize.Height;
        }

        if (double.IsPositiveInfinity(availableSize.Height))
            return new Size(width, standing + sharing.Sum(child => child.DesiredSize.Height));

        // The least wanting are given all they want, each in turn while it wants no more than an even share of what is left; the
        // rest split what remains evenly. What each is given is kept: a child sized outright reports its own size whatever it is
        // offered, so it is placed by its share, not by what it says.
        var room    = Math.Max(0, availableSize.Height - standing);
        var waiting = sharing.OrderBy(child => child.DesiredSize.Height).ToList();
        while (waiting.Count > 0)
        {
            var share = room / waiting.Count;
            var least = waiting[0];
            if (least.DesiredSize.Height <= share)
            {
                _given[least] = least.DesiredSize.Height;
                room -= least.DesiredSize.Height;
                waiting.RemoveAt(0);
                continue;
            }
            foreach (var child in waiting)
            {
                child.Measure(new Size(availableSize.Width, share));
                _given[child] = share;
            }
            break;
        }
        return new Size(width, standing + _given.Values.Sum());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var y = 0.0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            var height = _given.TryGetValue(child, out var given) ? given : child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, finalSize.Width, height));
            y += height;
        }
        return finalSize;
    }
}
