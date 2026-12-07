using Avalonia;
using Nexaflow.Features.Solver.Palette;

namespace Nexaflow.Features.Solver.Views;

/// <summary>
/// Gives a palette key the style class of its <see cref="PaletteKeyKind"/> — <c>digit</c>, <c>operator</c>, <c>function</c>,
/// <c>constant</c> or <c>action</c> — so its face is coloured by a style over the theme's <c>Solver.Key.*</c> tokens and follows a
/// theme change, and the four kinds of key are told apart at a glance rather than read. A symbol, and anything else, wears the
/// plain face. Set with <c>views:PaletteKeyFace.Kind="{Binding Kind}"</c>.
/// </summary>
public static class PaletteKeyFace
{
    /// <summary>The kind of key the element draws.</summary>
    public static readonly AttachedProperty<PaletteKeyKind> KindProperty =
        AvaloniaProperty.RegisterAttached<StyledElement, PaletteKeyKind>("Kind", typeof(PaletteKeyFace), PaletteKeyKind.Symbol);

    /// <summary>The style class each kind with a face of its own wears.</summary>
    private static readonly IReadOnlyDictionary<PaletteKeyKind, string> Classes = new Dictionary<PaletteKeyKind, string>
    {
        [PaletteKeyKind.Digit] = "digit",
        [PaletteKeyKind.Operator] = "operator",
        [PaletteKeyKind.Function] = "function",
        [PaletteKeyKind.Constant] = "constant",
        [PaletteKeyKind.Action] = "action",
    };

    static PaletteKeyFace() => KindProperty.Changed.AddClassHandler<StyledElement>(OnKindChanged);

    public static PaletteKeyKind GetKind(StyledElement element) => element.GetValue(KindProperty);

    public static void SetKind(StyledElement element, PaletteKeyKind value) => element.SetValue(KindProperty, value);

    private static void OnKindChanged(StyledElement element, AvaloniaPropertyChangedEventArgs change)
    {
        var kind = change.GetNewValue<PaletteKeyKind>();
        foreach (var (each, name) in Classes) element.Classes.Set(name, each == kind);
    }
}
