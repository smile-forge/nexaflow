using System.Collections.Frozen;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// Says what every element and attribute is named, by the namespaces in force where it was written — <c>text:p</c> is a paragraph because
/// its prefix is bound to the text namespace, not because it is spelled <c>text</c> — and what each attribute's value reads as, its
/// references read as the characters they spell. Each element becomes the language's own node (<see cref="OdtElementNode"/>), so every
/// stage after it and the builder ask names, never spellings.
/// </summary>
internal sealed class ResolveNames(StageMemory? memory = null) : IAstStage
{
    public string Name => "odt-names";

    public ContentNode Run(ContentNode tree) => tree.With(Within(tree.Children, Scope.Outermost));

    /// <summary>
    /// What <paramref name="tree"/> is named as, told <paramref name="change"/> since the tree named last: what that was named as, but down what the change
    /// reached above the text's blocks, and whatever it made again there named afresh — each by the namespaces in force where it stands.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change) => memory is null
        ? new StagedTree(this.Run(tree), null)
        : memory.Staged(typeof(ResolveNames), tree, change, this.Run, (was, made) =>
            this.Followed(tree.Children, was.Children, made.Children, change!.Children, Scope.Outermost, 0) is { } parts
                ? new StagedTree(tree.With(parts), OdtFollowing.Told(change, made))
                : null);

    /// <summary>
    /// <paramref name="parts"/>, standing <paramref name="depth"/> deep in <paramref name="scope"/>, named as they were — <paramref name="made"/> of
    /// <paramref name="was"/> — but where <paramref name="changes"/> say they changed: what holds the text's blocks followed into, and anything else
    /// the change reached named afresh.
    /// </summary>
    private ContentList<ContentNode>? Followed(ContentList<ContentNode> parts, ContentList<ContentNode> was, ContentList<ContentNode> made,
                                               IReadOnlyList<ChildChange> changes, Scope scope, int depth) =>
        SyntaxChange.Followed(parts, was, made, changes, (_, part, stood, named, within) =>
            part.Kind != OdtKinds.Element || part is OdtElementNode || part.IsDerived ? part
            : within is not null && stood is not null && named is OdtElementNode kept && OdtReading.AboveBlocks(depth) ? this.Followed(part, stood, kept, within, scope, depth)
            : this.Named(part, scope));

    /// <summary>
    /// <paramref name="element"/>, standing <paramref name="depth"/> deep inside <paramref name="outer"/>, named as <paramref name="named"/> was of
    /// <paramref name="stood"/> but for what <paramref name="within"/> says changed among what it holds — its own tag, and so what it declares, the same.
    /// </summary>
    private OdtElementNode? Followed(ContentNode element, ContentNode stood, OdtElementNode named, IReadOnlyList<ChildChange> within, Scope outer, int depth)
    {
        var scope = outer.Declaring(Written(element));
        if (this.Followed(element.Children, stood.Children, named.Children, within, scope, depth + 1) is not { } held) return null;

        var made = OdtElementNode.Of(SyntaxChange.Remade(element, held), named.Name, named.Attributes, element);
        if (element.IsOrigin) OdtKept.Keep(memory, typeof(ResolveNames), element, outer.Said, made);
        return made;
    }

    /// <summary>Every attribute <paramref name="element"/>'s opening tag writes: its name as written, and what its value reads as.</summary>
    private static List<(string Name, string Value)> Written(ContentNode element)
    {
        var written = new List<(string Name, string Value)>();

        if (element.Children.Count > 0 && element.Children[0] is { Kind: OdtKinds.Tag } tag)
            foreach (var attribute in tag.Children)
                if (attribute.Kind == OdtKinds.Attribute && attribute.Part(Roles.Name) is { } name)
                    written.Add((name.Text, Read(attribute.Part(Roles.Body))));

        return written;
    }

    private ContentList<ContentNode> Within(ContentList<ContentNode> parts, Scope scope)
    {
        ContentNode[]? named = null;

        for (var at = 0; at < parts.Count; at++)
        {
            var part = parts[at];
            if (part.Kind != OdtKinds.Element || part is OdtElementNode || part.IsDerived) continue;

            named ??= OdtChildren.Copied(parts);
            named[at] = Named(part, scope);
        }

        return named is null ? parts : named;
    }

    /// <summary>
    /// <paramref name="element"/> named by the namespaces in force where it was written — an origin of the document kept from one reading to the
    /// next while those namespaces are what they were.
    /// </summary>
    private OdtElementNode Named(ContentNode element, Scope outer)
    {
        if (!element.IsOrigin || memory is null) return Resolved(element, outer);

        if (OdtKept.Recalled<OdtElementNode>(memory, typeof(ResolveNames), element, outer.Said) is { } kept) return kept;

        var named = Resolved(element, outer);
        OdtKept.Keep(memory, typeof(ResolveNames), element, outer.Said, named);
        return named;
    }

    private OdtElementNode Resolved(ContentNode element, Scope outer)
    {
        var tag = element.Children.Count > 0 && element.Children[0].Kind == OdtKinds.Tag ? element.Children[0] : null;
        var written = Written(element);
        var scope = outer.Declaring(written);
        var attributes = new Dictionary<OdtName, string>();

        foreach (var (name, value) in written)
        {
            if (name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal)) continue;

            // An attribute with no prefix is in no namespace, whatever the element's default is.
            attributes.TryAdd(name.Contains(':') ? scope.Resolve(name) : new OdtName(string.Empty, name), value);
        }

        var tagName = tag?.Part(Roles.Name)?.Text ?? string.Empty;
        var held = Within(element.Children, scope);

        return OdtElementNode.Of(held.SameArrayAs(element.Children) ? element : element.With(held), scope.ResolveElement(tagName),
                                 attributes.ToFrozenDictionary(), element);
    }

    /// <summary>What an attribute's value reads as: its characters, each reference as the character it spells, its white space as spaces.</summary>
    internal static string Read(ContentNode? value)
    {
        if (value is null) return string.Empty;

        var read = new StringBuilder(value.Width);

        foreach (var piece in value.Children)
        {
            if (piece.Kind == OdtKinds.Reference)
            {
                read.Append(Spelled(piece));
                continue;
            }

            foreach (var c in piece.Text) read.Append(c is '\t' or '\n' or '\r' ? ' ' : c);
        }

        return read.ToString();
    }

    /// <summary>The character a reference spells, as the parser hung it beneath it.</summary>
    internal static string Spelled(ContentNode reference)
    {
        foreach (var part in reference.Children)
            if (part.IsDerived)
                foreach (var held in part.Children)
                    if (held.Held is string spelled) return spelled;

        return string.Empty;
    }

    /// <summary>Which namespace each prefix is bound to, where an element stands.</summary>
    private sealed class Scope
    {
        private readonly Scope? _outer;
        private readonly Dictionary<string, string>? _bound;

        private Scope(Scope? outer, Dictionary<string, string>? bound) => (_outer, _bound) = (outer, bound);

        public static Scope Outermost { get; } = new(null, null);

        /// <summary>This scope, with what <paramref name="attributes"/> declare bound in it — itself, where they declare nothing.</summary>
        public Scope Declaring(List<(string Name, string Value)> attributes)
        {
            Dictionary<string, string>? bound = null;

            foreach (var (name, value) in attributes)
            {
                if (name == "xmlns") (bound ??= [])[string.Empty] = value;
                else if (name.StartsWith("xmlns:", StringComparison.Ordinal)) (bound ??= [])[name[6..]] = value;
            }

            return bound is null ? this : new Scope(this, bound);
        }

        /// <summary>A prefixed name, by the namespace its prefix is bound to — or its prefix alone where nothing binds it.</summary>
        public OdtName Resolve(string written)
        {
            var colon = written.IndexOf(':');
            var prefix = written[..colon];

            return new OdtName(Space(prefix) ?? prefix, written[(colon + 1)..]);
        }

        /// <summary>An element's name: prefixed, or in the default namespace.</summary>
        public OdtName ResolveElement(string written) =>
            written.Contains(':') ? Resolve(written) : new OdtName(Space(string.Empty) ?? string.Empty, written);

        private string? Space(string prefix)
        {
            for (var scope = this; scope is not null; scope = scope._outer)
                if (scope._bound is { } bound && bound.TryGetValue(prefix, out var space)) return space;

            return OdtNames.Bound(prefix);
        }

        /// <summary>
        /// Every namespace bound in this scope, outermost first, as one string — what an element is named by, and so what a name worked out in it is
        /// kept with. Worked out the first time it is asked.
        /// </summary>
        public string Said => _said ??= string.Concat(Bindings());

        private string? _said;

        private IEnumerable<string> Bindings()
        {
            if (_outer is not null)
                foreach (var bound in _outer.Bindings())
                    yield return bound;

            if (_bound is not null)
                foreach (var (prefix, space) in _bound.OrderBy(binding => binding.Key, StringComparer.Ordinal))
                    yield return $"{prefix}={space}\n";
        }
    }
}
