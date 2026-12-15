using System.Text;

namespace Nexaflow.Markdown.Ast;

/// <summary>
/// One piece of a document's content: what it is, what it is to whatever holds it, and either the
/// characters it stands for or the pieces it is made of.
///
/// <para>
/// The tree owns the text. There are no offsets stored anywhere — a node knows how wide it is, and an
/// offset is worked out by a walk when somebody asks (<see cref="Placed"/>). That is what makes the
/// source a serialization format rather than the document: a tree that has never been printed is still
/// the whole truth, and an edit that replaces a subtree cannot leave a stale position behind, because
/// there were none to go stale.
/// </para>
/// <para>
/// Immutable, so a subtree can be reused wherever it is moved to rather than copied — which is why
/// rewriting one note in a tune need not reformat the bar it stands in.
/// </para>
/// <para>
/// <see cref="Kind"/> and <see cref="Role"/> are both open strings, deliberately. A shared tree cannot
/// hold an enum of every kind of thing every language has, and it does not need to: nothing in this
/// assembly switches on either, and each language declares its own set of constants. What is shared is
/// the shape — text, parts, width, printing — which is the same for a formula, a tune and a barcode.
/// </para>
/// <para>
/// A language's stages may put a node of its own type in place of one its parser made — a slice that knows its share of
/// the whole, a chart that carries what its front matter asks for. It stands for exactly the characters the node it
/// replaces did, so the tree still prints as what was written and still says where everything is; what it adds is
/// between that language's stages and its builder, and nothing shared reads it. A rewrite of it keeps its type
/// (<see cref="Reshaped"/>), which is what lets a later stage, or the engine putting nested content back, rebuild a node
/// above or around it. Once the builder has laid a tree out, it is finished: nothing rewrites it.
/// </para>
/// </summary>
public class ContentNode
{
    private ContentNode(string kind, string role, string text, ContentList<ContentNode> children, int? offset,
                        string? trouble, object? held = null)
        : this(kind, role, text, null, children, offset, trouble, held) { }

    private ContentNode(string kind, string role, string? text, Stretch? stretch, ContentList<ContentNode> children, int? offset,
                        string? trouble, object? held, bool origin = false)
    {
        this.IsOrigin = origin;
        this.Kind = kind;
        this.Role = role;
        _text = text;
        _uncommon = stretch is null && trouble is null && held is null ? null : new Uncommon(stretch, trouble, held);
        this.Children = children;
        this.Offset = offset;

        // Of a long list of children, asked of what each run of them keeps (ContentFlow), so a piece made again over runs it shares adds up only the runs made again.
        var flow = children.Kept<ContentFlow, ContentFlow>();
        this.Moves = offset is not null || (!origin && flow.Moves);

        // A derived node stands for nothing anybody wrote, so it takes up none of the source. Saying so
        // once, here, is what keeps every piece above it honest: a width is the sum of the widths under
        // it, so a zero here is a zero all the way up.
        if (this.IsDerived) { this.Width = 0; return; }

        this.Width = (stretch?.Length ?? text!.Length) + flow.Width;
    }

    /// <summary>A language's own node, standing for exactly what <paramref name="shape"/> stands for.</summary>
    protected ContentNode(ContentNode shape)
        : this(shape.Kind, shape.Role, shape._text, shape.StretchElsewhere, shape.Children, shape.Offset, shape.Trouble, shape.Held, shape.IsOrigin) { }

    /// <summary>Characters a leaf stands for without holding them: where they are held, and which of them.</summary>
    private readonly record struct Stretch(IContentCharacters Over, int Start, int Length);

    /// <summary>The characters, for a leaf holding them — or, for one standing for a stretch held elsewhere, once something asks.</summary>
    private string? _text;

    /// <summary>The stretch held elsewhere a leaf stands for, or null for one holding its characters.</summary>
    private Stretch? StretchElsewhere => _uncommon?.Stretch;

    /// <summary>
    /// What few pieces carry beyond their kind, role, characters and parts — a stretch held elsewhere, something wrong, something worked out
    /// — held apart, made only for a piece carrying any, so the many that carry none take up none of the room for it.
    /// </summary>
    private readonly Uncommon? _uncommon;

    private sealed record Uncommon(Stretch? Stretch, string? Trouble, object? Held);

    /// <summary>This piece rebuilt with what it says changed, standing for the same characters the same way.</summary>
    private ContentNode Rebuilt(string role, ContentList<ContentNode> children, int? offset, string? trouble) =>
        this.Reshaped(new ContentNode(this.Kind, role, _text, StretchElsewhere, children, offset, trouble, this.Held, this.IsOrigin));

    /// <summary>
    /// What a rewrite of this node makes of <paramref name="shape"/> — this node rebuilt with another role, other parts or
    /// something else to say. A node the parser made is simply that; a language's own type makes another of itself from it,
    /// carrying what it knows.
    /// </summary>
    protected virtual ContentNode Reshaped(ContentNode shape) => shape;

    /// <summary>What this piece is, in its own language's vocabulary.</summary>
    public string Kind { get; }

    /// <summary>What it is to the piece holding it. See <see cref="Roles"/> for the shared ones.</summary>
    public string Role { get; }

    /// <summary>The characters, for a leaf. Empty for anything made of parts.</summary>
    public string Text => _text ??= StretchElsewhere!.Value.Over.Slice(StretchElsewhere.Value.Start, StretchElsewhere.Value.Length);

    /// <summary>
    /// The characters of a leaf, as <see cref="Text"/> gives them, without the leaf keeping them: for one standing for a stretch held
    /// elsewhere, read where they are held each time they are asked for. For what reads a long body once to make something else of it, so
    /// the copy goes once that is made.
    /// </summary>
    public string TextAsRead() => _text ?? StretchElsewhere!.Value.Over.Slice(StretchElsewhere.Value.Start, StretchElsewhere.Value.Length);

    /// <summary>
    /// How many times a leaf's characters hold <paramref name="character"/> — counted where they are held, for a leaf standing for a
    /// stretch held elsewhere, so none of them is copied to count it.
    /// </summary>
    public int TimesHeld(char character)
    {
        var times = 0;
        foreach (var run in this.CharacterRuns()) times += run.Span.Count(character);

        return times;
    }

    /// <summary>
    /// A leaf's characters a run at a time, read where they are held: its own, for a leaf holding them, and for one standing for a
    /// stretch held elsewhere, the runs that stretch is held in — none of them copied.
    /// </summary>
    public IEnumerable<ReadOnlyMemory<char>> CharacterRuns() =>
        StretchElsewhere is { } stretch ? stretch.Over.Chunks(stretch.Start, stretch.Start + stretch.Length) : [this.Text.AsMemory()];

    /// <summary>
    /// A leaf's characters copied into <paramref name="into"/>, as many as the leaf is wide: read where they are held, for a leaf standing for a
    /// stretch held elsewhere, and kept by nothing — for what reads every character of many leaves through one buffer of its own.
    /// </summary>
    public void CopyTo(Span<char> into)
    {
        if (_text is { } text) text.AsSpan().CopyTo(into);
        else if (StretchElsewhere is { } stretch) stretch.Over.CopyTo(stretch.Start, into[..stretch.Length]);
    }

    /// <summary>The parts, in the order they were written.</summary>
    public ContentList<ContentNode> Children { get; }

    /// <summary>How many characters this piece prints as, itself and everything under it.</summary>
    public int Width { get; }

    /// <summary>
    /// Whether moving the reading along makes this piece again (<see cref="FurtherOn"/>): it names a place of its own, or — not being an origin, whose
    /// pieces count from where it stands — something in it does. A piece that does not is the very piece wherever it stands.
    /// </summary>
    public bool Moves { get; }

    /// <summary>
    /// Where this piece begins in the source the parser read it from, or null for one that stands for no source — a piece a
    /// stage worked out, or one read by a parser that does not say yet.
    ///
    /// <para>
    /// A width alone says what a piece prints as, and only in the order it is printed in. This says <em>where</em>, so a stage
    /// may regroup, reorder and share the pieces it was handed and the source still comes out as it was written. A piece that
    /// says nothing follows the one printed before it, which is what a tree of them did before any of them said anything.
    /// A parser says it for what it reads, and a stage that cuts or joins pieces says it for the pieces it makes, from the
    /// ones it was handed.
    /// </para>
    /// </summary>
    public int? Offset { get; }

    /// <summary>
    /// Whether the offsets of the pieces inside this one — down to the next origin inside it — count from where it starts, rather than
    /// from where the origin holding it does. Its own offset counts from the origin holding it.
    ///
    /// <para>
    /// What it buys is how little a move costs. A reading moved along moves only its origins: one saying no offset follows the piece
    /// before it wherever that is and is the same object, and one saying an offset is that number made again — nothing inside either is
    /// rebuilt (<see cref="FurtherOn"/>). Inside one, offsets are what they are anywhere, so a stage regroups and reorders against them,
    /// and a table's cells keep places only the space they stand in explains. A tree with no origin but its top counts from where its
    /// unit starts throughout.
    /// </para>
    /// </summary>
    public bool IsOrigin { get; }

    /// <summary>
    /// This piece as an origin (<see cref="IsOrigin"/>): every offset inside it, down to the next origin, restated as counting from where
    /// it starts rather than from the origin holding it — which its own offset still counts from, and so must say. For a parser, which
    /// reads every piece where the origin holding it counts from and makes it an origin once it is whole.
    /// </summary>
    public ContentNode AsOrigin()
    {
        if (this.IsOrigin) return this;

        var start = this.Offset ?? throw new InvalidOperationException("An origin is made of a piece that says where it starts, so what is inside it can count from there.");
        return this.Reshaped(new ContentNode(this.Kind, this.Role, _text, StretchElsewhere, Rebased(this.Children, start), this.Offset, this.Trouble, this.Held, origin: true));

        static ContentList<ContentNode> Rebased(ContentList<ContentNode> children, int by)
        {
            if (children.Count == 0) return children;

            var made = new ContentNode[children.Count];
            for (var at = 0; at < made.Length; at++)
            {
                var child = children[at];
                var offset = child.Offset is { } stood ? stood - by : (int?)null;
                made[at] = child.IsOrigin
                    ? child.Rebuilt(child.Role, child.Children, offset, child.Trouble)
                    : child.Rebuilt(child.Role, Rebased(child.Children, by), offset, child.Trouble);
            }

            return made;
        }
    }

    /// <summary>
    /// What is wrong with this piece, where anything is — the reason a reader would want a line drawn
    /// under it, and the text of the tooltip that explains itself.
    ///
    /// <para>
    /// Having something to say is what draws the line, rather than what kind of piece it is: a stretch
    /// under the caret is shown rather than read for a reason that is nobody's fault, and nagging about
    /// it while somebody is still typing would be the wrong thing to draw.
    /// </para>
    /// </summary>
    public string? Trouble => _uncommon?.Trouble;

    /// <summary>
    /// Whether it, or anything under it, has something wrong to say (<see cref="Trouble"/>) — asked of the pieces themselves, so nothing is
    /// made to answer it, however much it holds.
    /// </summary>
    public bool HoldsTrouble
    {
        get
        {
            if (this.Trouble is not null) return true;

            foreach (var child in this.Children)
                if (child.HoldsTrouble) return true;

            return false;
        }
    }

    /// <summary>
    /// Whether this piece stands for nothing anybody wrote.
    ///
    /// <para>
    /// This is how a pipeline stage says something the characters do not — what a macro means, which
    /// accidental a note actually prints, which syllable sits under it, that something still has to go
    /// here. All of it is drawn and none of it is source: it takes up none, prints as nothing, and is
    /// nowhere to be found by an offset, which together are what let the tree carry it and still say
    /// exactly what was written.
    /// </para>
    /// </summary>
    public bool IsDerived => this.Role is Roles.Derived or Roles.Supplied || this.Kind == Kinds.Hole;

    /// <summary>Whether this stands for characters rather than for parts.</summary>
    public bool IsLeaf => this.Children.Count == 0;

    /// <summary>
    /// Something a stage worked out that is not text — a picture a name was resolved to, a table a setting was
    /// read into. Null for everything the parser makes, which is everything that stands for characters.
    ///
    /// <para>
    /// Untyped on purpose. What a stage resolves a name <em>to</em> is often a thing this assembly could not
    /// name: an image is a WPF object and nothing here knows about WPF. Whoever hangs it knows what it is, and
    /// so does whoever reads it; this only has to carry it.
    /// </para>
    /// <para>
    /// Only ever on a <see cref="Roles.Derived"/> node, so it takes up no source and the tree still prints as
    /// what it came from.
    /// </para>
    /// </summary>
    public object? Held => _uncommon?.Held;

    /// <summary>A piece holding something worked out that is not text — see <see cref="Held"/>.</summary>
    public static ContentNode Holding(string kind, string role, object held) =>
        new(kind, role, string.Empty, default, null, null, held);

    // ── Making them ─────────────────────────────────────────────────────────

    /// <summary>A piece that stands for characters, beginning where <paramref name="offset"/> says the parser read them.</summary>
    public static ContentNode Leaf(string kind, string text, string role = Roles.Element, string? trouble = null, int? offset = null) =>
        new(kind, role, text, default, offset, trouble);

    /// <summary>A piece made of parts, beginning where <paramref name="offset"/> says the parser read them.</summary>
    public static ContentNode Branch(string kind, ContentList<ContentNode> children, string role = Roles.Element, int? offset = null) =>
        new(kind, role, string.Empty, children, offset, null);

    /// <summary>
    /// A piece made of parts that is an origin (<see cref="IsOrigin"/>): <paramref name="children"/> saying where they stand counting from
    /// where it starts, and it standing where <paramref name="offset"/> says, counting from the origin holding it — or, saying nothing,
    /// following the piece before it. For a parser that reads what is inside a piece counting from where the piece starts.
    /// </summary>
    public static ContentNode OriginBranch(string kind, ContentList<ContentNode> children, string role = Roles.Element, int? offset = null) =>
        new(kind, role, string.Empty, null, children, offset, null, null, origin: true);

    /// <summary>
    /// Characters that are an origin (<see cref="IsOrigin"/>) saying no place of their own: following the piece before them wherever that stands,
    /// and the very piece they were wherever a move takes them, as a piece made of parts that is an origin is. For what stands between pieces
    /// that are origins saying none, so a move leaves every one of them as it was.
    /// </summary>
    public static ContentNode OriginLeaf(string kind, string text, string role = Roles.Element) =>
        new(kind, role, text, null, default, null, null, null, origin: true);

    /// <summary>
    /// A stretch shown as the characters it is written with rather than read, and what is wrong with it
    /// if anything is.
    /// <para>
    /// It prints as exactly what it stands for, which is what lets it replace whatever was there without
    /// the source changing underneath — a piece nobody can read, a construct nothing can draw, or a
    /// stretch somebody is in the middle of typing.
    /// </para>
    /// </summary>
    public static ContentNode Shown(string text, string? trouble = null, string role = Roles.Element, int? offset = null) =>
            new(Kinds.Verbatim, role, text, default, offset, trouble);

        /// <summary>
        /// A piece standing for <paramref name="length"/> of <paramref name="characters"/> from <paramref name="start"/>, without
        /// copying them: as wide as they are from the start, and reading them only when it is printed or its text is asked for. What
        /// stands for characters nothing may ever print — what a long document has not read yet, a body another reading reads.
        /// </summary>
        public static ContentNode Leaf(string kind, IContentCharacters characters, int start, int length, string role = Roles.Element,
                                       int? offset = null) =>
            new(kind, role, null, new Stretch(characters, start, length), default, offset, null, null);

        /// <summary>Whether this is a leaf standing for characters held elsewhere rather than holding them (<see cref="Leaf(string, IContentCharacters, int, int, string, int?)"/>).</summary>
        public bool Stands => StretchElsewhere is not null;

        /// <summary>
        /// The character of a leaf at <paramref name="index"/> — read where it is held, for a leaf standing for characters held elsewhere,
        /// rather than by making the string of all of them.
        /// </summary>
        public char CharacterAt(int index) => _text is { } text ? text[index] : StretchElsewhere is { } stretch ? stretch.Over[stretch.Start + index] : this.Text[index];

    /// <summary>The same piece, meaning something else to whatever holds it.</summary>
    public ContentNode As(string role) =>
        role == this.Role ? this : this.Rebuilt(role, this.Children, this.Offset, this.Trouble);

    /// <summary>The same piece, made of different parts.</summary>
    public ContentNode With(ContentList<ContentNode> children) =>
        this.Rebuilt(this.Role, children, this.Offset, this.Trouble);

    /// <summary>The same piece, made of different parts and standing where <paramref name="offset"/> says.</summary>
    public ContentNode With(ContentList<ContentNode> children, int? offset) =>
        this.Rebuilt(this.Role, children, offset, this.Trouble);

    /// <summary>The same piece, standing for other characters, where <paramref name="offset"/> says.</summary>
    public ContentNode With(string text, int? offset) =>
        this.Reshaped(new ContentNode(this.Kind, this.Role, text, null, this.Children, offset, this.Trouble, this.Held, this.IsOrigin));

    /// <summary>The same piece, with something to say about it.</summary>
    public ContentNode Saying(string? trouble) =>
        trouble == this.Trouble ? this : this.Rebuilt(this.Role, this.Children, this.Offset, trouble);

    /// <summary>
    /// The same reading, and everything under it, read from <paramref name="by"/> characters further on than it says —
    /// or further back, where that is negative.
    ///
    /// <para>
    /// What a reading came to depends on the characters it was read from and not on where those characters stood, so one
    /// kept from last time can be moved along rather than read again. That is what lets a document of a thousand blocks
    /// cost one reading after a keystroke in the first of them, which moved every block below it along.
    /// </para>
    /// <para>
    /// A piece that says nothing is left saying nothing: it follows whatever is printed in front of it, wherever that is. An origin is
    /// moved by its own offset alone, what is inside it counting from it wherever it stands — and one saying nothing is not moved at all.
    /// Only what moves is made again: a piece naming no place of its own, none of whose pieces move, is the very piece it was.
    /// </para>
    /// </summary>
    public ContentNode FurtherOn(int by)
    {
        if (by == 0 || !this.Moves) return this;
        if (this.IsOrigin) return this.Rebuilt(this.Role, this.Children, this.Offset!.Value + by, this.Trouble);

        // Only what moves is made again: a piece naming no place of its own, none of whose pieces move, is itself wherever it stands.
        return this.Rebuilt(this.Role, this.Children.MovedAlong(0, by), this.Offset is { } offset ? offset + by : null, this.Trouble);
    }

    // ── Reading them ────────────────────────────────────────────────────────

    /// <summary>The first part with this role, or null.</summary>
    public ContentNode? Part(string role)
    {
        foreach (var child in this.Children)
            if (child.Role == role) return child;
        return null;
    }

    /// <summary>Every part with this role, in order.</summary>
    public IEnumerable<ContentNode> Parts(string role)
    {
        foreach (var child in this.Children)
            if (child.Role == role) yield return child;
    }

    /// <summary>This piece and everything under it, outermost first.</summary>
    public IEnumerable<ContentNode> SelfAndDescendants()
    {
        // Walked with a stack of its own, in the same order, rather than an iterator for every level — which hands each node
        // up through one iterator for every node above it.
        var waiting = new Stack<ContentNode>();
        waiting.Push(this);

        while (waiting.Count > 0)
        {
            var node = waiting.Pop();
            yield return node;

            for (var at = node.Children.Count - 1; at >= 0; at--) waiting.Push(node.Children[at]);
        }
    }

    /// <summary>Everything under this piece that stands for characters, left to right.</summary>
    public IEnumerable<ContentNode> Leaves()
    {
        if (this.IsDerived) yield break;
        if (this.IsLeaf) { yield return this; yield break; }

        foreach (var child in this.Children)
            foreach (var leaf in child.Leaves())
                yield return leaf;
    }

    // ── Writing them down ───────────────────────────────────────────────────

    /// <summary>What <see cref="Print"/> came to, once it has been asked.</summary>
    private string? _printed;

    /// <summary>
    /// The source this tree stands for — worked out once and kept, since a tree never changes once made: a question asked of
    /// where a piece stands in the document prints what holds it, and the document holds every piece.
    /// </summary>
    public string Print()
    {
        if (this._printed is { } printed) return printed;

        var text = new StringBuilder(this.Width);
        this.PrintTo(text);
        return this._printed = text.ToString();
    }

    /// <summary>
    /// The source this tree stands for, appended to <paramref name="text"/>.
    ///
    /// <para>
    /// The pieces go in the order they were read — by what each says of itself, and a piece that says nothing straight after
    /// the piece it follows in the tree. So a stage may hand back what it was given in any order it likes and the source still
    /// comes out as it was written, and a piece written into a tree still goes in where it was put rather than being stood on
    /// by whatever used to be there. An origin inside it goes in whole, where it says it stands, printed as itself.
    /// </para>
    /// </summary>
    public void PrintTo(StringBuilder text)
    {
        if (this._printed is { } printed)
        {
            text.Append(printed);
            return;
        }

        foreach (var piece in this.Printed())
        {
            if (piece.IsLeaf) piece.AppendTextTo(text);
            else piece.PrintTo(text);
        }
    }

    /// <summary>
    /// The pieces this tree prints as, in the order they print: its leaves, and each origin inside it whole. A piece saying where it was
    /// read from is ordered by that; one saying nothing keeps its place behind whatever came before it, which is what makes an insertion
    /// land where it was put. An origin inside it is ordered by what it says of itself, and what is inside it by what that says of itself.
    /// </summary>
    private List<ContentNode> Printed()
    {
        var pieces = new List<(int At, int Order, ContentNode Piece)>();
        var order = 0;
        var last = int.MinValue;

        Walked(this, top: true);

        pieces.Sort((left, right) => left.At != right.At ? left.At.CompareTo(right.At) : left.Order.CompareTo(right.Order));

        return [.. pieces.Select(piece => piece.Piece)];

        void Walked(ContentNode node, bool top)
        {
            if (node.IsDerived) return;

            if (node.Offset is { } offset) last = offset;

            if (!node.IsLeaf && (top || !node.IsOrigin))
            {
                for (var child = 0; child < node.Children.Count; child++) Walked(node.Children[child], top: false);
                return;
            }

            if (node.Width > 0) pieces.Add((last, order, node));
            order++;
        }
    }

    /// <summary>
    /// Whether this tree prints as <paramref name="text"/>.
    ///
    /// <para>
    /// Asked of every reading before it is handed out, so it is answered without printing anything where it can be: a tree as a
    /// parser hands it out holds its pieces in the order they print, and each is held up against the text where it falls. Only a
    /// tree whose pieces say they stand in some other order is printed whole and compared.
    /// </para>
    /// </summary>
    public bool Prints(string text)
    {
        var last = int.MinValue;
        if (!this.InOrder(ref last)) return string.Equals(this.Print(), text, StringComparison.Ordinal);

        var at = 0;
        return this.Matches(text, ref at) && at == text.Length;
    }

    /// <summary>
    /// Whether this tree prints as the characters of <paramref name="text"/> from <paramref name="start"/> to <paramref name="end"/> — answered as
    /// <see cref="Prints(string)"/> answers, without copying them out of it.
    /// </summary>
    public bool Prints(string text, int start, int end)
    {
        var last = int.MinValue;
        if (!this.InOrder(ref last)) return this.Print().AsSpan().SequenceEqual(text.AsSpan(start, end - start));

        var at = start;
        return this.Matches(text, ref at) && at == end;
    }

    /// <summary>
    /// Whether every piece says it stands no earlier than the piece before it — so the tree prints in the order it holds them — each origin
    /// inside it in order among what holds it and what is inside it in order from its own start.
    /// </summary>
    private bool InOrder(ref int last)
    {
        if (this.IsDerived) return true;

        if (this.Offset is { } offset)
        {
            if (offset < last) return false;
            last = offset;
        }

        var inside = this.IsOrigin ? int.MinValue : last;
        for (var child = 0; child < this.Children.Count; child++)
            if (!this.Children[child].InOrder(ref inside)) return false;

        if (!this.IsOrigin) last = inside;
        return true;
    }

    /// <summary>Whether the pieces under this one, in the order it holds them, are what <paramref name="text"/> says from <paramref name="at"/> on.</summary>
    private bool Matches(string text, ref int at)
    {
        if (this.IsDerived) return true;

        if (this.IsLeaf)
        {
            var length = this.Width;
            if (length > text.Length - at || !this.TextIs(text.AsSpan(at, length))) return false;

            at += length;
            return true;
        }

        for (var child = 0; child < this.Children.Count; child++)
            if (!this.Children[child].Matches(text, ref at)) return false;

        return true;
    }

    /// <summary>A leaf's characters, appended to <paramref name="text"/> where they are held — none of them copied first for a leaf standing for a stretch held elsewhere.</summary>
    private void AppendTextTo(StringBuilder text)
    {
        if (StretchElsewhere is not { } stretch)
        {
            text.Append(_text);
            return;
        }

        foreach (var chunk in stretch.Over.Chunks(stretch.Start, stretch.Start + stretch.Length)) text.Append(chunk.Span);
    }

    /// <summary>
    /// A leaf's characters from <paramref name="from"/> to <paramref name="to"/>, counted from its first, appended to <paramref name="text"/>:
    /// those and no more, read from where its characters are held — never the whole of a long leaf for a few of them.
    /// </summary>
    internal void AppendTextTo(StringBuilder text, int from, int to)
    {
        if (StretchElsewhere is not { } stretch)
        {
            text.Append(_text, from, to - from);
            return;
        }

        foreach (var chunk in stretch.Over.Chunks(stretch.Start + from, stretch.Start + to)) text.Append(chunk.Span);
    }

    /// <summary>Whether a leaf's characters are <paramref name="text"/>, read where they are held.</summary>
    private bool TextIs(ReadOnlySpan<char> text)
    {
        if (StretchElsewhere is not { } stretch) return text.SequenceEqual(_text);
        if (text.Length != stretch.Length) return false;

        var at = 0;

        foreach (var chunk in stretch.Over.Chunks(stretch.Start, stretch.Start + stretch.Length))
        {
            if (!chunk.Span.SequenceEqual(text.Slice(at, chunk.Length))) return false;
            at += chunk.Length;
        }

        return true;
    }

    /// <summary>
    /// Whether this piece's own characters are <paramref name="other"/>'s — known without reading them where both stand for the same
    /// stretch of the same characters, and without copying them where either stands for a stretch held elsewhere.
    /// </summary>
    private bool SameText(ContentNode other)
    {
        if (StretchElsewhere is { } mine && other.StretchElsewhere is { } theirs && ReferenceEquals(mine.Over, theirs.Over)
            && mine.Start == theirs.Start && mine.Length == theirs.Length)
            return true;

        if (StretchElsewhere is null && other.StretchElsewhere is null) return string.Equals(_text, other._text, StringComparison.Ordinal);
        if (StretchElsewhere is null) return other.TextIs(_text);
        if (other.StretchElsewhere is null) return this.TextIs(other._text);

        return string.Equals(this.Text, other.Text, StringComparison.Ordinal);
    }

    // ── Finding out where they landed ───────────────────────────────────────

    /// <summary>
    /// This piece and everything under it, each with where it starts — outermost first, then left to right. A piece that says
    /// where it begins starts there, counted from the origin holding it; one that says nothing follows the piece before it. A derived
    /// node is skipped: it prints nothing, so there is nowhere for it to start.
    /// </summary>
    public IEnumerable<ContentPlace> Placed(int start = 0)
    {
        return Walked(this, start, start - (this.Offset ?? 0));

        static IEnumerable<ContentPlace> Walked(ContentNode node, int stands, int shift)
        {
            if (node.IsDerived) yield break;

            yield return new ContentPlace(node, stands);

            foreach (var (part, begins, counted) in node.PartsPlaced(stands, shift))
                foreach (var place in Walked(part, begins, counted)) yield return place;
        }
    }

    /// <summary>
    /// Each part of this piece with where it starts — this piece starting at <paramref name="stands"/>, its own offset counted from
    /// <paramref name="shift"/> — and where the part's own offset counted from, which is what its parts are placed by in turn. A part saying
    /// where it begins starts there, counted from this piece where it is an origin and from what this piece counted from where it is not;
    /// one saying nothing follows the part before it. The step <see cref="Placed"/> takes at every piece, for a walk that goes only where it
    /// means to — walked without anything made for the walk, since a walk takes it at every piece it passes.
    /// </summary>
    public PartsInPlace PartsPlaced(int stands, int shift) => new(this, this.IsOrigin ? stands : shift, stands);

    /// <summary>
    /// This tree with no origin inside it: every offset restated as counting from where its top counts from, as a tree read with no origin
    /// says them. For what rebuilds a reading against offsets throughout — putting a container's marks back into a body read inside it.
    /// </summary>
    public ContentNode WithoutOrigins() => Restated(this, this.Offset ?? 0, 0);

    /// <summary>
    /// <paramref name="node"/>, standing at <paramref name="stands"/> and its offset counted from <paramref name="shift"/>, with its offset
    /// and every one inside it saying where it stands counted from the top — the same node where that is what it already says.
    /// </summary>
    private static ContentNode Restated(ContentNode node, int stands, int shift)
    {
        if (node.IsDerived) return node;

        var children = node.Children;
        ContentNode[]? made = null;
        var index = 0;

        foreach (var (part, begins, counted) in node.PartsPlaced(stands, shift))
        {
            var again = Restated(part, begins, counted);
            if (made is null && !ReferenceEquals(again, part))
            {
                made = new ContentNode[children.Count];
                for (var before = 0; before < index; before++) made[before] = children[before];
            }

            if (made is not null) made[index] = again;
            index++;
        }

        var offset = node.Offset is null ? (int?)null : stands;
        if (made is null && !node.IsOrigin && offset == node.Offset) return node;

        return node.Reshaped(new ContentNode(node.Kind, node.Role, node._text, node.StretchElsewhere, made ?? children, offset, node.Trouble, node.Held));
    }

    public override string ToString() => $"{this.Kind}[{this.Role}] {this.Print()}";

    /// <summary>
    /// Whether this is the same tree as <paramref name="other"/>: the same shape, made of the same pieces,
    /// each saying the same thing and each read from the same place.
    ///
    /// <para>
    /// Neither of the two comparisons that come for free will do. Reference equality asks whether they are
    /// the same object, which an edit that rebuilds a spine makes false for everything above the change.
    /// Equal printing asks something weaker than it looks: a group and the single thing inside it print
    /// alike and are not the same tree, and telling those two apart is the whole reason an edited tree is
    /// held against what re-reading its source produced.
    /// </para>
    /// <para>
    /// Where a piece was read from is compared, because it is one of the things a piece says. Two trees of the same
    /// shape standing in different places are two readings of two different stretches of a document, and a reading
    /// moved along (<see cref="FurtherOn"/>) is held to being what reading it there would have made.
    /// </para>
    /// <para>
    /// <see cref="Width"/> is deliberately not compared. It follows from the rest, so comparing it could
    /// only ever agree — and a comparison that includes what follows from the answer is a comparison that
    /// can hide a difference in the answer.
    /// </para>
    /// </summary>
    public bool Same(ContentNode? other)
    {
        if (ReferenceEquals(this, other)) return true;

        if (other is null
            || this.GetType() != other.GetType()
            || this.Kind != other.Kind
            || this.Role != other.Role
            || !this.SameText(other)
            || this.Offset != other.Offset
            || this.IsOrigin != other.IsOrigin
            || this.Trouble != other.Trouble
            || this.Children.Count != other.Children.Count) return false;

        for (var i = 0; i < this.Children.Count; i++)
            if (!this.Children[i].Same(other.Children[i])) return false;

        return true;
    }
}

/// <summary>A piece, and where it starts in the source printed from the tree that holds it.</summary>
public readonly record struct ContentPlace(ContentNode Node, int Start)
{
    /// <summary>One past the last character this piece stands for.</summary>
    public int End => this.Start + this.Node.Width;

    /// <summary>Whether this piece covers <paramref name="offset"/>, ends included.</summary>
    public bool Covers(int offset) => offset >= this.Start && offset <= this.End;
}

/// <summary>
/// A piece's parts, each with where it starts and what its own offset counted from (<see cref="ContentNode.PartsPlaced"/>) — <paramref
/// name="inside"/> being what the parts' offsets count from, and <paramref name="first"/> where the first of them follows from.
/// </summary>
public readonly struct PartsInPlace(ContentNode node, int inside, int first)
{
    public Enumerator GetEnumerator() => new(node, inside, first);

    /// <summary>Walks the parts one by one, each placed after the one before.</summary>
    public struct Enumerator(ContentNode node, int inside, int first)
    {
        private int _index = -1;
        private int _at = first;

        public (ContentNode Part, int Start, int Shift) Current { get; private set; }

        public bool MoveNext()
        {
            if (++_index >= node.Children.Count) return false;

            var child = node.Children[_index];
            var begins = child.Offset is { } offset ? offset + inside : _at;
            this.Current = (child, begins, inside);
            _at = begins + child.Width;
            return true;
        }
    }
}
