using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// A slider for an edit value that has a neutral position: double-clicking it goes back there. A drag of its thumb
/// raises the ordinary <c>Thumb.DragStarted</c> / <c>DragCompleted</c>, which the edit view turns into one undo step.
/// Given a <see cref="Label"/>, it is one row of a panel: the name, the rail, and the value as <see cref="ValueFormat"/> writes
/// it — which a click turns into a box to type the value in, taken on Enter or on leaving it, Escape giving up the typing.
/// </summary>
[TemplatePart(ValuePart, typeof(TextBox))]
public class AdjustmentSlider : Slider
{
    public const string ValuePart = "PART_Value";

    public static readonly StyledProperty<double> DefaultValueProperty =
        AvaloniaProperty.Register<AdjustmentSlider, double>(nameof(DefaultValue));

    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<AdjustmentSlider, string?>(nameof(Label));

    public static readonly StyledProperty<string> ValueFormatProperty =
        AvaloniaProperty.Register<AdjustmentSlider, string>(nameof(ValueFormat), "0");

    public static readonly DirectProperty<AdjustmentSlider, string> ValueTextProperty =
        AvaloniaProperty.RegisterDirect<AdjustmentSlider, string>(nameof(ValueText), slider => slider.ValueText);

    private TextBox? _valueBox;
    private string _valueText = "0";

    public AdjustmentSlider() => AddHandler(DoubleTappedEvent, OnDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);

    /// <summary>The neutral value a double-click restores.</summary>
    public double DefaultValue
    {
        get => GetValue(DefaultValueProperty);
        set => SetValue(DefaultValueProperty, value);
    }

    /// <summary>The value's name, at the head of its row; none for a slider laid out by its panel.</summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>How the value is written at the end of its row — a .NET number format, in the user's culture.</summary>
    public string ValueFormat
    {
        get => GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    /// <summary>The value as <see cref="ValueFormat"/> writes it.</summary>
    public string ValueText
    {
        get => _valueText;
        private set => SetAndRaise(ValueTextProperty, ref _valueText, value);
    }

    protected override Type StyleKeyOverride => typeof(AdjustmentSlider);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_valueBox is not null)
        {
            _valueBox.RemoveHandler(PointerPressedEvent, ValuePressed);
            _valueBox.GotFocus -= ValueFocused;
            _valueBox.KeyDown -= ValueKeyed;
            _valueBox.LostFocus -= ValueLeft;
        }
        base.OnApplyTemplate(e);
        _valueBox = e.NameScope.Find<TextBox>(ValuePart);
        if (_valueBox is null) return;
        _valueBox.Text = ValueText;
        _valueBox.AddHandler(PointerPressedEvent, ValuePressed, RoutingStrategies.Tunnel);
        _valueBox.GotFocus += ValueFocused;
        _valueBox.KeyDown += ValueKeyed;
        _valueBox.LostFocus += ValueLeft;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == ValueFormatProperty) ShowValue();
    }

    /// <summary>A double-click on the rail or the thumb goes back to the neutral value; in the value box it selects what is typed.</summary>
    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_valueBox is not null && _valueBox.IsKeyboardFocusWithin) return;
        Value = DefaultValue;
        e.Handled = true;
    }

    private void ShowValue()
    {
        ValueText = Value.ToString(ValueFormat, CultureInfo.CurrentCulture);
        if (_valueBox is { IsKeyboardFocusWithin: false } box) box.Text = ValueText;
    }

    /// <summary>The first press on the value takes it whole, ready to be typed over.</summary>
    private void ValuePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_valueBox is not { IsKeyboardFocusWithin: false } box) return;
        box.Focus();
        e.Handled = true;
    }

    private void ValueFocused(object? sender, FocusChangedEventArgs e) => _valueBox?.SelectAll();

    private void ValueKeyed(object? sender, KeyEventArgs e)
    {
        if (_valueBox is not { } box) return;
        if (e.Key == Key.Enter) Take(box);
        else if (e.Key == Key.Escape) box.Text = ValueText;
        else return;
        Focus();   // back to the slider, its arrow keys at hand
        e.Handled = true;
    }

    private void ValueLeft(object? sender, RoutedEventArgs e)
    {
        if (_valueBox is { } box) Take(box);
    }

    /// <summary>What is typed in <paramref name="box"/> made the value, held to the slider's bounds; what is no number leaves it.</summary>
    private void Take(TextBox box)
    {
        if (TryRead(box.Text ?? string.Empty, out var typed)) Value = Math.Clamp(typed, Minimum, Maximum);
        box.Text = ValueText;
    }

    /// <summary>A number as a person types one at a value: in their culture or with a point, signed with a hyphen or a minus,
    /// and with whatever unit the value is written with — %, °, px — after it.</summary>
    public static bool TryRead(string text, out double value)
    {
        var digits = new string([.. text.Trim().Replace('−', '-').TakeWhile(c => char.IsDigit(c) || c is '-' or '+' or '.' or ',' || char.IsWhiteSpace(c))]).Trim();
        return double.TryParse(digits, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
            || double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
