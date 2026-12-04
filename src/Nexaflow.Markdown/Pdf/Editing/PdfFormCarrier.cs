using Nexaflow.Markdown.Ast;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The interactive form (12.7). A field keeps the widgets on the pages kept and goes when none is left — unless it never had one,
/// when nothing of it is on a page to take out; a field whose fields under it all go, goes with them.
/// <para>
/// The form of a document whose pages are inserted joins this one: its fields after this one's, a field at its root whose name this
/// form gives already given a name apart; a default resource whose name is taken given one apart, with every default appearance of
/// its fields that names it; its calculation order after this one's, and its flags with this one's. This form's default appearance
/// and alignment stay the form's, and a field at the root of the form inserted that says none of its own is given its own form's
/// where those differ. A document with no form takes the first one inserted.
/// </para>
/// </summary>
internal sealed class PdfFormCarrier : IPdfCarrier
{
    /// <summary>How deep fields are read under one another: past any real form.</summary>
    private const int Deepest = 64;

    /// <summary>The entries of a form joining several that are worked out from them all, rather than taken from the first.</summary>
    private static readonly string[] Joined = ["Fields", "CO", "DR", "DA", "Q", "SigFlags", "NeedAppearances", "XFA"];

    /// <summary>A name a default appearance says.</summary>
    private static readonly Regex ResourceName = new(@"/([^\s/\[\]()<>{}%]+)", RegexOptions.CultureInvariant);

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root) return;

        var form = carrying.Lookup.Entry(carrying.Catalog, "AcroForm") is { Kind: PdfKinds.Dictionary } said ? said : null;
        var gone = new HashSet<long>();
        var seen = new HashSet<long>();
        var fields = carrying.Lookup.Items(PdfValues.Entry(form, "Fields"));
        var kept = fields.Where(field => Keeps(carrying, field, 0, gone, seen)).ToList();

        foreach (var number in gone) carrying.Edit.Remove(number);

        var sets = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (kept.Count != fields.Count) sets["Fields"] = PdfWritten.Array(kept.Select(static field => field.Print()));
        Join(carrying, form, kept, sets);
        if (sets.Count == 0) return;

        if (form is null) carrying.Edit.Set(root, "AcroForm", PdfWritten.Dictionary(sets.Where(static set => set.Value is not null).Select(static set => (set.Key, set.Value!))));
        else if (PdfValues.Reference(PdfValues.Entry(carrying.Catalog, "AcroForm")) is { } owner)
            foreach (var (key, value) in sets) carrying.Rewrite(owner, key, value);
        else carrying.RewriteIn(root, "AcroForm", sets);
    }

    /// <summary>
    /// Whether <paramref name="field"/> stays: a widget on a page kept, or a field one of whose fields stays — its list of them written
    /// again where some go.
    /// </summary>
    private static bool Keeps(PdfCarrying carrying, ContentNode field, int depth, HashSet<long> gone, HashSet<long> seen)
    {
        var number = PdfValues.Reference(field);
        if (number is { } once && !seen.Add(once)) return true;

        var said = carrying.Lookup.Resolved(field);
        if (said is not { Kind: PdfKinds.Dictionary } || depth > Deepest) return true;

        var kids = carrying.Lookup.Items(PdfValues.Entry(said, "Kids"));
        bool keeps;

        if (kids.Count == 0)
        {
            var widget = PdfValues.Name(carrying.Lookup.Resolved(PdfValues.Entry(said, "Subtype"))) == "Widget";
            keeps = !widget || !(carrying.AnnotationGone(number) || carrying.Gone(PdfValues.Reference(PdfValues.Entry(said, "P"))));
        }
        else
        {
            var kept = kids.Where(kid => Keeps(carrying, kid, depth + 1, gone, seen)).ToList();
            keeps = kept.Count > 0;

            if (keeps && kept.Count != kids.Count && number is { } owner)
                carrying.Rewrite(owner, "Kids", PdfWritten.Array(kept.Select(static kid => kid.Print())));
        }

        if (!keeps && number is { } going) gone.Add(going);
        return keeps;
    }

    // ── Joining ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Gathers into <paramref name="sets"/> what the forms of the documents inserted make of this one, <paramref name="form"/>, whose
    /// fields kept are <paramref name="kept"/> — nothing, where none of them has a form.
    /// </summary>
    private static void Join(PdfCarrying carrying, ContentNode? form, List<ContentNode> kept, Dictionary<string, string?> sets)
    {
        var lookup = carrying.Lookup;
        var roots = new HashSet<string>(kept.Select(field => PdfValues.Text(lookup.Entry(field, "T"))).OfType<string>(), StringComparer.Ordinal);
        var resources = Resources.Of(lookup, lookup.Entry(form, "DR"));
        var fields = kept.Select(static field => field.Print()).ToList();
        var calculation = lookup.Items(PdfValues.Entry(form, "CO")).Select(static field => field.Print()).ToList();
        var flags = (int)(PdfValues.Number(lookup.Entry(form, "SigFlags")) ?? 0);
        var appearances = PdfValues.Boolean(lookup.Entry(form, "NeedAppearances")) is true;
        var appearance = PdfValues.Text(lookup.Entry(form, "DA"));
        var alignment = PdfValues.Number(lookup.Entry(form, "Q"));

        var first = form is not null;
        var joined = false;
        foreach (var source in carrying.Inserted)
        {
            var written = PdfValues.Entry(source.Catalog, "AcroForm");
            if (source.Lookup.Resolved(written) is not { Kind: PdfKinds.Dictionary } theirs) continue;

            joined = true;
            var fonts = resources.Join(source.Lookup, source.Lookup.Entry(theirs, "DR"));
            var theirAppearance = PdfValues.Text(source.Lookup.Entry(theirs, "DA"));
            var theirAlignment = PdfValues.Number(source.Lookup.Entry(theirs, "Q"));

            if (!first)
            {
                // A document with no form takes the first one inserted: what it says beyond its fields, its appearance and alignment the form's own.
                foreach (var (key, value) in PdfValues.Entries(theirs))
                    if (!Joined.Contains(key, StringComparer.Ordinal))
                        sets[key] = value.Print();

                appearance = theirAppearance is null ? null : Renamed(theirAppearance, fonts);
                alignment = theirAlignment;
                if (appearance is not null) sets["DA"] = PdfWritten.Text(appearance);
                if (alignment is { } q) sets["Q"] = PdfWritten.Number(q);
            }

            var seen = new HashSet<long>();
            foreach (var field in source.Lookup.Items(PdfValues.Entry(theirs, "Fields")))
            {
                fields.Add(field.Print());
                if (PdfValues.Reference(field) is not { } number) continue;

                Appear(carrying, source, number, fonts, 0, seen);

                var said = source.Body(number);
                if (PdfValues.Text(source.Lookup.Entry(said, "T")) is { } name && PdfWritten.Apart(name, roots) is var apart && apart != name)
                    carrying.Edit.Set(number, "T", PdfWritten.Text(apart));

                if (!first) continue;

                if (theirAppearance is not null && theirAppearance != appearance && PdfValues.Entry(said, "DA") is null)
                    carrying.Edit.Set(number, "DA", PdfWritten.Text(Renamed(theirAppearance, fonts)));
                if (theirAlignment is { } q && q != alignment && PdfValues.Entry(said, "Q") is null)
                    carrying.Edit.Set(number, "Q", PdfWritten.Number(q));
            }

            calculation.AddRange(source.Lookup.Items(PdfValues.Entry(theirs, "CO")).Select(static field => field.Print()));
            flags |= (int)(PdfValues.Number(source.Lookup.Entry(theirs, "SigFlags")) ?? 0);
            appearances |= PdfValues.Boolean(source.Lookup.Entry(theirs, "NeedAppearances")) is true;

            carrying.LetGo(source, written);
            first = true;
        }

        if (!joined) return;

        sets["Fields"] = PdfWritten.Array(fields);
        if (resources.Written() is { } dr) sets["DR"] = dr;
        if (calculation.Count > 0) sets["CO"] = PdfWritten.Array(calculation);
        if (flags != 0) sets["SigFlags"] = flags.ToString(CultureInfo.InvariantCulture);
        if (appearances) sets["NeedAppearances"] = "true";
    }

    /// <summary>The default appearance of field <paramref name="field"/> of inserted <paramref name="source"/>, and of each under it, naming its fonts as <paramref name="fonts"/> renames them.</summary>
    private static void Appear(PdfCarrying carrying, PdfInsertedDocument source, long field, IReadOnlyDictionary<string, string> fonts, int depth, HashSet<long> seen)
    {
        if (fonts.Count == 0 || depth > Deepest || !seen.Add(field) || source.Body(field) is not { Kind: PdfKinds.Dictionary } said) return;

        if (PdfValues.Text(source.Lookup.Entry(said, "DA")) is { } appearance && Renamed(appearance, fonts) is var renamed && renamed != appearance)
            carrying.Edit.Set(field, "DA", PdfWritten.Text(renamed));

        foreach (var kid in source.Lookup.Items(PdfValues.Entry(said, "Kids")))
            if (PdfValues.Reference(kid) is { } number)
                Appear(carrying, source, number, fonts, depth + 1, seen);
    }

    /// <summary><paramref name="appearance"/>, a default appearance, naming each font <paramref name="fonts"/> renames by its new name.</summary>
    private static string Renamed(string appearance, IReadOnlyDictionary<string, string> fonts) => fonts.Count == 0
        ? appearance
        : ResourceName.Replace(appearance, match => fonts.TryGetValue(match.Groups[1].Value, out var renamed) ? "/" + renamed : match.Value);

    /// <summary>The default resources of forms joined: each kind of resource, and each named one of it, in the order given.</summary>
    private sealed class Resources
    {
        private readonly List<(string Kind, string? Whole, List<(string Name, string Value)> Named)> _kinds = [];
        private bool _joined;

        /// <summary>The default resources <paramref name="written"/> says, as <paramref name="lookup"/> reads its document.</summary>
        public static Resources Of(PdfLookup lookup, ContentNode? written)
        {
            var resources = new Resources();
            resources.Add(lookup, written, []);
            return resources;
        }

        /// <summary>
        /// Joins the default resources <paramref name="written"/> says, as <paramref name="lookup"/> reads its document — each whose name
        /// is taken given one apart; the fonts renamed, each by its new name.
        /// </summary>
        public Dictionary<string, string> Join(PdfLookup lookup, ContentNode? written)
        {
            var fonts = new Dictionary<string, string>(StringComparer.Ordinal);
            _joined |= Add(lookup, written, fonts);
            return fonts;
        }

        /// <summary>The default resources as one dictionary, or null where nothing was joined into those read.</summary>
        public string? Written() => !_joined ? null : PdfWritten.Dictionary(_kinds.Select(static kind =>
            (kind.Kind, kind.Whole ?? PdfWritten.Dictionary(kind.Named.Select(static named => (named.Name, named.Value))))));

        private bool Add(PdfLookup lookup, ContentNode? written, Dictionary<string, string> fonts)
        {
            var added = false;
            foreach (var (kind, value) in PdfValues.Entries(lookup.Resolved(written)))
            {
                var at = _kinds.FindIndex(existing => existing.Kind == kind);
                if (lookup.Resolved(value) is not { Kind: PdfKinds.Dictionary } named)
                {
                    // A kind given as a whole — a set of procedures — is the first form's.
                    if (at < 0) _kinds.Add((kind, value.Print(), []));
                    continue;
                }

                if (at < 0)
                {
                    _kinds.Add((kind, null, []));
                    at = _kinds.Count - 1;
                }

                var entries = _kinds[at].Named;
                var taken = new HashSet<string>(entries.Select(static entry => entry.Name), StringComparer.Ordinal);
                foreach (var (name, resource) in PdfValues.Entries(named))
                {
                    var apart = PdfWritten.Apart(name, taken);
                    entries.Add((apart, resource.Print()));
                    if (apart != name && kind == "Font") fonts[name] = apart;
                    added = true;
                }
            }

            return added;
        }
    }
}
