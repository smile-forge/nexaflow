namespace Nexaflow.Visuals.Avalonia.Automation.Text;

/// <summary>
/// What a range can be asked about how its text looks and behaves — UI Automation's text attributes, each valued as its
/// attribute id. The form a value takes, given and taken (<see cref="ITextPatternRange.GetAttributeValue"/>,
/// <see cref="ITextPatternRange.FindAttribute"/>): a colour is an Avalonia <c>Color</c>; the culture a
/// <see cref="System.Globalization.CultureInfo"/>; a style, alignment, position or other enumeration an <see cref="int"/> of
/// UI Automation's value (any enum whose values are UI Automation's will do when giving); the tabs a <see cref="double"/>
/// array, the annotation types an <see cref="int"/> array and the annotation objects a list of peers; the link a range; and
/// the rest a <see cref="bool"/>, <see cref="double"/> or <see cref="string"/> as the attribute's name says.
/// </summary>
public enum TextRangeAttribute
{
    AnimationStyle = 40000,
    BackgroundColor = 40001,
    BulletStyle = 40002,
    CapStyle = 40003,
    Culture = 40004,
    FontName = 40005,
    FontSize = 40006,
    FontWeight = 40007,
    ForegroundColor = 40008,
    HorizontalTextAlignment = 40009,
    IndentationFirstLine = 40010,
    IndentationLeading = 40011,
    IndentationTrailing = 40012,
    IsHidden = 40013,
    IsItalic = 40014,
    IsReadOnly = 40015,
    IsSubscript = 40016,
    IsSuperscript = 40017,
    MarginBottom = 40018,
    MarginLeading = 40019,
    MarginTop = 40020,
    MarginTrailing = 40021,
    OutlineStyles = 40022,
    OverlineColor = 40023,
    OverlineStyle = 40024,
    StrikethroughColor = 40025,
    StrikethroughStyle = 40026,
    Tabs = 40027,
    TextFlowDirections = 40028,
    UnderlineColor = 40029,
    UnderlineStyle = 40030,
    AnnotationTypes = 40031,
    AnnotationObjects = 40032,
    StyleName = 40033,
    StyleId = 40034,
    Link = 40035,
    IsActive = 40036,
    SelectionActiveEnd = 40037,
    CaretPosition = 40038,
    CaretBidiMode = 40039,
    LineSpacing = 40040,
    BeforeParagraphSpacing = 40041,
    AfterParagraphSpacing = 40042,
    SayAsInterpretAs = 40043,
}
