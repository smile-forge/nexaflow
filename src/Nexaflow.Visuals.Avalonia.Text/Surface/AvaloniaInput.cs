using Avalonia.Input;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// Avalonia's keys, held keys and pointers said in the engine's own words (<see cref="EditingKey"/>, <see cref="HeldKeys"/>,
/// <see cref="PointerShape"/>), and back — the one place this toolkit's input is translated for the engine.
/// </summary>
internal static class AvaloniaInput
{
    /// <summary>The key the engine knows <paramref name="key"/> as — <see cref="EditingKey.None"/> where it gives it no meaning.</summary>
    public static EditingKey Editing(Key key) => key switch
    {
        Key.Left => EditingKey.Left,
        Key.Right => EditingKey.Right,
        Key.Up => EditingKey.Up,
        Key.Down => EditingKey.Down,
        Key.Home => EditingKey.Home,
        Key.End => EditingKey.End,
        Key.PageUp => EditingKey.PageUp,
        Key.PageDown => EditingKey.PageDown,
        Key.Back => EditingKey.Back,
        Key.Delete => EditingKey.Delete,
        Key.Insert => EditingKey.Insert,
        Key.Enter => EditingKey.Enter,
        Key.Tab => EditingKey.Tab,
        Key.Space => EditingKey.Space,
        Key.Escape => EditingKey.Escape,
        Key.A => EditingKey.A,
        Key.B => EditingKey.B,
        Key.C => EditingKey.C,
        Key.I => EditingKey.I,
        Key.V => EditingKey.V,
        Key.X => EditingKey.X,
        Key.Y => EditingKey.Y,
        Key.Z => EditingKey.Z,
        _ => EditingKey.None,
    };

    /// <summary>
    /// The keys held, as the engine counts them. Avalonia counts the Windows key as Meta where the engine and WPF count it as Windows, so each
    /// is said by name rather than by its number.
    /// </summary>
    public static HeldKeys Held(KeyModifiers modifiers)
    {
        var held = HeldKeys.None;
        if (modifiers.HasFlag(KeyModifiers.Alt)) held |= HeldKeys.Alt;
        if (modifiers.HasFlag(KeyModifiers.Control)) held |= HeldKeys.Control;
        if (modifiers.HasFlag(KeyModifiers.Shift)) held |= HeldKeys.Shift;
        if (modifiers.HasFlag(KeyModifiers.Meta)) held |= HeldKeys.Windows;

        return held;
    }

    /// <summary>The pointer this toolkit draws for what the engine says can be done.</summary>
    public static Cursor Pointer(PointerShape shape) => shape switch
    {
        PointerShape.Text => Text,
        PointerShape.Hand => Hand,
        PointerShape.ResizeAcross => Across,
        _ => Arrow,
    };

    private static readonly Cursor Text = new(StandardCursorType.Ibeam);
    private static readonly Cursor Hand = new(StandardCursorType.Hand);
    private static readonly Cursor Across = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor Arrow = new(StandardCursorType.Arrow);
}
