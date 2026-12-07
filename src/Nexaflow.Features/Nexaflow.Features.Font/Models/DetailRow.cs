namespace Nexaflow.Features.Font.Models;

/// <summary>
/// One row of the details panel. A <see cref="IsHeader"/> row is a group heading (its <see cref="Label"/> is the group's name,
/// <see cref="Value"/> empty); otherwise it is a label and its value. <see cref="FontDetailRows"/> leaves out every value a font
/// does not give, so a view lays them out as one flat, grouped list.
/// </summary>
public sealed record DetailRow(string Label, string Value, bool IsHeader = false)
{
    public static DetailRow Header(string title) => new(title, string.Empty, IsHeader: true);
}
