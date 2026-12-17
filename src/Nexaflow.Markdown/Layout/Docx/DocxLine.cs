using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// One line a paragraph's words are set on: its tree, how tall it is, where its baseline stands, the page or column break that ends it where one
/// does, and where in what the paragraph sets it starts (<see cref="DocxResume"/>), so what follows it can be set again from there.
/// </summary>
/// <remarks><paramref name="Reach"/> is how far from the paragraph's start its words reach, before they are aligned: what a frame as wide as its words comes to.</remarks>
internal sealed record DocxLine(LayoutTree Tree, double Height, double Baseline, string? Breaks, DocxResume Resume = default, double Reach = 0);

/// <summary>
/// Where in what a paragraph sets a line starts: the piece of it — a word, a tab, a label — counted from the paragraph's first, and the character
/// of that piece's words it starts at, where a word was cut or hyphenated — and how many lines in a row before it ended in a hyphen, which a
/// document may limit. The paragraph's first line starts at nothing counted.
/// </summary>
internal readonly record struct DocxResume(int Atom, int From, int Hyphens = 0);
