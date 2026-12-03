using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// Puts a control behind an AI ability gate — any object with an <c>IsEnabled</c> and a <c>DisabledTip</c> that it raises
/// changes of, as <c>IAiAbilityGate</c> is: the control is enabled as the gate is, and while it is disabled its tooltip is
/// the gate's, saying how to enable it, its own coming back once it is enabled — bound as it was. A null gate leaves the
/// control as it is, so one template serves controls that need no ability.
/// <para>
/// The gate's tip stands over the control's own at animation priority, above a local value or a binding, so the control's
/// own is never touched: taking the gate's away is all that brings it back.
/// </para>
/// </summary>
/// <example><c>&lt;Button Command="{Binding SolveCommand}" vcc:AiAbilityGating.Gate="{Binding Answering}"/&gt;</c></example>
public static class AiAbilityGating
{
    public static readonly AttachedProperty<object?> GateProperty =
        AvaloniaProperty.RegisterAttached<Control, object?>("Gate", typeof(AiAbilityGating));

    public static object? GetGate(Control element) => element.GetValue(GateProperty);
    public static void SetGate(Control element, object? value) => element.SetValue(GateProperty, value);

    /// <summary>The gate's <c>IsEnabled</c>, bound.</summary>
    private static readonly AttachedProperty<bool> GateEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("GateEnabled", typeof(AiAbilityGating), true);

    /// <summary>The gate's <c>DisabledTip</c>, bound.</summary>
    private static readonly AttachedProperty<string?> DisabledTipProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("DisabledTip", typeof(AiAbilityGating));

    /// <summary>What the gate holds on the control: its bindings, and its tip while that stands in for the control's own.</summary>
    private static readonly AttachedProperty<Gated?> GatedProperty =
        AvaloniaProperty.RegisterAttached<Control, Gated?>("Gated", typeof(AiAbilityGating));

    private sealed class Gated
    {
        public List<IDisposable> Bindings { get; } = [];
        public IDisposable? Tip { get; set; }
        public string? TipShown { get; set; }
    }

    static AiAbilityGating()
    {
        GateProperty.Changed.AddClassHandler<Control>(OnGateChanged);
        GateEnabledProperty.Changed.AddClassHandler<Control>((element, _) => OnGateStateChanged(element));
        DisabledTipProperty.Changed.AddClassHandler<Control>((element, _) => OnGateStateChanged(element));
    }

    private static void OnGateChanged(Control element, AvaloniaPropertyChangedEventArgs e)
    {
        if (element.GetValue(GatedProperty) is { } old)
        {
            foreach (var binding in old.Bindings) binding.Dispose();
            old.Tip?.Dispose();
            element.ClearValue(GatedProperty);
        }

        if (e.NewValue is not { } gate) return;

        ToolTip.SetShowOnDisabled(element, true);
        var gated = new Gated();
        element.SetValue(GatedProperty, gated);
        gated.Bindings.Add(element.Bind(InputElement.IsEnabledProperty, new ReflectionBinding("IsEnabled") { Source = gate, Mode = BindingMode.OneWay }));
        gated.Bindings.Add(element.Bind(GateEnabledProperty, new ReflectionBinding("IsEnabled") { Source = gate, Mode = BindingMode.OneWay }));
        gated.Bindings.Add(element.Bind(DisabledTipProperty, new ReflectionBinding("DisabledTip") { Source = gate, Mode = BindingMode.OneWay }));
        OnGateStateChanged(element);
    }

    private static void OnGateStateChanged(Control element)
    {
        if (element.GetValue(GatedProperty) is not { } gated) return;

        var tip = element.GetValue(GateEnabledProperty) ? null : element.GetValue(DisabledTipProperty);
        if (tip == gated.TipShown) return;

        gated.Tip?.Dispose();
        gated.Tip      = tip is null ? null : element.SetValue(ToolTip.TipProperty, tip, BindingPriority.Animation);
        gated.TipShown = tip;
    }
}
