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
    /// What <paramref name="tree"/>'s paragraphs read as, told <paramref name="change"/> since the tree read last: what that read as, but down what the change
    /// reached above the text's blocks, and every block it reached read afresh.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change) => memory is null
        ? new StagedTree(this.Run(tree), null)
        : memory.Staged(typeof(ReadSpaces), tree, change, this.Run, (was, made) =>
            this.Followed(tree, was, made, change!.Children, -1) is { } spaced ? new StagedTree(spaced, OdtFollowing.Told(change, made)) : null);

    /// <summary>
    /// <paramref name="node"/>, standing <paramref name="depth"/> deep, read as <paramref name="made"/> was of <paramref name="was"/> but where
    /// <paramref name="changes"/> say what it holds changed: what holds the text's blocks followed into, and every other piece the change reached read afresh.
    /// </summary>
    private ContentNode? Followed(ContentNode node, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> changes, int depth)
    {
        var children = SyntaxChange.Followed(node.Children, was.Children, made.Children, changes, (_, child, stood, kept, within) =>
            child.IsDerived || child.IsLeaf ? child
            : within is not null && stood is not null && kept is not null && OdtReading.AboveBlocks(depth + 1) && !(child is OdtElementNode paragraph && (paragraph.Is(Text.P) || paragraph.Is(Text.H)))
                ? this.Followed(child, stood, kept, within, depth + 1)
                : this.Rebuilt(child));

        if (children is null) return null;

        var spaced = SyntaxChange.Remade(node, children);
        if (node.IsOrigin) OdtKept.Keep(memory, typeof(ReadSpaces), node, null, spaced);
        return spaced;
    }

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

            made ??= OdtChildren.Copied(node.Children);
            made[at] = rebuilt;
        }

        return made is null ? node : node.With(made);
    }

    /// <summary>One paragraph's characters read in order, and what each run of them is cut into.</summary>
    private sealed class Reading
    {
        /// <summary>
        /// Every run read, in the order it was read, with what it was cut into — handed out in the same order as the paragraph is rebuilt
        /// (<see cref="Rebuild"/>), which meets the runs as reading them did.
        /// </summary>
        private readonly List<(ContentNode Run, List<ContentNode> Pieces)> _cuts = [];

        /// <summary>How many of the runs cut the rebuilding has put in place.</summary>
        private int _placed;

        /// <summary>Whether what was drawn last is a space — or nothing has been drawn yet — so white space now draws nothing.</summary>
        private bool _afterSpace = true;

        /// <summary>The last space drawn and nothing drawn after it: which run read it was cut from, and where among that run's pieces.</summary>
        private (int Cut, int Piece)? _trailing;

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
            var cut = _cuts.Count;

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
                if (draws) _trailing = (cut, pieces.Count - 1);

                _afterSpace = true;
                at = end;
            }

            Flush(text.Length, trailingSpace: false);
            _cuts.Add((run, pieces));

            // The words before here, as one piece — and, where they end in the space written after them, that space as the one trailing.
            void Flush(int to, bool trailingSpace)
            {
                if (words < 0) return;

                pieces.Add(ContentNode.Leaf(OdtKinds.Words, text[words..to], Roles.Element, offset: start + words));
                _trailing = trailingSpace ? (cut, pieces.Count - 1) : null;
                words = -1;
            }
        }

        private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r';

        /// <summary>The paragraph has ended: a space drawn last draws nothing after all.</summary>
        public void Ended()
        {
            if (_trailing is not { } trailing) return;

            var pieces = _cuts[trailing.Cut].Pieces;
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

        /// <summary>
        /// <paramref name="node"/> with each run read in it standing as the pieces it was cut into — and its own flows read on their own. Walks what reading
        /// walked, in the same order, so the runs it meets are the runs read, one after another.
        /// </summary>
        public ContentNode Rebuild(ContentNode node)
        {
            List<ContentNode>? made = null;

            for (var at = 0; at < node.Children.Count; at++)
            {
                var child = node.Children[at];
                IReadOnlyList<ContentNode>? cut = null;
                var rebuilt = child;

                if (child.IsDerived || child.Kind == OdtKinds.Tag) { }
                else if (child is OdtElementNode element)
                {
                    if (Apart(element)) rebuilt = Held(child);
                    else if (!(element.Is(Text.S) || element.Is(Text.Tab) || element.Is(Text.LineBreak))) rebuilt = Rebuild(child);
                }
                else if (child.Kind == OdtKinds.Text && _placed < _cuts.Count && ReferenceEquals(_cuts[_placed].Run, child))
                {
                    cut = _cuts[_placed++].Pieces;
                }

                if (made is null && (cut is not null || !ReferenceEquals(rebuilt, child)))
                {
                    made = new List<ContentNode>(node.Children.Count + (cut?.Count ?? 0));
                    for (var before = 0; before < at; before++) made.Add(node.Children[before]);
                }

                if (made is null) continue;

                if (cut is not null) made.AddRange(cut);
                else made.Add(rebuilt);
            }

            return made is null ? node : node.With(made);
        }
    }
}
