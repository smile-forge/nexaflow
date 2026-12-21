using System.Collections.Frozen;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// The face Word draws each family a document names in, as measured on Word's own pages. A family a face on this machine answers to is
/// drawn in itself — its PostScript name included (<see cref="ILayoutMedium.Holds"/>). Where none does, Word takes, in turn: another name
/// the document's font table gives it (<c>w:altName</c>); the family left when a PostScript or Acrobat style is cut from the name
/// (<c>Helvetica-Bold</c>, <c>Arial,Bold</c>); the face its own list stands in for that family (<see cref="WordsStandIns"/>); and
/// otherwise Cambria where the table calls the face roman or says nothing of it, Calibri for any other kind — whatever the document's
/// theme. Where the machine has none of those either, the family is drawn in the medium's default.
/// </summary>
internal sealed class DocxStandIns(ILayoutMedium medium, DocxFontTable fonts)
{
    /// <summary>What Word draws a missing face the font table calls roman, or does not list, in.</summary>
    private const string RomanStandIn = "Cambria";

    /// <summary>What Word draws a missing face of any other kind in.</summary>
    private const string OtherStandIn = "Calibri";

    /// <summary>
    /// The face Word stands in for a family no face answers to, by its name — measured one by one on Word's pages: the PostScript and
    /// Mac names of the core faces, the legacy Windows names, and the names Windows once gave a face per character set.
    /// </summary>
    private static readonly FrozenDictionary<string, string> WordsStandIns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Times"] = "Times New Roman",
        ["Times New"] = "Times New Roman",
        ["TimesNewRoman"] = "Times New Roman",
        ["Tms Rmn"] = "Times New Roman",
        ["New York"] = "Times New Roman",
        ["Times New Roman CE"] = "Times New Roman",
        ["Times New Roman CYR"] = "Times New Roman",
        ["Times New Roman Greek"] = "Times New Roman",
        ["Times New Roman TUR"] = "Times New Roman",
        ["Times New Roman Baltic"] = "Times New Roman",
        ["Helvetica"] = "Arial",
        ["Helvetica Neue"] = "Arial",
        ["Helv"] = "Arial",
        ["Helv Neue"] = "Arial",
        ["Geneva"] = "Arial",
        ["Arial Rounded"] = "Arial",
        ["Arial Unicode MS"] = "Arial",
        ["Arabic Transparent"] = "Arial",
        ["Arial CE"] = "Arial",
        ["Arial CYR"] = "Arial",
        ["Arial Greek"] = "Arial",
        ["Arial TUR"] = "Arial",
        ["Arial Baltic"] = "Arial",
        ["Courier"] = "Courier New",
        ["Courier Std"] = "Courier New",
        ["Courier New CE"] = "Courier New",
        ["Courier New CYR"] = "Courier New",
        ["Courier New Greek"] = "Courier New",
        ["Courier New TUR"] = "Courier New",
        ["Courier New Baltic"] = "Courier New",
        ["Tahoma Armenian"] = "Tahoma",
        ["MS Shell Dlg"] = "Microsoft Sans Serif",
        ["MS Shell Dlg 2"] = "Tahoma",
        ["Palatino"] = "Palatino Linotype",
        ["Segoe"] = "Segoe UI",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, string> _drawn = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The family Word draws <paramref name="family"/> in on this machine.</summary>
    public string For(string family)
    {
        if (_drawn.TryGetValue(family, out var known)) return known;

        return _drawn[family] = StoodIn(family);
    }

    private string StoodIn(string family)
    {
        if (medium.Holds(family)) return family;

        var listed = fonts.Listed(family);
        if (listed?.AltName is { Length: > 0 } other)
            foreach (var name in other.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (medium.Holds(name)) return name;

        var cut = family.IndexOfAny([',', '-']) is > 0 and var at ? family[..at].TrimEnd() : family;
        if (cut.Length < family.Length && medium.Holds(cut)) return cut;
        if (WordsStandIns.TryGetValue(cut, out var standIn) && medium.Holds(standIn)) return standIn;

        var kind = listed?.Family is null or "roman" ? RomanStandIn : OtherStandIn;
        return medium.Holds(kind) ? kind : family;
    }
}
