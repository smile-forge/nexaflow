using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Where something is laid, for a field that shows what it comes to there: the page's number as its section writes it, how many pages
/// there are, and the section's number and how many pages it has.
/// </summary>
internal sealed record DocxPlace(int Page, string PageFormat, int Pages, int Section, int SectionPages)
{
    /// <summary>What <paramref name="field"/> shows here.</summary>
    public string Says(DocxField field) => field.Kind switch
    {
        "PAGE" => field.Formatted(Page, PageFormat),
        "NUMPAGES" => field.Formatted(Pages, "decimal"),
        "SECTIONPAGES" => field.Formatted(SectionPages, "decimal"),
        "SECTION" => field.Formatted(Section, "decimal"),
        _ => string.Empty,
    };
}
