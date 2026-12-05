namespace Nexaflow.Visuals.Avalonia.Automation.Text;

/// <summary>
/// The two answers to "what is this attribute across the range" that are not a value: the control does not say, or the range
/// holds more than one. They reach UI Automation as its reserved values (<c>UiaGetReservedNotSupportedValue</c>,
/// <c>UiaGetReservedMixedAttributeValue</c>), which is how a screen reader tells them from a value.
/// </summary>
public sealed class TextAttributeValue
{
    private readonly string _name;

    private TextAttributeValue(string name) => _name = name;

    /// <summary>The control does not say what this attribute is.</summary>
    public static TextAttributeValue NotSupported { get; } = new(nameof(NotSupported));

    /// <summary>The attribute differs along the range.</summary>
    public static TextAttributeValue Mixed { get; } = new(nameof(Mixed));

    /// <inheritdoc/>
    public override string ToString() => _name;
}
