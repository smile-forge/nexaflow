namespace Nexaflow.Visuals.Avalonia.Automation.Text;

/// <summary>
/// The steps a range moves and widens by, smallest to largest — UI Automation's <c>TextUnit</c>, value for value. A control
/// that has no unit of a size reads it as the next larger one it has.
/// </summary>
public enum TextRangeUnit
{
    Character = 0,
    Format = 1,
    Word = 2,
    Line = 3,
    Paragraph = 4,
    Page = 5,
    Document = 6,
}
