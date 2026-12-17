using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Interaction;
using HeldKeys = Avalonia.Input.KeyModifiers;
using KeyModifiers = Nexaflow.Interaction.KeyModifiers;
using Nexaflow.Visuals.Avalonia.Common.Input;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// Every drag over a window, passed to the <see cref="IDropTarget"/> it is over. One per window, and the only code
/// that answers the platform for one.
/// <para>
/// <b>The innermost surface wins, whether it is a target or a control's own handling.</b> Where the drag's route starts —
/// before any control on it hears the drag — a target is asked only where no control with drop handling of its own (one
/// that allows drops itself: a list that reorders) is nearer the pointer. Back at the root, a drop such a control took
/// stands; one it refused or ignored is put to every target around it. Avalonia raises drags only as they bubble, so the
/// start of the route stands where WPF's preview did.
/// </para>
/// <para>
/// What is told to the source is decided here too. Left alone, Avalonia answers a hover nobody handled, and a drop nobody
/// set an effect on, with everything the source allowed — Move among it, which is leave for the source to delete what was
/// dragged. So a drag from elsewhere that nothing takes is refused, and one taken says the one thing that was done.
/// </para>
/// </summary>
public sealed class DropRouter
{
    private readonly record struct Found(IDropTarget Target, DropRequest Request, DropOffer Offer, DropEffect Effect);

    /// <summary>The router of the tree an element is in: set on the root, inherited by everything it shows, popups included.</summary>
    private static readonly AttachedProperty<DropRouter?> RouterProperty =
        AvaloniaProperty.RegisterAttached<DropRouter, AvaloniaObject, DropRouter?>("Router", inherits: true);

    static DropRouter()
    {
        DragDrop.DragEnterEvent.AddClassHandler<Interactive>((at, e) => RouterAtStart(at, e)?.OnStartHover(e));
        DragDrop.DragOverEvent.AddClassHandler<Interactive>((at, e) => RouterAtStart(at, e)?.OnStartHover(e));
        DragDrop.DropEvent.AddClassHandler<Interactive>((at, e) => RouterAtStart(at, e)?.OnStartDrop(e));
    }

    /// <summary>The router <paramref name="at"/> is in, when the drag's route starts there — before anything on it is told.</summary>
    private static DropRouter? RouterAtStart(Interactive at, DragEventArgs e)
        => ReferenceEquals(at, e.Source) ? at.GetValue(RouterProperty) : null;

    private readonly Control _root;
    private readonly Func<StyledElement, IDropTarget?>? _targetOf;
    private readonly Action<Exception> _failed;
    private readonly Func<bool> _rightButtonHeld;
    private readonly DropHint _hint;

    private DataTransferPayload? _payload;
    private IDropTarget? _hovered, _faulted;
    private DragEventArgs? _decided;
    private DragDropEffects _allowed;
    private bool _rightButton;
    private long _moves;

    private DropRouter(Control root, Action<Exception> failed, Func<StyledElement, IDropTarget?>? targetOf, Func<bool> rightButtonHeld)
    {
        _root            = root;
        _failed          = failed;
        _targetOf        = targetOf;
        _rightButtonHeld = rightButtonHeld;
        _hint            = new DropHint(root);

        DragDrop.SetAllowDrop(root, true);   // inherited, so every surface in it is heard
        root.SetValue(RouterProperty, this);

        // Handled events too: a control that marks a drag it refuses as handled has not refused it for the window.
        root.AddHandler(DragDrop.DragEnterEvent, OnHover, RoutingStrategies.Bubble, handledEventsToo: true);
        root.AddHandler(DragDrop.DragOverEvent,  OnHover, RoutingStrategies.Bubble, handledEventsToo: true);
        root.AddHandler(DragDrop.DropEvent,      OnDrop,  RoutingStrategies.Bubble, handledEventsToo: true);
        root.AddHandler(DragDrop.DragLeaveEvent, OnLeave, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Routes the drags over <paramref name="root"/>.</summary>
    /// <param name="root">A window, or the root of what one shows.</param>
    /// <param name="failed">Told what a target threw; nothing may escape into the platform's callback.</param>
    /// <param name="targetOf">A target an element stands for without being one — the shell's pages name their view-models so.</param>
    public static DropRouter Attach(Control root, Action<Exception> failed, Func<StyledElement, IDropTarget?>? targetOf = null)
        => new(root, failed, targetOf, () => SystemInput.Current.IsRightButtonHeld);

    /// <summary>As <see cref="Attach(Control, Action{Exception}, Func{StyledElement, IDropTarget?}?)"/>, asking <paramref name="rightButtonHeld"/> which button drags.</summary>
    internal static DropRouter Attach(Control root, Action<Exception> failed, Func<StyledElement, IDropTarget?>? targetOf, Func<bool> rightButtonHeld)
        => new(root, failed, targetOf, rightButtonHeld);

    /// <summary>What says, beside the pointer, what a drop would do.</summary>
    internal DropHint Hint => _hint;

    private void OnStartHover(DragEventArgs e)
    {
        _moves++;
        _allowed = e.DragEffects;   // what the source allows, before anything on the route answers it
        // A drag is the right button's from the first hover that finds it held until it ends: asked again at each hover, the button let go
        // to drop can already read as up at the platform's last hover before the drop, and the drag would drop as the left button's.
        _rightButton |= _rightButtonHeld();

        if (FindTarget(e, PayloadOf(e.DataTransfer), untilOwnSurface: true) is not { } found) return;
        Offer(e, found);
        _decided = e;
    }

    private void OnHover(object? sender, DragEventArgs e)
    {
        if (ReferenceEquals(e, _decided)) return;

        if (e.Handled && e.DragEffects != DragDropEffects.None)
        {
            Hovering(null);   // a control's own
            return;
        }

        var payload = PayloadOf(e.DataTransfer);
        if (FindTarget(e, payload, untilOwnSurface: false) is { } found)
        {
            Offer(e, found);
            return;
        }

        Hovering(null);
        if (!e.Handled && (payload.IsShareable() || !OverOwnSurface(e))) Refuse(e);
    }

    private void Offer(DragEventArgs e, in Found found)
    {
        Hovering(found.Target);
        e.DragEffects = ToAvalonia(found.Effect);
        e.Handled = true;
        _hint.Show(found.Effect == DropEffect.None ? null : found.Offer.Description, e.GetPosition(_root));
    }

    private void OnStartDrop(DragEventArgs e)
    {
        _allowed = e.DragEffects;

        if (FindTarget(e, PayloadOf(e.DataTransfer), untilOwnSurface: true) is not { } found) return;
        _decided = e;
        Accept(e, found);
        End();
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (ReferenceEquals(e, _decided)) return;

        var payload = PayloadOf(e.DataTransfer);

        if (e.Handled && e.DragEffects != DragDropEffects.None)
        {
            // Several effects at once is the platform's default left standing, not an answer.
            if (payload.IsShareable() && !IsOne(e.DragEffects))
                e.DragEffects = e.DragEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
        }
        else if (FindTarget(e, payload, untilOwnSurface: false) is { } found)
        {
            Accept(e, found);
        }
        else if (payload.IsShareable())
        {
            Refuse(e);
        }

        End();
    }

    private void Accept(DragEventArgs e, in Found found)
    {
        e.Handled = true;
        e.DragEffects = DragDropEffects.None;
        if (found.Effect == DropEffect.None) return;

        // What was promised has to be what the target reads: a move the source does not allow is a copy.
        var request = found.Offer.Effect == DropEffect.Move && found.Effect != DropEffect.Move
            ? found.Request with { Modifiers = found.Request.Modifiers & ~KeyModifiers.Shift }
            : found.Request;

        _hint.Hide();
        try
        {
            // Read in full here, while the platform still holds the drag, so the target may take its time over what it was given.
            var taken = request.Payload.Take(found.Target.AcceptedKinds, DropStaging.Default);

            // A target that fails before it first waits did nothing, and the source is told so; one that fails later is reported
            // once it does, the drop long since answered.
            var accepting = found.Target.AcceptDropAsync(request with { Payload = taken });
            if (accepting.IsFaulted)
            {
                _failed(accepting.Exception!.GetBaseException());
                return;
            }

            e.DragEffects = ToAvalonia(Told(found.Effect, found.Request.Payload));
            _ = ReportLateFailureAsync(accepting);
        }
        catch (Exception failure)
        {
            _failed(failure);
        }
    }

    private async Task ReportLateFailureAsync(Task accepting)
    {
        try { await accepting; }
        catch (Exception failure) { _failed(failure); }
    }

    /// <summary>What the source is told of a drop: never that its files were moved, which is leave to delete them.</summary>
    internal static DropEffect Told(DropEffect done, IDragPayload payload)
        => done == DropEffect.Move && payload.CarriesFiles() ? DropEffect.None : done;

    private void OnLeave(object? sender, DragEventArgs e)
    {
        // A leave is reported each time the drag crosses from one surface to another. It is over only if no move follows.
        var moves = ++_moves;
        Dispatcher.UIThread.Post(() =>
        {
            if (moves == _moves) End();
        }, DispatcherPriority.Input);
    }

    private void End()
    {
        _moves++;
        _rightButton = false;
        Hovering(null);
        _hint.Hide();
        _payload?.Dispose();
        _payload = null;
        _faulted = null;
    }

    private void Hovering(IDropTarget? target)
    {
        if (ReferenceEquals(_hovered, target)) return;

        var left = _hovered;
        _hovered = target;
        if (target is null) _hint.Hide();
        if (left is null) return;

        try { left.EndDropHover(); }
        catch (Exception failure) { _failed(failure); }
    }

    private static void Refuse(DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.None;
        e.Handled = true;
    }

    private DataTransferPayload PayloadOf(IDataTransfer data)
    {
        if (_payload?.Wraps(data) == true) return _payload;
        _payload?.Dispose();
        return _payload = new DataTransferPayload(data);
    }

    // ── Finding who is asked ─────────────────────────────────────────────────

    private Found? FindTarget(DragEventArgs e, IDragPayload payload, bool untilOwnSurface)
    {
        IDropTarget? last = null;
        for (var at = e.Source as StyledElement; at is not null; at = DropHitTesting.Parent(at))
        {
            if (DropSurface.GetTarget(at) is { } given && Ask(given, at, e, payload, ref last) is { } byGiven) return byGiven;
            if (at is IDropTarget self && Ask(self, at, e, payload, ref last) is { } bySelf) return bySelf;
            if (_targetOf?.Invoke(at) is { } stood && Ask(stood, at, e, payload, ref last) is { } byStood) return byStood;

            if (ReferenceEquals(at, _root) || (untilOwnSurface && HandlesDropsItself(at))) break;
        }
        return null;
    }

    private Found? Ask(IDropTarget target, StyledElement on, DragEventArgs e, IDragPayload payload, ref IDropTarget? last)
    {
        if (ReferenceEquals(target, last)) return null;
        last = target;

        try
        {
            if (!payload.ContainsAny(target.AcceptedKinds)) return null;

            var point = e.GetPosition(on as Visual ?? _root);
            var request = new DropRequest(payload, new DropPoint(point.X, point.Y), ModifiersOf(e.KeyModifiers), _rightButton);
            return target.OfferDrop(request) is { } offer
                ? new Found(target, request, offer, Allowed(offer.Effect, _allowed, payload.IsShareable()))
                : null;
        }
        catch (Exception failure)
        {
            if (!ReferenceEquals(_faulted, target)) _failed(failure);   // once, not on every move of the pointer
            _faulted = target;
            return null;
        }
    }

    /// <summary>
    /// The effect nearest <paramref name="wanted"/> that the source allows. One that allows only a move is not given a
    /// copy's answer, unless the drag is the app's own — a tab, which loses nothing by it.
    /// </summary>
    internal static DropEffect Allowed(DropEffect wanted, DragDropEffects allowed, bool shareable)
    {
        bool copy = allowed.HasFlag(DragDropEffects.Copy), move = allowed.HasFlag(DragDropEffects.Move), link = allowed.HasFlag(DragDropEffects.Link);
        var fallback = !shareable && move ? DropEffect.Move : DropEffect.None;

        return wanted switch
        {
            DropEffect.Copy => copy ? DropEffect.Copy : link ? DropEffect.Link : fallback,
            DropEffect.Move => move ? DropEffect.Move : copy ? DropEffect.Copy : DropEffect.None,
            DropEffect.Link => link ? DropEffect.Link : copy ? DropEffect.Copy : fallback,
            _               => DropEffect.None,
        };
    }

    private bool OverOwnSurface(DragEventArgs e)
    {
        for (var at = e.Source as StyledElement; at is not null && !ReferenceEquals(at, _root); at = DropHitTesting.Parent(at))
            if (HandlesDropsItself(at)) return true;
        return false;
    }

    /// <summary>A control that allows drops itself — not by inheriting the window's allowance — handles them itself.</summary>
    private bool HandlesDropsItself(StyledElement at)
        => !ReferenceEquals(at, _root) && at is Interactive control
           && DragDrop.GetAllowDrop(control) && control.IsSet(DragDrop.AllowDropProperty);

    private static KeyModifiers ModifiersOf(HeldKeys keys)
    {
        var held = KeyModifiers.None;
        if (keys.HasFlag(HeldKeys.Alt))     held |= KeyModifiers.Alt;
        if (keys.HasFlag(HeldKeys.Control)) held |= KeyModifiers.Control;
        if (keys.HasFlag(HeldKeys.Shift))   held |= KeyModifiers.Shift;
        return held;
    }

    private static bool IsOne(DragDropEffects effects)
        => effects is DragDropEffects.Copy or DragDropEffects.Move or DragDropEffects.Link;

    private static DragDropEffects ToAvalonia(DropEffect effect) => effect switch
    {
        DropEffect.Copy => DragDropEffects.Copy,
        DropEffect.Move => DragDropEffects.Move,
        DropEffect.Link => DragDropEffects.Link,
        _               => DragDropEffects.None,
    };
}
