using System.Text;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Font.Models;

namespace Nexaflow.Features.Font.ViewModels;

/// <summary>
/// What the assistant can do on the compare list beyond reading it: choose a font, one of its faces and a page of its glyph map as
/// the list, the chips and Prev / Next do; read a page of the glyph map without moving the view; set the preview text and size; and
/// put a font on the list (an installed family, or a file the user allows) or take one off. None of it installs or deletes a font on the
/// machine: the list is the page's own.
/// </summary>
public sealed partial class FontViewModel
{
    private const int MostFamiliesListed = 300;
    private const double LeastPreviewPt = 8;
    private const double MostPreviewPt = 120;

    private const string EmptyList = "The compare list is empty. add_installed_font or add_font_file puts a font on it.";

    private IReadOnlyList<IClientTool> ListTools() =>
    [
        new DelegateClientTool(
            "show_font",
            "Select a font on the compare list as a click on its row does, so the details panel shows it. 'face' picks one of its faces (the chips under its name) "
          + "and 'glyph_page' a page of its glyph map (Prev / Next); read_glyph_map reads the characters. Reference the font by its 1-based index or its name.",
            [
                new ClientToolParameter("font", "The font: its 1-based index in the compare list, or its name. Omit for the selected one.", Required: false),
                new ClientToolParameter("face", "A face of that font: its 1-based number among the chips, or its name (e.g. Bold Italic).", Required: false),
                new ClientToolParameter("glyph_page", "The glyph map's page to show, from 1.", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            (args, _) => ShowFontAsync(ToolArgs.Str(args, "font"), ToolArgs.Str(args, "face"), ToolArgs.IntOrNull(args, "glyph_page"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "read_glyph_map",
            "Read one page of a font's glyph map: every character its chosen face maps, as U+ code and the character, 500 to a page. Leaves the view where it is. "
          + "Use show_font first to read another face.",
            [
                new ClientToolParameter("font", "The font: its 1-based index in the compare list, or its name. Omit for the selected one.", Required: false),
                new ClientToolParameter("page", "The page to read, from 1 (default: the page the map is on).", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            (args, _) => ReadGlyphMapAsync(ToolArgs.Str(args, "font"), ToolArgs.IntOrNull(args, "page"))),

        new DelegateClientTool(
            "set_font_preview",
            $"Set the text every row of the compare list renders and its size in points ({LeastPreviewPt:0} to {MostPreviewPt:0}), as the text box and the size slider above the list do.",
            [
                new ClientToolParameter("text", "The preview text.", Required: false),
                new ClientToolParameter("size", $"The size in points, {LeastPreviewPt:0} to {MostPreviewPt:0}.", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            (args, _) => SetPreviewAsync(ToolArgs.Str(args, "text"), ToolArgs.DoubleOrNull(args, "size"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "list_installed_fonts",
            "List the font families installed on this machine, as the picker behind Add font does. 'filter' keeps the names holding that text. "
          + "add_installed_font puts one on the compare list.",
            [
                new ClientToolParameter("filter", "Keep only families whose name contains this text (not case-sensitive).", Required: false),
                new ClientToolParameter("limit", $"How many to list (default 100, most {MostFamiliesListed}).", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            (args, _) => ListInstalledAsync(ToolArgs.Str(args, "filter"), ToolArgs.Int(args, "limit", 100))),

        new DelegateClientTool(
            "add_installed_font",
            "Put a font family installed on this machine on the compare list and select it, as picking its row in the picker does. list_installed_fonts names them. "
          + "Installs nothing.",
            [new ClientToolParameter("family", "The family's name, as list_installed_fonts gives it.")],
            ToolSafety.SafeOperation,
            (args, ct) => AddInstalledAsync(ToolArgs.Str(args, "family", "name"), ct)) { OnScreenOnly = true },

        new DelegateClientTool(
            "add_font_file",
            "Read a font file (ttf, otf, ttc, woff, woff2) into the compare list and select it, as Load from file in the picker does. Reads a file the model chose, so the user is asked first. "
          + "Installs nothing.",
            [new ClientToolParameter("path", "The full path of the font file.")],
            ToolSafety.RequiresApproval,
            (args, ct) => AddFontFileAsync(ToolArgs.Str(args, "path", "file"), ct)) { OnScreenOnly = true },

        new DelegateClientTool(
            "remove_font",
            "Take a font off the compare list, as the cross on its row does. The font itself, installed or a file, is not touched.",
            [new ClientToolParameter("font", "The font: its 1-based index in the compare list, or its name.")],
            ToolSafety.SafeOperation,
            (args, _) => RemoveFontAsync(ToolArgs.Str(args, "font"))) { OnScreenOnly = true },
    ];

    private static string FacesLine(FontItemViewModel item) =>
        item.Faces.Count == 0
            ? "no faces read"
            : string.Join("; ", item.Faces.Select((face, i) => $"{i + 1}. {face.ChipLabel}{(face == item.SelectedFace ? " (shown)" : "")}"));

    private Task<ToolResult> ShowFontAsync(string? reference, string? face, int? glyphPage) => _shell.RunOnUiAsync(async () =>
    {
        if (Fonts.Count == 0) return ToolResult.Error(EmptyList);
        if (ResolveFont(reference) is not { } item) return ToolResult.Error("No font matched that reference. Reference a font by its 1-based index in the compare list or by its name.");

        SelectedFont = item;
        if (!item.CanRender) return ToolResult.Ok($"selected {item.DisplayName}", $"Selected \"{item.DisplayName}\", which could not be read: {item.LoadError}");
        await item.LoadFacesAsync();

        FontFaceViewModel? chosen = null;
        if (face is { Length: > 0 })
        {
            chosen = int.TryParse(face.Trim(), out var number) && number >= 1 && number <= item.Faces.Count
                ? item.Faces[number - 1]
                : item.Faces.FirstOrDefault(f => string.Equals(f.ChipLabel, face.Trim(), StringComparison.OrdinalIgnoreCase))
                  ?? item.Faces.FirstOrDefault(f => f.ChipLabel.Contains(face.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen is null) return ToolResult.Error($"\"{item.DisplayName}\" has no face '{face}'. Its faces: {FacesLine(item)}.");
        }

        if (chosen is not null) item.SelectedFace = chosen;
        if (glyphPage is { } wanted)
        {
            if (wanted < 1 || wanted > item.GlyphPageCount) return ToolResult.Error($"The glyph map has {item.GlyphPageCount} page(s); asked for {wanted}.");
            item.GlyphPage = wanted - 1;
        }

        return ToolResult.Ok($"showing {item.DisplayName}",
            $"Showing \"{item.DisplayName}\". Faces: {FacesLine(item)}. Glyph map: {item.GlyphPageLabel}, page {item.GlyphPage + 1} of {item.GlyphPageCount}.");
    });

    private Task<ToolResult> ReadGlyphMapAsync(string? reference, int? page) => _shell.RunOnUiAsync(async () =>
    {
        if (Fonts.Count == 0) return ToolResult.Error(EmptyList);
        if (ResolveFont(reference) is not { } item) return ToolResult.Error("No font matched that reference. Reference a font by its 1-based index in the compare list or by its name.");
        if (!item.CanRender) return ToolResult.Error($"\"{item.DisplayName}\" could not be read: {item.LoadError}");
        await item.LoadFacesAsync();

        int number = page ?? item.GlyphPage + 1;
        if (number < 1 || number > item.GlyphPageCount) return ToolResult.Error($"The glyph map has {item.GlyphPageCount} page(s); asked for {number}.");

        var cells = item.GlyphsOnPage(number - 1);
        var text = new StringBuilder();
        text.AppendLine($"\"{item.DisplayName}\", face {item.SelectedFace?.ChipLabel ?? "?"}: page {number} of {item.GlyphPageCount}, {cells.Count} of {item.GlyphCount:N0} character(s).");
        foreach (var cell in cells) text.AppendLine($"{cell.Label} {cell.Text}");
        return ToolResult.Ok($"read glyph page {number} of {item.GlyphPageCount}", text.ToString());
    });

    private Task<ToolResult> SetPreviewAsync(string? text, double? size)
    {
        if (text is null && size is null) return Task.FromResult(ToolResult.Error("Give the preview 'text', its 'size' in points, or both."));
        return _shell.RunOnUiAsync(() =>
        {
            if (text is not null) Options.PreviewText = text;
            if (size is { } points) Options.PreviewSizePt = Math.Clamp(Math.Round(points), LeastPreviewPt, MostPreviewPt);
            return Task.FromResult(ToolResult.Ok("set the preview", $"Every row renders \"{Options.PreviewText}\" at {Options.PreviewSizePt:0}pt."));
        });
    }

    private async Task<ToolResult> ListInstalledAsync(string? filter, int limit)
    {
        var families = await _installed.FamilyNamesAsync();
        var matching = (filter is { Length: > 0 }
            ? families.Where(name => name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase))
            : families).ToList();
        var shown = matching.Take(Math.Clamp(limit, 1, MostFamiliesListed)).ToList();

        var text = new StringBuilder();
        text.AppendLine($"{matching.Count:N0} installed famil{(matching.Count == 1 ? "y" : "ies")}{(filter is { Length: > 0 } ? $" matching '{filter}'" : "")}:");
        foreach (var name in shown) text.AppendLine(name);
        if (matching.Count > shown.Count) text.AppendLine($"({matching.Count - shown.Count:N0} more; raise 'limit' or narrow with 'filter'.)");
        return ToolResult.Ok($"listed {shown.Count} of {matching.Count:N0}", text.ToString());
    }

    private async Task<ToolResult> AddInstalledAsync(string? family, CancellationToken ct)
    {
        if (family is not { Length: > 0 }) return ToolResult.Error("Give the 'family' to add; list_installed_fonts names them.");
        var name = (await _installed.FamilyNamesAsync()).FirstOrDefault(n => string.Equals(n, family.Trim(), StringComparison.OrdinalIgnoreCase));
        if (name is null) return ToolResult.Error($"No installed family is named '{family}'. list_installed_fonts with a 'filter' finds it.");

        await _shell.RunOnUiAsync(() => OnPickInstalled(name));
        return ToolResult.Ok($"added {name}", $"Added \"{name}\" to the compare list and selected it.");
    }

    private async Task<ToolResult> AddFontFileAsync(string? path, CancellationToken ct)
    {
        if (path is not { Length: > 0 } || !Path.IsPathFullyQualified(path)) return ToolResult.Error("'path' must be the full path of a font file.");
        if (!await _vfs.ExistsAsync(path, ct)) return ToolResult.Error($"There is no file {path}.");

        return await _shell.RunOnUiAsync(async () =>
        {
            int before = Fonts.Count;
            var first = await LoadFontsFromFileAsync(path, preselect: true);
            int added = Fonts.Count - before;
            if (first is null) return ToolResult.Error($"{path} held no font.");
            return first.CanRender
                ? ToolResult.Ok($"added {added} font(s)", $"Added {added} font(s) from {path} to the compare list; \"{first.DisplayName}\" is selected.")
                : ToolResult.Error($"could not read {path}", $"The file could not be read as a font: {first.LoadError}");
        });
    }

    private Task<ToolResult> RemoveFontAsync(string? reference) => _shell.RunOnUiAsync(() =>
    {
        if (reference is not { Length: > 0 }) return Task.FromResult(ToolResult.Error("Say which font to remove: its 1-based index or its name."));
        if (ResolveFont(reference) is not { } item) return Task.FromResult(ToolResult.Error("No font matched that reference. Reference a font by its 1-based index in the compare list or by its name."));

        var name = item.DisplayName;
        RemoveFont(item);
        return Task.FromResult(ToolResult.Ok($"removed {name}", $"Took \"{name}\" off the compare list; {Fonts.Count} font(s) remain."));
    });
}
