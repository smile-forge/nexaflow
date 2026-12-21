using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>What the pieces of a laid document are.</summary>
public static class DocxPieceKinds
{
    public const string Pages = "docx-pages";
    public const string Page = "docx-page";
    public const string Paragraph = "docx-paragraph";
    public const string Line = "docx-line";
    public const string Words = "docx-words";
    public const string Label = "docx-label";
    public const string Tab = "docx-tab";
    public const string Break = "docx-break";
    public const string Anchor = "docx-anchor";
    public const string Baseline = "docx-baseline";
    public const string Mark = "docx-mark";
    public const string Table = "docx-table";
    public const string Row = "docx-row";
    public const string Cell = "docx-cell";
    public const string Decoration = "docx-decoration";
    public const string Drawing = "docx-drawing";
    public const string Header = "docx-header";
    public const string Footer = "docx-footer";
    public const string Notes = "docx-notes";

    /// <summary>What of a page the reader is not writing in (<see cref="DocxModes"/>): drawn half as strong, fenced off from the caret.</summary>
    public const string Faint = "docx-faint";
}
