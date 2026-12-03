using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// A control's hold on an icon the shell worker draws: the picture in hand, the ticket for a better one, whether it has to ask
/// again, and the scaling the picture is drawn for. The control asks while it is drawn, so one that is never drawn never asks;
/// out of the tree it stops waiting, and back in it is drawn — and asks — again. Moved to a screen of another scaling, or
/// back in under one other than it asked at, it forgets what it asked for and asks at the new one.
/// </summary>
public sealed class ShellIconRequest
{
    private readonly Control _owner;
    private IDisposable? _pending;
    private TopLevel? _root;
    private double _askedAt;

    public ShellIconRequest(Control owner)
    {
        _owner = owner;
        owner.AttachedToVisualTree   += (_, _) => Attach(TopLevel.GetTopLevel(owner));
        owner.DetachedFromVisualTree += (_, _) => Detach();
    }

    /// <summary>The icon in hand, or null while there is none.</summary>
    public IImage? Icon { get; private set; }

    /// <summary>True until the control asks, and again once it has forgotten what it asked for.</summary>
    public bool IsStale { get; private set; } = true;

    /// <summary>The device pixels to a unit where the control is shown: what a picture asked for now is drawn at.</summary>
    public double Scaling => _root?.RenderScaling ?? 1.0;

    /// <summary>
    /// Asks through <paramref name="request"/>, which is handed the callback a better icon arrives on, and takes what it
    /// answers at once; the arrival redraws the control. A null request asks for nothing, leaving no icon in hand.
    /// </summary>
    public void Ask(Func<Action<ShellIconPixels>, ShellIconLookup>? request)
    {
        IsStale  = false;
        Icon     = null;
        _askedAt = Scaling;
        if (request is null) return;

        var lookup = request(Arrived);
        Icon     = lookup.Icon is { } known ? ShellIconBitmaps.Of(known) : null;
        _pending = lookup.Pending;
    }

    /// <summary>Stops waiting for the icon asked for, and asks afresh on the next drawing.</summary>
    public void Forget()
    {
        _pending?.Dispose();
        _pending = null;
        IsStale  = true;
    }

    private void Arrived(ShellIconPixels icon)
    {
        _pending = null;
        Icon     = ShellIconBitmaps.Of(icon);
        _owner.InvalidateVisual();
    }

    private void Attach(TopLevel? root)
    {
        _root = root;
        if (root is not null) root.ScalingChanged += Rescaled;

        if (!IsStale && _askedAt != Scaling) Forget();
        if (IsStale) _owner.InvalidateVisual();
    }

    private void Detach()
    {
        if (_root is not null) _root.ScalingChanged -= Rescaled;
        _root = null;
        if (_pending is not null) Forget();
    }

    private void Rescaled(object? sender, EventArgs e)
    {
        Forget();
        _owner.InvalidateVisual();
    }
}
