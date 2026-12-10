using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Interaction;
using HeldKeys = Avalonia.Input.KeyModifiers;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// The clipboard as a window offers it: to every element in it, and to whatever a paste in it should land in.
/// <para>
/// <b>Reaching it.</b> A window carries the application's clipboard as <see cref="ClipboardProperty"/>, inherited by everything
/// it shows, popups included, and offered to the dialogs it owns (<see cref="ClipboardFor"/>), so a control with no view-model
/// to ask still copies (<see cref="Write"/>) and reads through the one clipboard — never through the toolkit's own, and never
/// through a static.
/// </para>
/// <para>
/// <b>Paste.</b> In a window this is attached to (<see cref="Attach"/>), the platform's paste keys — Ctrl+V and Shift+Insert on
/// Windows — that nothing nearer the focus took, and <see cref="Paste"/> asked by a menu or a button, go to the
/// <see cref="IPasteTarget"/> nearest where the paste was asked for that can take what the clipboard holds — found as a drop
/// target is, from the focused element (or the control that asked) out, the shell's pages standing for their view-models —
/// and failing one there, the active page's own. It is handed what the clipboard held of its kinds, taken. A text box, or any
/// control that says it pastes for itself (<see cref="PastesItselfProperty"/>), pastes for itself: a paste begun in one is
/// never taken from it.
/// </para>
/// </summary>
public sealed class ClipboardRouter
{
    /// <summary>The application's clipboard, inherited by everything a window shows.</summary>
    public static readonly AttachedProperty<IShellClipboard?> ClipboardProperty =
        AvaloniaProperty.RegisterAttached<ClipboardRouter, AvaloniaObject, IShellClipboard?>("Clipboard", inherits: true);

    public static IShellClipboard? GetClipboard(AvaloniaObject element) => element.GetValue(ClipboardProperty);

    public static void SetClipboard(AvaloniaObject element, IShellClipboard? value) => element.SetValue(ClipboardProperty, value);

    /// <summary>A control that pastes for itself — an editor with a paste of its own: a paste begun in it is never taken from it.</summary>
    public static readonly AttachedProperty<bool> PastesItselfProperty =
        AvaloniaProperty.RegisterAttached<ClipboardRouter, AvaloniaObject, bool>("PastesItself");

    public static bool GetPastesItself(AvaloniaObject element) => element.GetValue(PastesItselfProperty);

    public static void SetPastesItself(AvaloniaObject element, bool value) => element.SetValue(PastesItselfProperty, value);

    /// <summary>The router of the tree an element is in: set on the root, inherited by everything it shows.</summary>
    private static readonly AttachedProperty<ClipboardRouter?> RouterProperty =
        AvaloniaProperty.RegisterAttached<ClipboardRouter, AvaloniaObject, ClipboardRouter?>("Router", inherits: true);

    private readonly Control _root;
    private readonly IShellClipboard _clipboard;
    private readonly Action<Exception> _failed;
    private readonly Func<StyledElement, IPasteTarget?>? _targetOf;
    private readonly Func<IPasteTarget?>? _pageTarget;

    private ClipboardRouter(Control root, IShellClipboard clipboard, Action<Exception> failed,
                            Func<StyledElement, IPasteTarget?>? targetOf, Func<IPasteTarget?>? pageTarget)
    {
        _root       = root;
        _clipboard  = clipboard;
        _failed     = failed;
        _targetOf   = targetOf;
        _pageTarget = pageTarget;

        SetClipboard(root, clipboard);
        root.SetValue(RouterProperty, this);

        // On the root, as the event bubbles: reached only by a key that nothing nearer the focus took.
        root.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
    }

    /// <summary>Routes the pastes in <paramref name="root"/>, and offers <paramref name="clipboard"/> to everything in it.</summary>
    /// <param name="root">A window, or the root of what one shows.</param>
    /// <param name="clipboard">The clipboard read and written.</param>
    /// <param name="failed">Told what a target threw while taking a paste; nothing may escape into the input system.</param>
    /// <param name="targetOf">A target an element stands for without being one — the shell's pages name their view-models so.</param>
    /// <param name="pageTarget">The active page's own target, asked when nothing nearer the focus can take the paste.</param>
    public static ClipboardRouter Attach(Control root, IShellClipboard clipboard, Action<Exception> failed,
                                         Func<StyledElement, IPasteTarget?>? targetOf = null, Func<IPasteTarget?>? pageTarget = null)
        => new(root, clipboard, failed, targetOf, pageTarget);

    /// <summary>
    /// The clipboard <paramref name="element"/> reaches: the one its window offers, inherited by everything the window shows —
    /// popups included — or, in a dialog, the one offered by the window that owns it. Null where it is shown nowhere that
    /// offers one.
    /// </summary>
    public static IShellClipboard? ClipboardFor(Visual element)
    {
        if (GetClipboard(element) is { } offered) return offered;

        for (var window = (TopLevel.GetTopLevel(element) as WindowBase)?.Owner; window is not null; window = window.Owner)
            if (GetClipboard(window) is { } owners) return owners;
        return null;
    }

    /// <summary>
    /// Puts <paramref name="payload"/> on the clipboard <paramref name="source"/> reaches: for a control with no view-model to
    /// ask. Whether it was written: false when another application held the clipboard open, or <paramref name="source"/> is
    /// shown nowhere that offers one.
    /// </summary>
    public static Task<bool> Write(Visual source, IDragPayload payload)
        => ClipboardFor(source)?.WriteAsync(payload) ?? Task.FromResult(false);

    /// <summary>Whether a paste asked for at <paramref name="origin"/> — by a menu, a button — has somewhere to go.</summary>
    public static bool CanPaste(StyledElement origin) => origin.GetValue(RouterProperty)?.TargetFor(origin) is not null;

    /// <summary>
    /// Pastes as the paste keys would, from <paramref name="origin"/> out: for a menu or a button that asks for one. Whether
    /// a target took it; false where <paramref name="origin"/> pastes for itself, or nothing can take what the clipboard holds.
    /// </summary>
    public static bool Paste(StyledElement origin)
    {
        if (origin.GetValue(RouterProperty) is not { } router || router.TargetFor(origin) is not { } target) return false;
        _ = router.PasteAsync(target);
        return true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsPasteKey(e)) return;

        var origin = e.Source as StyledElement;
        if (TargetFor(origin) is { } target)
        {
            e.Handled = true;
            _ = PasteAsync(target);
            return;
        }

        // A copy pressed a moment before is still being made: the paste waits for it, rather than finding the clipboard as it was.
        if (_clipboard.Written.IsCompleted || PastesItselfAlong(origin)) return;
        e.Handled = true;
        _ = PasteOnceWrittenAsync(origin);
    }

    /// <summary>Pastes from <paramref name="origin"/> out once the clipboard's writes are made — where something then takes it.</summary>
    private async Task PasteOnceWrittenAsync(StyledElement? origin)
    {
        await _clipboard.Written;
        if (TargetFor(origin) is { } target) await PasteAsync(target);
    }

    /// <summary>Whether a paste begun at <paramref name="origin"/> is in a surface that pastes for itself.</summary>
    private bool PastesItselfAlong(StyledElement? origin)
    {
        for (var at = origin; at is not null && !ReferenceEquals(at, _root); at = DropHitTesting.Parent(at))
        {
            if (PastesItself(at)) return true;
        }

        return false;
    }

    /// <summary>The platform's paste keys; Ctrl+V and Shift+Insert where it names none.</summary>
    private bool IsPasteKey(KeyEventArgs e)
        => Application.Current?.PlatformSettings?.HotkeyConfiguration.Paste is { Count: > 0 } paste
            ? paste.Any(gesture => gesture.Matches(e))
            : (e.Key == Key.V && e.KeyModifiers == HeldKeys.Control) || (e.Key == Key.Insert && e.KeyModifiers == HeldKeys.Shift);

    private async Task PasteAsync(IPasteTarget target)
    {
        try
        {
            var pasted = await _clipboard.ReadAsync([.. target.PasteKinds]);
            if (target.PasteKinds.Any(pasted.Contains)) await target.PasteAsync(pasted);
        }
        catch (Exception failure)
        {
            _failed(failure);
        }
    }

    /// <summary>
    /// The target nearest <paramref name="origin"/> that can take what the clipboard holds; the active page's when nothing nearer
    /// can; none when the paste began in a surface that pastes for itself.
    /// </summary>
    internal IPasteTarget? TargetFor(StyledElement? origin)
    {
        IPasteTarget? last = null;
        for (var at = origin; at is not null && !ReferenceEquals(at, _root); at = DropHitTesting.Parent(at))
        {
            if (at is IPasteTarget self && Takes(self, ref last)) return self;
            if (_targetOf?.Invoke(at) is { } stood && Takes(stood, ref last)) return stood;
            if (PastesItself(at)) return null;
        }
        return _pageTarget?.Invoke() is { } page && Takes(page, ref last) ? page : null;
    }

    private bool Takes(IPasteTarget target, ref IPasteTarget? last)
    {
        if (ReferenceEquals(target, last)) return false;
        last = target;
        return target.PasteKinds.Any(_clipboard.Kinds.Contains);
    }

    /// <summary>A text box, or a control that says so — an editor — takes its own pastes.</summary>
    private static bool PastesItself(StyledElement element) => element is TextBox || GetPastesItself(element);
}
