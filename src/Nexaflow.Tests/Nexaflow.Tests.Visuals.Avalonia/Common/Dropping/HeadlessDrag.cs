using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// A drag from another application over a headless window, reported as the platform reports one — entering, moving, dropped,
/// gone — and what the window answered it: the effect left on the drag once its route reached the root.
/// </summary>
internal sealed class HeadlessDrag
{
    public const DragDropEffects Everything = DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;

    private readonly Window _window;
    private readonly IDataTransfer _data;
    private readonly DragDropEffects _allowed;
    private DragDropEffects _answered;
    private bool _entered;

    public HeadlessDrag(Window window, IDataTransfer data, DragDropEffects allowed = Everything)
    {
        _window = window;
        _data = data;
        _allowed = allowed;

        // On the root after the router's, so it hears what the platform is handed back.
        foreach (var heard in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
            window.AddHandler(heard, (_, e) => _answered = e.DragEffects, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>The drag moved to the middle of <paramref name="over"/>, with <paramref name="keys"/> held.</summary>
    public DragDropEffects Over(Visual over, RawInputModifiers keys = RawInputModifiers.None) => Over(over, Middle(over), keys);

    /// <summary>The drag moved to <paramref name="within"/>, a point in <paramref name="over"/>'s own coordinates.</summary>
    public DragDropEffects Over(Visual over, Point within, RawInputModifiers keys = RawInputModifiers.None)
    {
        var type = _entered ? RawDragEventType.DragOver : RawDragEventType.DragEnter;
        _entered = true;
        return Send(type, over, within, keys);
    }

    /// <summary>The drag let go over the middle of <paramref name="over"/>.</summary>
    public DragDropEffects Drop(Visual over, RawInputModifiers keys = RawInputModifiers.None) => Drop(over, Middle(over), keys);

    /// <summary>The drag let go at <paramref name="within"/>, a point in <paramref name="over"/>'s own coordinates.</summary>
    public DragDropEffects Drop(Visual over, Point within, RawInputModifiers keys = RawInputModifiers.None)
    {
        _entered = false;
        return Send(RawDragEventType.Drop, over, within, keys);
    }

    private static Point Middle(Visual over) => new(over.Bounds.Width / 2, over.Bounds.Height / 2);

    /// <summary>The drag left the window.</summary>
    public void Leave()
    {
        _entered = false;
        _window.DragDrop(default, RawDragEventType.DragLeave, _data, _allowed);
    }

    private DragDropEffects Send(RawDragEventType type, Visual over, Point within, RawInputModifiers keys)
    {
        _answered = DragDropEffects.None;
        var at = over.TranslatePoint(within, _window)
                 ?? throw new InvalidOperationException("the surface dragged over is not in the window");
        _window.DragDrop(at, type, _data, _allowed, keys);
        return _answered;
    }
}
