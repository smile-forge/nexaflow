using Nexaflow.Markdown.Ast;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// What an OpenDocument's elements read as, for what reads a document as its words rather than its XML — a search, a copy, a screen reader:
/// each paragraph a line of what it draws, each character standing for where it was written, and what a paragraph holds of its own — a note,
/// a frame, a comment — read after it.
/// </summary>
internal sealed partial class OdtElementNode : IDrawnWords
{
    public IEnumerable<IReadOnlyList<(string Says, SourcePlace From)>> Lines
    {
        get
        {
            if (Is(OdtNames.Text.P) || Is(OdtNames.Text.H))
            {
                var line = new List<(string, SourcePlace)>();
                var apart = new List<OdtElementNode>();

                Said(this, line, apart);
                yield return line;

                foreach (var held in apart)
                    foreach (var inner in held.Lines)
                        yield return inner;

                yield break;
            }

            // What declares styles, says what the document is or tracks what changed holds nothing read as its text.
            if (Is(Office.Styles) || Is(Office.AutomaticStyles) || Is(Office.FontFaceDecls) || Is(Office.MasterStyles) || Is(Office.Meta)
                || Is(Office.Settings) || Is(Office.Scripts) || Is(OdtNames.Text.TrackedChanges))
                yield break;

            foreach (var element in Elements)
                foreach (var line in element.Lines)
                    yield return line;
        }
    }

    /// <summary>What <paramref name="holder"/> draws, into <paramref name="line"/>; what holds paragraphs of its own, into <paramref name="apart"/>.</summary>
    private static void Said(ContentNode holder, List<(string, SourcePlace)> line, List<OdtElementNode> apart)
    {
        foreach (var piece in holder.Children)
        {
            if (piece.IsDerived || piece.Kind == OdtKinds.Tag) continue;

            var at = piece.Offset ?? 0;

            switch (piece.Kind)
            {
                case OdtKinds.Words:
                    for (var letter = 0; letter < piece.Text.Length; letter++) line.Add((piece.Text[letter].ToString(), new SourcePlace(at + letter, 1)));
                    continue;

                case OdtKinds.Gap when piece.Role != Roles.Silent:
                    line.Add((" ", new SourcePlace(at, piece.Width)));
                    continue;

                case OdtKinds.Reference:
                    line.Add((ResolveNames.Spelled(piece), new SourcePlace(at, piece.Width)));
                    continue;
            }

            if (piece is not OdtElementNode element) continue;

            if (element.Is(OdtNames.Text.S)) line.Add((new string(' ', int.TryParse(element[OdtNames.Text.C], out var c) ? Math.Max(c, 1) : 1), new SourcePlace(at, piece.Width)));
            else if (element.Is(OdtNames.Text.Tab)) line.Add(("\t", new SourcePlace(at, piece.Width)));
            else if (element.Is(OdtNames.Text.LineBreak)) line.Add(("\n", new SourcePlace(at, piece.Width)));
            else if (element.Is(OdtNames.Text.Note) || element.Is(Office.Annotation) || Shaped(element.Name)) apart.Add(element);
            else Said(element, line, apart);
        }
    }
}
