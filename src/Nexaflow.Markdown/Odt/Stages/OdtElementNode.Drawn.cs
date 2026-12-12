using Nexaflow.Markdown.Ast;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// What an OpenDocument's elements read as, for what reads a document as its words rather than its XML — a search, a copy, a screen reader:
/// each paragraph a line of what it draws, each character standing for where it was written, and what a paragraph holds of its own — a note,
/// a frame, a comment — read after it. A place is counted as the element's own parts count theirs (<see cref="IDrawnWords"/>), each piece
/// placed through the origins it stands in.
/// </summary>
internal sealed partial class OdtElementNode : IDrawnWords
{
    public IEnumerable<IReadOnlyList<(string Says, SourcePlace From)>> Lines => Read(this, this.IsOrigin ? 0 : this.Offset ?? 0, 0);

    /// <summary>The lines <paramref name="element"/> reads as, standing at <paramref name="stands"/>, its offset counted from <paramref name="shift"/>.</summary>
    private static IEnumerable<IReadOnlyList<(string Says, SourcePlace From)>> Read(OdtElementNode element, int stands, int shift)
    {
        if (element.Is(OdtNames.Text.P) || element.Is(OdtNames.Text.H))
        {
            var line = new List<(string, SourcePlace)>();
            var apart = new List<(OdtElementNode, int, int)>();

            Said(element, stands, shift, line, apart);
            yield return line;

            foreach (var (held, at, counted) in apart)
                foreach (var inner in Read(held, at, counted))
                    yield return inner;

            yield break;
        }

        // What declares styles, says what the document is or tracks what changed holds nothing read as its text.
        if (element.Is(Office.Styles) || element.Is(Office.AutomaticStyles) || element.Is(Office.FontFaceDecls) || element.Is(Office.MasterStyles)
            || element.Is(Office.Meta) || element.Is(Office.Settings) || element.Is(Office.Scripts) || element.Is(OdtNames.Text.TrackedChanges))
            yield break;

        foreach (var (child, at, counted) in element.PartsPlaced(stands, shift))
        {
            if (child is not OdtElementNode held || held.IsDerived) continue;

            foreach (var line in Read(held, at, counted))
                yield return line;
        }
    }

    /// <summary>
    /// What <paramref name="holder"/>, standing at <paramref name="stands"/> and counting from <paramref name="shift"/>, draws, into
    /// <paramref name="line"/>; what holds paragraphs of its own, where it stands, into <paramref name="apart"/>.
    /// </summary>
    private static void Said(ContentNode holder, int stands, int shift, List<(string, SourcePlace)> line, List<(OdtElementNode, int, int)> apart)
    {
        foreach (var (piece, at, counted) in holder.PartsPlaced(stands, shift))
        {
            if (piece.IsDerived || piece.Kind == OdtKinds.Tag) continue;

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
            else if (element.Is(OdtNames.Text.Note) || element.Is(Office.Annotation) || Shaped(element.Name)) apart.Add((element, at, counted));
            else Said(element, at, counted, line, apart);
        }
    }
}
