using System.Globalization;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The logical structure (14.7) of the documents whose pages are inserted, joined into this one's: one tree — this document's, or where
/// it has none, the first inserted's — holding every document's elements.
/// <para>
/// <strong>Each document's top elements are placed among this one's by page.</strong> Where this document's tree holds one element
/// alone that groups the rest — its document, a part, a section — they go inside it; otherwise at the root. Each document's parent tree keys are moved past the keys
/// of those before it, with what names them — its pages, annotations and forms.
/// </para>
/// <para>
/// <strong>What clashes is given apart.</strong> A role mapped other than this tree maps it, a class this tree names already, an ID
/// this tree gives already, is given a name of its own, and every element of the document inserted naming it names that. Its top
/// elements say their language where it differs from this document's. A page of a document with no structure of its own names no
/// key, so none of its content is taken for this one's.
/// </para>
/// <para>
/// <strong>A picture made a page of its own is a figure.</strong> In a tagged document its content is marked as one, and its element,
/// described as the picture is, placed among the rest by its page.
/// </para>
/// </summary>
internal sealed class PdfStructureJoin
{
    /// <summary>How deep elements are read under one another: past any real document's structure.</summary>
    private const int Deepest = 256;

    /// <summary>The lists a tree's root holds that join: its namespaces, pronunciation lexicons and associated files.</summary>
    private static readonly string[] Listed = ["Namespaces", "PronunciationLexicon", "AF"];

    /// <summary>The flags of a document's marking (14.7.1) any of the documents joined raises.</summary>
    private static readonly string[] Flags = ["Suspects", "UserProperties"];

    /// <summary>The standard roles that group others rather than being content of their own (14.8.4.4): what is joined goes inside the one a tree holds alone.</summary>
    private static readonly string[] Grouping = ["Document", "DocumentFragment", "Part", "Art", "Sect", "Div", "NonStruct", "Private"];

    private readonly PdfCarrying _carrying;
    private readonly Dictionary<string, string> _roles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _classes = new(StringComparer.Ordinal);
    private readonly List<(string Key, string Written, string Value)> _ids = [];
    private readonly HashSet<string> _idsTaken = new(StringComparer.Ordinal);
    private readonly SortedDictionary<int, string> _parents = [];
    private readonly Dictionary<string, List<string>> _listed = new(StringComparer.Ordinal);
    private readonly List<(string Text, int? Page)> _joined = [];
    private int _next;

    private PdfStructureJoin(PdfCarrying carrying) => _carrying = carrying;

    /// <summary>
    /// Joins into this document's structure that of every document <paramref name="carrying"/> inserts, and makes each picture it makes a
    /// page of its own a figure of it — none, in a document left untagged.
    /// </summary>
    public static void Join(PdfCarrying carrying)
    {
        if (carrying.Root is not { } catalog) return;

        var pictures = carrying.Pages.Where(static page => page.Picture is not null).ToList();
        if (carrying.Inserted.Count == 0 && pictures.Count == 0) return;

        var trees = new List<(PdfInsertedDocument Source, long Number, ContentNode Tree)>();
        foreach (var source in carrying.Inserted)
        {
            if (PdfValues.Reference(PdfValues.Entry(source.Catalog, "StructTreeRoot")) is { } number && source.Body(number) is { Kind: PdfKinds.Dictionary } tree)
                trees.Add((source, number, tree));
            else
                Unkeyed(carrying, source);
        }

        if (carrying.Tagged) new PdfStructureJoin(carrying).Join(catalog, trees, pictures);
    }

    private void Join(long catalog, List<(PdfInsertedDocument Source, long Number, ContentNode Tree)> trees, List<PdfNewPage> pictures)
    {
        // The tree joined into: this document's, or where it has none, the first inserted's.
        var (lookup, target, tree, adopted) = PdfValues.Reference(PdfValues.Entry(_carrying.Catalog, "StructTreeRoot")) is { } ours
                                              && _carrying.Body(ours) is { Kind: PdfKinds.Dictionary } held
            ? (_carrying.Lookup, ours, held, (PdfInsertedDocument?)null)
            : (trees[0].Source.Lookup, trees[0].Number, trees[0].Tree, trees[0].Source);

        if (adopted is not null)
        {
            trees.RemoveAt(0);
            _carrying.Edit.Set(catalog, "StructTreeRoot", PdfWritten.Reference(target));
        }

        Read(lookup, tree);

        // Where this document's tree holds one element grouping the rest, what is joined goes inside it.
        var top = lookup.Items(PdfValues.Entry(tree, "K"));
        var container = adopted is null && top is [var only] && PdfValues.Reference(only) is { } element && lookup.Resolved(only) is { Kind: PdfKinds.Dictionary } said && Groups(lookup, tree, said)
            ? (Number: element, Element: said)
            : ((long Number, ContentNode Element)?)null;
        var parent = container?.Number ?? target;
        var placed = (container is { } inside ? lookup.Items(PdfValues.Entry(inside.Element, "K")) : top)
            .Select(kid => (Text: kid.Print(), Page: Earliest(lookup, kid, PdfValues.Reference(PdfValues.Entry(container?.Element, "Pg")), 0, [])))
            .ToList();

        var language = PdfValues.Text(_carrying.Lookup.Entry(_carrying.Catalog, "Lang")) ?? PdfValues.Text(adopted?.Lookup.Entry(adopted.Catalog, "Lang"));
        foreach (var (source, number, joined) in trees)
        {
            Join(source, joined, parent, language);
            _carrying.LetGo(source, PdfValues.Entry(joined, "ParentTree"));
            _carrying.LetGo(source, PdfValues.Entry(joined, "IDTree"));
            _carrying.LetGo(source, PdfValues.Entry(joined, "RoleMap"));
            _carrying.LetGo(source, PdfValues.Entry(joined, "ClassMap"));
            _carrying.Edit.Remove(number);
        }

        foreach (var page in pictures) Figure(page, parent);

        var kids = PdfByPage.Interleaved(placed, _joined, static kid => kid.Page);
        _carrying.Rewrite(parent, "K", PdfWritten.Array(kids.Select(static kid => kid.Text)));
        Write(lookup, target, tree);
        Mark(catalog, adopted, trees);
    }

    /// <summary>Picture page <paramref name="page"/> made a figure under <paramref name="parent"/>: its element, described as the picture is, and its key in the parent tree.</summary>
    private void Figure(PdfNewPage page, long parent)
    {
        var entries = new List<(string Key, string Value)>
        {
            ("Type", "/StructElem"),
            ("S", PdfWritten.Name(PdfPictures.Role)),
            ("P", PdfWritten.Reference(parent)),
            ("Pg", PdfWritten.Reference(page.Number)),
            ("K", "0"),
        };
        if (page.Picture?.Description is { } description) entries.Add(("Alt", PdfWritten.Text(description)));

        var element = _carrying.Edit.Add(PdfWritten.Dictionary(entries));
        var key = _next++;
        _parents[key] = PdfWritten.Array([PdfWritten.Reference(element)]);
        page.Entries["StructParents"] = key.ToString(CultureInfo.InvariantCulture);
        _joined.Add((PdfWritten.Reference(element), page.At));
    }

    /// <summary>Whether <paramref name="element"/> of a tree <paramref name="tree"/> has a role that groups others, as the tree maps its roles.</summary>
    private static bool Groups(PdfLookup lookup, ContentNode tree, ContentNode element)
    {
        var map = lookup.Entry(tree, "RoleMap");
        var role = PdfValues.Name(lookup.Resolved(PdfValues.Entry(element, "S")));
        for (var hops = 0; role is not null && hops < 8; hops++)
        {
            if (Grouping.Contains(role, StringComparer.Ordinal)) return true;
            role = PdfValues.Name(lookup.Resolved(PdfValues.Entry(map, role)));
        }

        return false;
    }

    /// <summary>What the tree joined into says of its keys, roles, classes, IDs and lists, as <paramref name="lookup"/> reads its document.</summary>
    private void Read(PdfLookup lookup, ContentNode tree)
    {
        foreach (var (role, value) in PdfValues.Entries(lookup.Entry(tree, "RoleMap"))) _roles[role] = value.Print();
        foreach (var (name, value) in PdfValues.Entries(lookup.Entry(tree, "ClassMap"))) _classes[name] = value.Print();

        foreach (var (key, written, value) in lookup.NameTree(PdfValues.Entry(tree, "IDTree")))
        {
            _idsTaken.Add(key);
            _ids.Add((key, written.Print(), value.Print()));
        }

        var parents = lookup.NumberTree(PdfValues.Entry(tree, "ParentTree"));
        foreach (var (key, value) in parents) _parents[key] = value.Print();
        _next = Math.Max(Next(lookup, tree, parents), 0);

        foreach (var key in Listed) _listed[key] = [.. lookup.Items(PdfValues.Entry(tree, key)).Select(static item => item.Print())];
    }

    /// <summary>
    /// Joins inserted <paramref name="source"/>'s tree <paramref name="tree"/>: its keys moved past those given, what clashes given apart,
    /// its top elements placed under <paramref name="parent"/> and saying their language where it differs from <paramref name="language"/>.
    /// </summary>
    private void Join(PdfInsertedDocument source, ContentNode tree, long parent, string? language)
    {
        var lookup = source.Lookup;

        var parents = lookup.NumberTree(PdfValues.Entry(tree, "ParentTree"));
        var offset = _next;
        _next = offset + Next(lookup, tree, parents);
        foreach (var (key, value) in parents) _parents[key + offset] = value.Print();
        if (offset != 0) Keyed(source, offset);

        var roles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (role, value) in PdfValues.Entries(lookup.Entry(tree, "RoleMap")))
        {
            var said = value.Print();
            if (!_roles.TryGetValue(role, out var mapped)) _roles[role] = said;
            else if (mapped != said) _roles[roles[role] = Apart(role, _roles.Keys)] = said;
        }

        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in PdfValues.Entries(lookup.Entry(tree, "ClassMap")))
        {
            var apart = _classes.ContainsKey(name) ? Apart(name, _classes.Keys) : name;
            _classes[apart] = value.Print();
            if (apart != name) classes[name] = apart;
        }

        if (roles.Count > 0 || classes.Count > 0)
        {
            var seen = new HashSet<long>();
            foreach (var kid in lookup.Items(PdfValues.Entry(tree, "K"))) Rename(source, kid, roles, classes, 0, seen);
        }

        foreach (var (key, written, value) in lookup.NameTree(PdfValues.Entry(tree, "IDTree")))
        {
            var apart = PdfWritten.Apart(key, _idsTaken);
            if (apart != key && PdfValues.Reference(value) is { } element) _carrying.Edit.Set(element, "ID", PdfWritten.Text(apart));
            _ids.Add((apart, apart == key ? written.Print() : PdfWritten.Text(apart), value.Print()));
        }

        var theirs = PdfValues.Text(lookup.Entry(source.Catalog, "Lang"));
        foreach (var kid in lookup.Items(PdfValues.Entry(tree, "K")))
        {
            _joined.Add((kid.Print(), Earliest(lookup, kid, null, 0, [])));
            if (PdfValues.Reference(kid) is not { } element || lookup.Resolved(kid) is not { Kind: PdfKinds.Dictionary } said) continue;

            _carrying.Edit.Set(element, "P", PdfWritten.Reference(parent));
            if (theirs is not null && theirs != language && PdfValues.Entry(said, "Lang") is null) _carrying.Edit.Set(element, "Lang", PdfWritten.Text(theirs));
        }

        foreach (var key in Listed) _listed[key].AddRange(lookup.Items(PdfValues.Entry(tree, key)).Select(static item => item.Print()));
    }

    /// <summary>The tree joined into, written: its elements, keys, roles, classes, IDs and lists, as one.</summary>
    private void Write(PdfLookup lookup, long target, ContentNode tree)
    {
        foreach (var key in new[] { "ParentTree", "IDTree" })
            foreach (var node in lookup.TreeNodes(PdfValues.Entry(tree, key)))
                _carrying.Edit.Remove(node);

        var numbers = _parents.SelectMany(static entry => new[] { entry.Key.ToString(CultureInfo.InvariantCulture), entry.Value });
        _carrying.Rewrite(target, "ParentTree", PdfWritten.Dictionary([("Nums", PdfWritten.Array(numbers))]));
        _carrying.Rewrite(target, "ParentTreeNextKey", _next.ToString(CultureInfo.InvariantCulture));

        if (_roles.Count > 0) _carrying.Rewrite(target, "RoleMap", PdfWritten.Dictionary(_roles.Select(static role => (role.Key, role.Value))));
        if (_classes.Count > 0) _carrying.Rewrite(target, "ClassMap", PdfWritten.Dictionary(_classes.Select(static name => (name.Key, name.Value))));

        if (_ids.Count > 0)
        {
            var ids = _ids.OrderBy(static id => id.Key, StringComparer.Ordinal).SelectMany(static id => new[] { id.Written, id.Value });
            _carrying.Rewrite(target, "IDTree", PdfWritten.Dictionary([("Names", PdfWritten.Array(ids))]));
        }

        foreach (var (key, items) in _listed)
            if (items.Count > 0)
                _carrying.Rewrite(target, key, PdfWritten.Array(items.Distinct(StringComparer.Ordinal)));
    }

    /// <summary>The document marked as tagged (14.7.1), with each flag any document joined raises raised.</summary>
    private void Mark(long catalog, PdfInsertedDocument? adopted, List<(PdfInsertedDocument Source, long Number, ContentNode Tree)> trees)
    {
        var marks = new List<(PdfLookup Lookup, ContentNode? Catalog)> { (_carrying.Lookup, _carrying.Catalog) };
        if (adopted is not null) marks.Add((adopted.Lookup, adopted.Catalog));
        marks.AddRange(trees.Select(static tree => (tree.Source.Lookup, tree.Source.Catalog)));

        var sets = new Dictionary<string, string?>(StringComparer.Ordinal) { ["Marked"] = "true" };
        foreach (var flag in Flags)
            if (marks.Any(mark => PdfValues.Boolean(mark.Lookup.Entry(mark.Lookup.Entry(mark.Catalog, "MarkInfo"), flag)) is true))
                sets[flag] = "true";

        if (PdfValues.Entry(_carrying.Catalog, "MarkInfo") is null) _carrying.Edit.Set(catalog, "MarkInfo", PdfWritten.Dictionary(sets.Select(static set => (set.Key, set.Value!))));
        else _carrying.RewriteIn(catalog, "MarkInfo", sets);
    }

    /// <summary>Each element at or under <paramref name="kid"/> of inserted <paramref name="source"/> naming its role and classes as they are given apart.</summary>
    private void Rename(PdfInsertedDocument source, ContentNode kid, Dictionary<string, string> roles, Dictionary<string, string> classes, int depth, HashSet<long> seen)
    {
        if (PdfValues.Reference(kid) is not { } element || !seen.Add(element) || depth > Deepest) return;
        if (source.Lookup.Resolved(kid) is not { Kind: PdfKinds.Dictionary } said || PdfValues.Name(source.Lookup.Resolved(PdfValues.Entry(said, "Type"))) is "MCR" or "OBJR") return;

        if (PdfValues.Name(source.Lookup.Resolved(PdfValues.Entry(said, "S"))) is { } role && roles.TryGetValue(role, out var renamed))
            _carrying.Edit.Set(element, "S", PdfWritten.Name(renamed));

        var named = source.Lookup.Resolved(PdfValues.Entry(said, "C"));
        if (named?.Kind == PdfKinds.Name && classes.TryGetValue(PdfValues.Name(named)!, out var apart))
            _carrying.Edit.Set(element, "C", PdfWritten.Name(apart));
        else if (named?.Kind == PdfKinds.Array && PdfValues.Items(named).Any(item => PdfValues.Name(item) is { } name && classes.ContainsKey(name)))
            _carrying.Edit.Set(element, "C", PdfWritten.Array(PdfValues.Items(named).Select(item => PdfValues.Name(item) is { } name && classes.TryGetValue(name, out var given) ? PdfWritten.Name(given) : item.Print())));

        foreach (var child in source.Lookup.Items(PdfValues.Entry(said, "K"))) Rename(source, child, roles, classes, depth + 1, seen);
    }

    /// <summary>The earliest page, as the pages now stand, whose content <paramref name="kid"/> — of a document <paramref name="lookup"/> reads, on <paramref name="page"/> where it says none — holds.</summary>
    private int? Earliest(PdfLookup lookup, ContentNode kid, long? page, int depth, HashSet<long> seen)
    {
        if (PdfValues.Number(kid) is not null) return _carrying.Now(page);
        if (lookup.Resolved(kid) is not { Kind: PdfKinds.Dictionary } said) return null;

        var on = PdfValues.Reference(PdfValues.Entry(said, "Pg")) ?? page;
        if (PdfValues.Name(lookup.Resolved(PdfValues.Entry(said, "Type"))) is "MCR" or "OBJR") return _carrying.Now(on);
        if ((PdfValues.Reference(kid) is { } element && !seen.Add(element)) || depth > Deepest) return null;

        int? earliest = null;
        foreach (var child in lookup.Items(PdfValues.Entry(said, "K"))) earliest = PdfByPage.Earliest(earliest, Earliest(lookup, child, on, depth + 1, seen));
        return earliest ?? _carrying.Now(on);
    }

    /// <summary>Every page, annotation and form of inserted <paramref name="source"/> naming its key in the parent tree <paramref name="by"/> on.</summary>
    private void Keyed(PdfInsertedDocument source, int by)
    {
        foreach (var (number, said) in Objects(source))
            foreach (var key in new[] { "StructParents", "StructParent" })
                if (PdfValues.Number(source.Lookup.Resolved(PdfValues.Entry(said, key))) is { } at)
                    _carrying.Edit.Set(number, key, ((int)at + by).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Every page, annotation and form of inserted <paramref name="source"/>, which has no structure, naming no key in a parent tree.</summary>
    private static void Unkeyed(PdfCarrying carrying, PdfInsertedDocument source)
    {
        foreach (var (number, said) in Objects(source))
            foreach (var key in new[] { "StructParents", "StructParent" })
                if (PdfValues.Entry(said, key) is not null)
                    carrying.Edit.Set(number, key, null);
    }

    /// <summary>Every object of inserted <paramref name="source"/> held as a dictionary, or a stream's, with its number.</summary>
    private static IEnumerable<(long Number, ContentNode Said)> Objects(PdfInsertedDocument source) =>
        source.Shared.Concat(source.PageObjects.SelectMany(static page => page))
            .Select(static written => (Number: PdfInsertedDocument.Number(written), Said: written.Part(Roles.Body)))
            .Where(static pair => pair.Number is not null && pair.Said is { Kind: PdfKinds.Dictionary })
            .Select(static pair => (pair.Number!.Value, pair.Said!));

    /// <summary>The key a tree's parent tree gives next: past the last it gives, or what it says, whichever is further.</summary>
    private static int Next(PdfLookup lookup, ContentNode tree, List<(int Key, ContentNode Value)> parents)
    {
        var declared = PdfValues.Number(lookup.Resolved(PdfValues.Entry(tree, "ParentTreeNextKey"))) is { } next ? (int)next : 0;
        return Math.Max(declared, parents.Count > 0 ? parents[^1].Key + 1 : 0);
    }

    /// <summary><paramref name="name"/> with <c>_2</c>, <c>_3</c> or on, apart from every name <paramref name="taken"/> holds.</summary>
    private static string Apart(string name, IEnumerable<string> taken) => PdfWritten.Apart(name, new HashSet<string>(taken, StringComparer.Ordinal));
}
