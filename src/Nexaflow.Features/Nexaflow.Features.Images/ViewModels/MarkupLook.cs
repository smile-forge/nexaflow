namespace Nexaflow.Features.Images.ViewModels;

/// <summary>
/// How an annotation is drawn, where it is not as the markup panel's controls now say: a line's weight and a text's size, each 1–20
/// in proportion to the picture as the panel's sliders are, the text's font and backing, a box's fill. What is not given is the
/// panel's.
/// </summary>
internal sealed record MarkupLook(double? Weight = null, double? TextSize = null, string? FontFamily = null, bool? FillBoxes = null, bool? TextBacking = null);
