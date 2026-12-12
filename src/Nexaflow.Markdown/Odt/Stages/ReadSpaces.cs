using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// Says which of a paragraph's spaces it draws, as ODF says white space in a paragraph is read: a run of spaces, tabs and line ends is one
/// space, none at all at the start of the paragraph, after another space or at its end — what a writer means by more is written as
/// <c>text:s</c>, <c>text:tab</c> and <c>text:line-break</c>. Each run of a paragraph's characters is cut into what it draws as written
/// (<see cref="OdtKinds.Words"/>) and the white space that draws one space or nothing (<see cref="OdtKinds.Gap"/>), each standing for the
/// characters it was cut from.
/// </summary>
internal sealed class ReadSpaces(StageMemory? memory = null) : IAstStage
{
    public string Name => "odt-spaces";

    public ContentNode Run(ContentNode tree) => Rebuilt(tree);

    /// <summary>
    /// <paramref name="node"/> with every paragraph in it read, each paragraph reading its own spaces — an origin of the document kept from one
    /// reading to the next while it is the very piece it was.
    /// </summary>
    private ContentNode Rebuilt(ContentNode node)
    {
        if (!node.IsOrigin || memory is null) return Spaced(node);

        if (OdtKept.Recalled<ContentNode>(memory, typeof(ReadSpaces), node, null) is { } kept) return kept;

        var spaced = Spaced(node);
        OdtKept.Keep(memory, typeof(ReadSpaces), node, null, spaced);
        return spaced;
    }

    private ContentNode Spaced(ContentNode node) => Paragraph(node) ?? Children(node, Rebuilt);

    /// <summary><paramref name="node"/> with every paragraph in it read, nothing kept: what a paragraph holds of its own, which is never an origin.</summary>
    private static ContentNode Held(ContentNode node) => Paragraph(node) ?? Children(node, Held);

    /// <summary><paramref name="node"/> read for its spaces where it is a paragraph, or null where it is not one.</summary>
    private static ContentNode? Paragraph(ContentNode node)
    {
        if (node is not OdtElementNode paragraph || !(paragraph.Is(Text.P) || paragraph.Is(Text.H))) return null;

        var reading = new Reading();
        reading.Read(paragraph);
        reading.Ended();

        return reading.Rebuild(paragraph);
    }

    private static ContentNode Children(ContentNode node, Func<ContentNode, ContentNode> each)
    {
        ContentNode[]? made = null;

        for (var at = 0; at < node.Children.Count; at++)
        {
            var child = node.Children[at];
            if (child.IsDerived || child.IsLeaf) continue;

            var rebuilt = each(child);
            if (ReferenceEquals(rebuilt, child)) continue;

            made ??= [.. node.Children];
            made[at] = rebuilt;
        }

        return made is null ? node : node.With(made);
    }

    /// <summary>One paragraph's characters read in order, and what each run of them is cut into.</summary>
    private sealed class Reading
    {
        private readonly Dictionary<ContentNode, List<ContentNode>> _cut = new(ReferenceEqualityComparer.Instance);

        /// <summary>Whether what was drawn last is a space — or nothing has been drawn yet — so white space now draws nothing.</summary>
        private bool _afterSpace = true;

        /// <summary>The last space drawn and nothing drawn after it: the run it was cut from, and where among that run's pieces.</summary>
        private (ContentNode Run, int Piece)? _trailing;

        public void Read(ContentNode node)
        {
            foreach (var child in node.Children)
            {
                if (child.IsDerived || child.Kind == OdtKinds.Tag) continue;

                switch (child)
                {
                    case OdtElementNode element when Apart(element):
                        // A flow of its own, read by its own paragraphs; standing in the line, it is something drawn.
                        Drawn();
                        continue;

                    case OdtElementNode element when element.Is(Text.S) || element.Is(Text.Tab) || element.Is(Text.LineBreak):
                        Drawn();
                        continue;

                    case OdtElementNode element:
                        Read(element);
                        continue;
                }

                if (child.Kind == OdtKinds.Text) Characters(child);
                else if (child.Kind is OdtKinds.Reference or OdtKinds.CData) Drawn();
            }
        }

        /// <summary>What stands in a paragraph's line and holds paragraphs of its own: a note, a frame or a shape, a comment, a ruby's words.</summary>
        private static bool Apart(OdtElementNode element) =>
            element.Is(Text.Note) || element.Is(Office.Annotation) || element.Is(Text.RubyText) || Shaped(element.Name);


        private void Drawn()
        {
            _afterSpace = false;
            _trailing = null;
        }

        /// <summary>A run of characters cut into words drawn as written and white space drawn as one space or nothing.</summary>
        private void Characters(ContentNode run)
        {
            var text = run.Text;
            var start = run.Offset;
            var pieces = new List<ContentNode>();
            var words = -1;

            for (var at = 0; at < text.Length;)
            {
                if (!IsSpace(text[at]))
                {
                    if (words < 0) words = at;
                    at++;
                    _afterSpace = false;
                    _trailing = null;
                    continue;
                }

                var end = at;
                while (end < text.Length && IsSpace(text[end])) end++;

                // One space after something drawn is a space written as itself, part of the words either side of it.
                if (!_afterSpace && end - at == 1 && text[at] == ' ')
                {
                    if (words < 0) words = at;
                    _afterSpace = true;
                    at = end;
                    Flush(end, trailingSpace: true);
                    continue;
                }

                Flush(at, trailingSpace: false);

                var draws = !_afterSpace;
                pieces.Add(ContentNode.Leaf(OdtKinds.Gap, text[at..end], draws ? Roles.Element : Roles.Silent, offset: start + at));
                if (draws) _trailing = (run, pieces.Count - 1);

                _afterSpace = true;
                at = end;
            }

            Flush(text.Length, trailingSpace: false);
            _cut[run] = pieces;

            // The words before here, as one piece — and, where they end in the space written after them, that space as the one trailing.
            void Flush(int to, bool trailingSpace)
            {
                if (words < 0) return;

                pieces.Add(ContentNode.Leaf(OdtKinds.Words, text[words..to], Roles.Element, offset: start + words));
                _trailing = trailingSpace ? (run, pieces.Count - 1) : null;
                words = -1;
            }
        }

        private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r';

        /// <summary>The paragraph has ended: a space drawn last draws nothing after all.</summary>
        public void Ended()
        {
            if (_trailing is not { } trailing) return;

            var pieces = _cut[trailing.Run];
            var last = pieces[trailing.Piece];

            if (last.Kind == OdtKinds.Gap)
            {
                pieces[trailing.Piece] = last.As(Roles.Silent);
                return;
            }

            // Words ending in the space written after them: the space cut off them, drawing nothing.
            var text = last.Text;
            pieces[trailing.Piece] = ContentNode.Leaf(OdtKinds.Words, text[..^1], Roles.Element, offset: last.Offset);
            pieces.Insert(trailing.Piece + 1, ContentNode.Leaf(OdtKinds.Gap, " ", Roles.Silent, offset: last.Offset + text.Length - 1));

            if (text.Length == 1) pieces.RemoveAt(trailing.Piece);
        }

        /// <summary><paramref name="node"/> with each run read in it standing as the pieces it was cut into — and its own flows read on their own.</summary>
        public ContentNode Rebuild(ContentNode node)
        {
            List<ContentNode>? made = null;

            for (var at = 0; at < node.Children.Count; at++)
            {
                var child = node.Children[at];

                if (_cut.TryGetValue(child, out var pieces))
                {
                    made ??= [.. node.Children.Take(at)];
                    made.AddRange(pieces);
                    continue;
                }

                var rebuilt = child is OdtElementNode element && Apart(element) ? Held(child)
                    : child.IsDerived || child.IsLeaf ? child
                    : Rebuild(child);

                if (made is not null) made.Add(rebuilt);
                else if (!ReferenceEquals(rebuilt, child))
                {
                    made = [.. node.Children.Take(at)];
                    made.Add(rebuilt);
                }
            }

            return made is null ? node : node.With(made);
        }
    }
}
