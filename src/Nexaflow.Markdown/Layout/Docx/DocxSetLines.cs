using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// A paragraph's lines as set again where it stands (<see cref="DocxBlockLaying.LinesAround(ContentPart, string, double, IDocxLineRoom?, DocxResume)"/>):
/// each line's tree, where it stands down the paragraph, how tall it is and the break ending it — and, line for line, where each starts and how far
/// its words reach.
/// </summary>
internal sealed record DocxSetLines(List<(LayoutMount Line, double Top, double Height, string? Breaks)> Lines, List<DocxResume> Resumes, List<double> Reaches);
