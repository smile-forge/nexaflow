using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The rest of the catalog (7.7.2), as documents whose pages are inserted join this one: their optional content joins this one's —
/// every group, the states, locks, order and usage of the default configuration, and every other configuration — as do their output
/// intents and associated files; and every other entry this document does not say — viewer preferences, page mode and layout,
/// language, metadata and the rest — is taken from the first of them that says it. Where the document opens, its version, and what
/// the other carriers write stay theirs.
/// </summary>
internal sealed class PdfCatalogCarrier : IPdfCarrier
{
    /// <summary>The entries written from the pages, by another carrier, or joined here: never taken as an inserted document says them.</summary>
    private static readonly HashSet<string> Owned = new(StringComparer.Ordinal)
    {
        "Type", "Pages", "Outlines", "AcroForm", "PageLabels", "Names", "Dests", "StructTreeRoot", "MarkInfo", "Threads", "OCProperties",
        "OutputIntents", "OpenAction", "Version", "AF",
    };

    /// <summary>The lists of a configuration of optional content (8.11.4.3) that join: the groups on, off and locked, the radio groups, the usage applied and the order shown.</summary>
    private static readonly string[] Configuration = ["ON", "OFF", "Locked", "RBGroups", "AS", "Order"];

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root || carrying.Inserted.Count == 0) return;

        OptionalContent(carrying, root);
        Listed(carrying, root, "OutputIntents");
        Listed(carrying, root, "AF");

        var said = new HashSet<string>(PdfValues.Entries(carrying.Catalog).Select(static entry => entry.Key), StringComparer.Ordinal);
        foreach (var source in carrying.Inserted)
            foreach (var (key, value) in PdfValues.Entries(source.Catalog))
                if (!Owned.Contains(key) && said.Add(key))
                    carrying.Edit.Set(root, key, value.Print());
    }

    /// <summary>The list <paramref name="key"/> of the catalog, with those of the documents inserted after it, each once.</summary>
    private static void Listed(PdfCarrying carrying, long root, string key)
    {
        var joined = new List<string>();
        foreach (var source in carrying.Inserted)
        {
            var theirs = PdfValues.Entry(source.Catalog, key);
            joined.AddRange(source.Lookup.Items(theirs).Select(static item => item.Print()));
            carrying.LetGo(source, theirs);
        }

        if (joined.Count == 0) return;

        var ours = carrying.Lookup.Items(PdfValues.Entry(carrying.Catalog, key)).Select(static item => item.Print());
        carrying.Rewrite(root, key, PdfWritten.Array(ours.Concat(joined).Distinct(StringComparer.Ordinal)));
    }

    /// <summary>
    /// The optional content (8.11.4) of every document, one: the first's — this document's, or where it has none the first inserted that
    /// has — with every group of the rest, and their default configurations' lists after its own, and their other configurations.
    /// </summary>
    private static void OptionalContent(PdfCarrying carrying, long root)
    {
        var parts = new List<(PdfLookup Lookup, ContentNode Written, ContentNode Properties, PdfInsertedDocument? Source)>();
        if (PdfValues.Entry(carrying.Catalog, "OCProperties") is { } ours && carrying.Lookup.Resolved(ours) is { Kind: PdfKinds.Dictionary } properties)
            parts.Add((carrying.Lookup, ours, properties, null));

        foreach (var source in carrying.Inserted)
            if (PdfValues.Entry(source.Catalog, "OCProperties") is { } theirs && source.Lookup.Resolved(theirs) is { Kind: PdfKinds.Dictionary } joined)
                parts.Add((source.Lookup, theirs, joined, source));

        if (parts.Count == 0 || (parts.Count == 1 && parts[0].Source is null)) return;

        var (lookup, written, based, first) = parts[0];
        var sets = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["OCGs"] = PdfWritten.Array(parts.SelectMany(static part => part.Lookup.Items(PdfValues.Entry(part.Properties, "OCGs")).Select(static group => group.Print())).Distinct(StringComparer.Ordinal)),
        };

        var configurations = parts.SelectMany(static part => part.Lookup.Items(PdfValues.Entry(part.Properties, "Configs")).Select(static item => item.Print())).ToList();
        if (configurations.Count > 0) sets["Configs"] = PdfWritten.Array(configurations);

        var held = PdfValues.Entry(based, "D");
        var configuration = lookup.Resolved(held) is { Kind: PdfKinds.Dictionary } said ? said : null;
        var lists = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in Configuration)
        {
            var added = parts.Skip(1).SelectMany(part => part.Lookup.Items(part.Lookup.Entry(part.Lookup.Entry(part.Properties, "D"), key))).Select(static item => item.Print()).ToList();
            if (added.Count > 0) lists[key] = PdfWritten.Array(lookup.Items(PdfValues.Entry(configuration, key)).Select(static item => item.Print()).Concat(added));
        }

        if (lists.Count > 0)
        {
            if (PdfValues.Reference(held) is { } number && configuration is not null)
                foreach (var (key, value) in lists) carrying.Edit.Set(number, key, value);
            else
                sets["D"] = configuration is null ? PdfWritten.Dictionary(lists.Select(static list => (list.Key, list.Value!))) : PdfDictionaryText.With(configuration, lists);
        }

        var text = PdfDictionaryText.With(based, sets);
        if (PdfValues.Reference(written) is { } stored)
        {
            carrying.Edit.Replace(stored, text);
            if (first is not null) carrying.Edit.Set(root, "OCProperties", written.Print());
        }
        else
        {
            carrying.Edit.Set(root, "OCProperties", text);
        }

        foreach (var (_, theirs, joined, source) in parts.Skip(1))
        {
            carrying.LetGo(source!, PdfValues.Entry(joined, "D"));
            carrying.LetGo(source!, theirs);
        }
    }
}
