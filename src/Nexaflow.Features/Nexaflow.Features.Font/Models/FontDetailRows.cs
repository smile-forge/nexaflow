using System.Globalization;
using Nexaflow.Localization;

namespace Nexaflow.Features.Font.Models;

/// <summary>
/// What the details panel says about a family and one of its faces, in groups: identity, the face's style and metrics, the
/// family's legal and licensing, and technical facts. The family-wide groups come from its representative face; the style and
/// metrics from the face being looked at. The page, its context preview and the assistant's <c>get_font_details</c> all read the
/// same rows from here, so they can never say different things.
/// </summary>
public static class FontDetailRows
{
    /// <summary>Every group, for <paramref name="face"/> of <paramref name="font"/> (its representative when null).</summary>
    public static IReadOnlyList<DetailRow> For(LoadedFont font, IReadOnlyList<FontFace> faces, FontFace? face)
    {
        if (!font.CanRender)
            return [DetailRow.Header(Str.Get("Font.Detail.Header.Font")), Failure(font)];

        var representative = LoadedFont.RepresentativeOf(faces);
        face ??= representative;

        var rows = new List<DetailRow> { DetailRow.Header(Str.Get("Font.Detail.Header.Identity")) };
        AddIdentity(rows, font, faces, representative, face);
        if (face is not null) rows.AddRange(Metrics(face));
        if (representative is null) return rows;

        var legal = new List<DetailRow> { DetailRow.Header(Str.Get("Font.Detail.Header.Legal")) };
        Add(legal, "Font.Detail.Copyright", representative.Copyright);
        Add(legal, "Font.Detail.Trademark", representative.Trademark);
        Add(legal, "Font.Detail.License", representative.License);
        Add(legal, "Font.Detail.EmbeddingRights", FontStyleNames.Embedding(representative.EmbeddingFlags));
        Add(legal, "Font.Detail.Manufacturer", representative.Manufacturer);
        Add(legal, "Font.Detail.Designer", representative.Designer);
        Add(legal, "Font.Detail.DesignerUrl", representative.DesignerUrl);
        Add(legal, "Font.Detail.VendorUrl", representative.VendorUrl);
        if (legal.Count > 1) rows.AddRange(legal);

        var technical = new List<DetailRow> { DetailRow.Header(Str.Get("Font.Detail.Header.Technical")) };
        Add(technical, "Font.Detail.Version", representative.Version);
        Add(technical, "Font.Detail.FontFile", representative.FilePath ?? font.SourcePath);
        Add(technical, "Font.Detail.Description", representative.Description);
        if (technical.Count > 1) rows.AddRange(technical);

        return rows;
    }

    /// <summary>
    /// Just the identity rows, with no heading — what the context preview lists above each font's sample, where the metrics and
    /// licensing would crowd a narrow panel. A font that could not be read says why instead.
    /// </summary>
    public static IReadOnlyList<DetailRow> Identity(LoadedFont font, IReadOnlyList<FontFace> faces, FontFace? face)
    {
        if (!font.CanRender) return [Failure(font)];
        var representative = LoadedFont.RepresentativeOf(faces);
        var rows = new List<DetailRow>();
        AddIdentity(rows, font, faces, representative, face ?? representative);
        return rows;
    }

    /// <summary>The face's style and metrics, under their heading. Metrics are in ems, so faces of any design size compare.</summary>
    public static IReadOnlyList<DetailRow> Metrics(FontFace face)
    {
        var rows = new List<DetailRow> { DetailRow.Header(Str.Get("Font.Detail.Header.StyleMetrics")) };
        Add(rows, "Font.Detail.Weight", FontStyleNames.DescribeWeight(face.Weight));
        Add(rows, "Font.Detail.Style", FontStyleNames.Slant(face.Slant));
        Add(rows, "Font.Detail.Stretch", FontStyleNames.Width(face.WidthClass));
        Add(rows, "Font.Detail.SymbolFont", Str.Get(face.IsSymbol ? "Font.Detail.Yes" : "Font.Detail.No"));
        Add(rows, "Font.Detail.Glyphs", face.GlyphCount.ToString(CultureInfo.InvariantCulture));
        Add(rows, "Font.Detail.MappedCharacters", face.CodePoints.Count.ToString(CultureInfo.InvariantCulture));
        Add(rows, "Font.Detail.CapHeight", face.CapHeight is { } cap ? Em(cap) : null);
        Add(rows, "Font.Detail.XHeight", face.XHeight is { } x ? Em(x) : null);
        Add(rows, "Font.Detail.Height", Em(face.Height));
        Add(rows, "Font.Detail.Baseline", Em(face.Baseline));
        Add(rows, "Font.Detail.Underline", $"{Em(face.UnderlinePosition)} @ {Em(face.UnderlineThickness)}");
        Add(rows, "Font.Detail.Strikethrough", $"{Em(face.StrikethroughPosition)} @ {Em(face.StrikethroughThickness)}");
        return rows;
    }

    /// <summary>Where the family came from, in a word: installed, decoded from a web font, or the file's path.</summary>
    public static string SourceLabel(LoadedFont font) =>
        !font.CanRender ? Str.Get("Font.Source.CouldNotLoad")
        : font.IsInstalled ? Str.Get("Font.Source.Installed")
        : font.IsDecoded ? Str.Get("Font.Source.WoffDecoded")
        : font.SourcePath!;

    private static void AddIdentity(List<DetailRow> rows, LoadedFont font, IReadOnlyList<FontFace> faces, FontFace? representative, FontFace? face)
    {
        Add(rows, "Font.Detail.Family", font.DisplayName);
        Add(rows, "Font.Detail.Face", face?.FaceName);
        Add(rows, "Font.Detail.SampleText", face?.SampleText);
        Add(rows, "Font.Detail.Source", SourceLabel(font));
        Add(rows, "Font.Detail.Format", representative is null ? null : representative.IsCff ? "OpenType (CFF)" : "TrueType");
        Add(rows, "Font.Detail.FacesInFile", faces.Count > 0 ? faces.Count.ToString(CultureInfo.InvariantCulture) : null);
    }

    private static DetailRow Failure(LoadedFont font) =>
        new(Str.Get("Font.Detail.Status"), font.LoadError ?? Str.Get("Font.Detail.CouldNotLoadFont"));

    private static void Add(List<DetailRow> rows, string labelKey, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) rows.Add(new DetailRow(Str.Get(labelKey), value));
    }

    private static string Em(double v) => v.ToString("0.###", CultureInfo.InvariantCulture) + " em";
}
