namespace Nexaflow.Markdown.Ast;

/// <summary>
/// What a parser reading a change again asks of a piece's children, answered over the runs they are held in (<see cref="ContentList{T}"/>) so
/// it costs what the change reaches rather than what the piece holds: which child a place in the source falls in, and the children after a
/// change moved along by what it grew.
/// </summary>
internal static class ContentChildren
{
    /// <summary>
    /// <paramref name="children"/> with every one from <paramref name="from"/> on moved along by <paramref name="by"/> (<see cref="ContentNode.FurtherOn"/>):
    /// a child nothing in which names a place (<see cref="ContentNode.Moves"/>) is the very child it was, and a run holding none is passed over whole.
    /// </summary>
    public static ContentList<ContentNode> MovedAlong(this ContentList<ContentNode> children, int from, int by)
    {
        if (by == 0) return children;

        List<(int At, ContentNode Part)>? moving = null;
        children.Where<ContentFlow, ContentFlow>(from, static flow => flow.Moves, (at, child) => (moving ??= []).Add((at, child.FurtherOn(by))));

        return moving is null ? children : children.With(moving);
    }

    /// <summary>
    /// The children of <paramref name="node"/>, standing at <paramref name="stands"/> with offsets counted from <paramref name="shift"/>, each placed
    /// after the one before as <see cref="ContentNode.PartsPlaced"/> places them — from the first ending at <paramref name="reaching"/> or past it,
    /// found by what the runs keep (<see cref="ContentFlow"/>) rather than by placing every child before it — with where each stands among them.
    /// </summary>
    public static PartsReaching PartsPlacedFrom(this ContentNode node, int stands, int shift, int reaching)
    {
        var inside = node.IsOrigin ? stands : shift;
        var children = node.Children;
        var first = children.FirstReaching<ContentFlow, ContentFlow>(flow => flow.EndsFrom(stands, inside) >= reaching);
        var at = first == 0 ? stands : children.KeptBefore<ContentFlow, ContentFlow>(first).EndsFrom(stands, inside);

        return new(children, inside, first, at);
    }
}

/// <summary>A piece's children from one of them on, each placed after the one before, with where each stands among them (<see cref="ContentChildren.PartsPlacedFrom"/>).</summary>
internal readonly struct PartsReaching(ContentList<ContentNode> children, int inside, int first, int at)
{
    public Enumerator GetEnumerator() => new(children, inside, first, at);

    /// <summary>Walks the children one by one from the first, each placed after the one before.</summary>
    public struct Enumerator(ContentList<ContentNode> children, int inside, int first, int at)
    {
        private int _index = first - 1;
        private int _at = at;

        public (ContentNode Part, int Start, int Shift, int Index) Current { get; private set; }

        public bool MoveNext()
        {
            if (++_index >= children.Count) return false;

            var child = children[_index];
            var begins = child.Offset is { } offset ? offset + inside : _at;
            this.Current = (child, begins, inside, _index);
            _at = begins + child.Width;
            return true;
        }
    }
}
