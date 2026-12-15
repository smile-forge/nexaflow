using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// What a document's settings say of how it is shown — LibreOffice's <c>config:config-item</c>s under <c>office:settings</c>, in a package's
/// settings part or a flat document's own — each the usual where the settings say nothing of it.
/// </summary>
/// <param name="ShowsChanges">
/// Whether the changes it tracks are shown — insertions marked, deletions struck through — or its text shown as the changes leave it:
/// <c>ShowRedlineChanges</c>, shown unless it says not.
/// </param>
internal sealed record OdtSettings(bool ShowsChanges)
{
    /// <summary>What a document saying nothing of its settings is shown as.</summary>
    public static OdtSettings Usual { get; } = new(ShowsChanges: true);

    /// <summary>The settings <paramref name="roots"/> — the parts read — say, from the first holding any.</summary>
    public static OdtSettings Of(IEnumerable<OdtElementNode> roots) => Of(Said(roots));

    /// <summary>The settings <paramref name="roots"/> — the parts read — hold: those of the first holding any, or null where none does.</summary>
    public static OdtElementNode? Said(IEnumerable<OdtElementNode> roots) =>
        roots.Where(root => root.Is(Office.DocumentSettings) || root.Is(Office.Document))
             .Select(root => root.Element(Office.Settings))
             .FirstOrDefault(settings => settings is not null);

    /// <summary>What <paramref name="said"/>, a document's settings, say — or the usual, where it has none.</summary>
    public static OdtSettings Of(OdtElementNode? said)
    {
        if (said is null) return Usual;

        var shows = Usual.ShowsChanges;
        foreach (var item in Items(said))
        {
            if (item[Config.Name] == "ShowRedlineChanges" && bool.TryParse(OdtWords.Characters(item).Trim(), out var value)) shows = value;
        }

        return new OdtSettings(shows);
    }

    /// <summary>Every item the settings hold, however deep in their sets.</summary>
    private static IEnumerable<OdtElementNode> Items(OdtElementNode holder)
    {
        foreach (var held in holder.Elements)
        {
            if (held.Is(Config.ConfigItem)) yield return held;
            else foreach (var item in Items(held)) yield return item;
        }
    }
}
