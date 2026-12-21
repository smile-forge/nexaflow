using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Pdf.Services;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Editing;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using static Nexaflow.Features.Pdf.Services.PdfToolArguments;

namespace Nexaflow.Features.Pdf.ViewModels;

/// <summary>How the reader is zoomed.</summary>
internal enum PdfZoomMode
{
    /// <summary>One step larger.</summary>
    In,

    /// <summary>One step smaller.</summary>
    Out,

    /// <summary>The page being read as wide as the view.</summary>
    FitWidth,

    /// <summary>The page being read as large as the view shows whole.</summary>
    FitPage,

    /// <summary>A magnification given, 1 being the pages' own size.</summary>
    Factor,
}

/// <summary>A zoom asked of the reader: how, and for <see cref="PdfZoomMode.Factor"/> to what.</summary>
internal readonly record struct PdfZoomRequest(PdfZoomMode Mode, double Factor = 1);

/// <summary>
/// The tools by which the assistant drives the reader as its toolbar and Pages tab do — zoom, the find bar, undo and redo, saving, the
/// images, a page size and a conversion — beside the ones that read the document.
/// </summary>
public sealed partial class PdfViewModel
{
    /// <summary>The magnification the reader shows, 1 being the pages' own size; zero until the view has said.</summary>
    [ObservableProperty] private double _zoom;

    /// <summary>Set by the view: zooms the reader as asked — the magnification it now shows, or null where it cannot be (no room drawn yet).</summary>
    internal Func<PdfZoomRequest, double?>? ZoomView { get; set; }

    private IReadOnlyList<IClientTool> DriveTools() =>
    [
        new DelegateClientTool(
            "pdf_set_zoom",
            "Zoom the on-screen reader as the user's zoom buttons do: one step in or out, the page being read made as wide as the "
            + "view (fit_width) or as large as the view shows whole (fit_page), or to a percentage. This changes what they see; "
            + "it does not return the page's content. The page context says what the zoom is.",
            [
                new ClientToolParameter("mode", "in, out, fit_width or fit_page. Leave it out when giving a percent.", Required: false,
                    Choices: ["in", "out", "fit_width", "fit_page"]),
                new ClientToolParameter("percent", "The zoom to set, 100 being the pages' own size. Leave it out when giving a mode.", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            SetZoomToolAsync,
            parallelizable: false) { OnScreenOnly = true },

        new DelegateClientTool(
            "pdf_show_find",
            "Look for a phrase on the on-screen reader as the user's find bar does: the places it is drawn on the pages, the first on "
            + "or after the page being read looked at, then stepped to the next or the previous. It shows the user what you found; "
            + "pdf_find_text is what returns the places to you. The page context says what the find bar shows.",
            [
                new ClientToolParameter("query", "What to look for. Leave it out to step through what the find bar already looks for.", Required: false),
                new ClientToolParameter("step", "next (the default), previous, or clear to drop the search and its places.", Required: false,
                    Choices: ["next", "previous", "clear"]),
            ],
            ToolSafety.SafeOperation,
            ShowFindToolAsync,
            parallelizable: false) { OnScreenOnly = true },

        new DelegateClientTool(
            "pdf_undo",
            "Undo the last edit of the document's pages, as the user's Undo does — the one an edit tool of yours or theirs made. "
            + "Nothing is written to the file; that is Save.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => StepEditsToolAsync(back: true),
            parallelizable: false),

        new DelegateClientTool(
            "pdf_redo",
            "Do again the edit of the document's pages that was last undone, as the user's Redo does. Nothing is written to the file.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => StepEditsToolAsync(back: false),
            parallelizable: false),

        new DelegateClientTool(
            "pdf_set_page_size",
            "Set pages on a paper, as the Pages tab's Size does: a named paper or one of a size you give, the paper turned portrait or "
            + "landscape or whichever suits each page, and the page's content scaled to fit it or kept its size, centred. One edit, "
            + "which the user can undo, kept when they save the PDF.",
            [
                new ClientToolParameter("paper", "A named paper: A3, A4, A5, Letter, Legal or Tabloid. Leave it out to give width and height.", Required: false,
                    Choices: [.. PdfPaper.Named.Select(paper => paper.Key)]),
                new ClientToolParameter("width", "With no paper: how wide, in 'unit'.", Required: false, Type: "number"),
                new ClientToolParameter("height", "With no paper: how tall, in 'unit'.", Required: false, Type: "number"),
                new ClientToolParameter("unit", "What width and height are given in. Defaults to mm.", Required: false, Choices: ["mm", "in"]),
                new ClientToolParameter("orientation", "Which way up. Defaults to auto: whichever fits each page's content larger.", Required: false,
                    Choices: ["auto", "portrait", "landscape"]),
                new ClientToolParameter("fit", "scale (the default) makes the content as large as the paper holds; keep leaves it its size, centred.", Required: false,
                    Choices: ["scale", "keep"]),
                new ClientToolParameter("pages", "The pages to set, 1-based. Omit for every page.", Required: false, Type: "array", ItemType: "number"),
            ],
            ToolSafety.SafeOperation,
            SetPageSizeToolAsync,
            parallelizable: false),

        new DelegateClientTool(
            "pdf_save",
            "Save the document over its file, with the edits staged on it, as the user's Save does. The user is asked first; where the "
            + "file is encrypted or signed, what a save does to that is put to them too.",
            [],
            ToolSafety.RequiresApproval,
            (_, _) => SaveToolAsync(target: null),
            parallelizable: false),

        new DelegateClientTool(
            "pdf_save_as",
            "Save the document, with the edits staged on it, as a new PDF file at a path you give, as the user's Save as does; the tab then "
            + "shows that file. The user is asked first. It does not overwrite a file that is there.",
            [new ClientToolParameter("path", "Where to write it: a full path ending in .pdf.")],
            ToolSafety.RequiresApproval,
            (args, _) => SaveToolAsync(ReadPath(args, "path")),
            parallelizable: false),

        new DelegateClientTool(
            "pdf_extract_images",
            "Write the document's embedded images, as they are now, into a folder you give, as the user's Extract images does — the "
            + "images as files, not shown to you; pdf_get_image shows you one. The user is asked first.",
            [new ClientToolParameter("folder", "The folder to write them into: a full path.")],
            ToolSafety.RequiresApproval,
            (args, _) => ExtractImagesToolAsync(ReadPath(args, "folder")),
            parallelizable: false),

        .. (CanConvert
            ? new IClientTool[]
            {
                new DelegateClientTool(
                    "pdf_convert",
                    "Convert the whole document — every page, a scanned page read as well as a page with text — into another kind of document, "
                    + "as the user's Convert does; the result opens beside this tab when it is done. The user is asked first. Refused while "
                    + "what the conversion runs on has to be downloaded first: that is the user's to start, from Convert.",
                    [
                        new ClientToolParameter("to", "What to convert into: " + string.Join(", ", Conversions.Select(conversion => $"{conversion.To} ({conversion.Title})"))
                            + ". Leave it out when there is one.", Required: false, Choices: [.. Conversions.Select(conversion => conversion.To)]),
                    ],
                    ToolSafety.RequiresApproval,
                    ConvertToolAsync,
                    parallelizable: false),
            }
            : []),
    ];

    /// <summary>A path an argument names, trimmed; null when it is not given.</summary>
    private static string? ReadPath(JsonObject args, string name) =>
        args.TryGetPropertyValue(name, out var node) && node?.ToString().Trim() is { Length: > 0 } path ? path : null;

    /// <summary><c>pdf_set_zoom</c>: the reader zoomed as its buttons zoom it, or to a percentage.</summary>
    private Task<ToolResult> SetZoomToolAsync(JsonObject args, CancellationToken ct)
    {
        if (ZoomView is not { } zoom)
            return Task.FromResult(ToolResult.Error("The on-screen reader isn't showing the document, so it can't be zoomed."));

        var mode = ReadText(args, "mode");
        var percent = ReadNumber(args, "percent");
        if ((mode is null) == (percent is null))
            return Task.FromResult(ToolResult.Error("Give either 'mode' (in, out, fit_width or fit_page) or 'percent'."));

        PdfZoomRequest? request = percent is { } given
            ? (given > 0 && double.IsFinite(given) ? new PdfZoomRequest(PdfZoomMode.Factor, given / 100) : null)
            : mode switch
            {
                "in"        => new PdfZoomRequest(PdfZoomMode.In),
                "out"       => new PdfZoomRequest(PdfZoomMode.Out),
                "fit_width" => new PdfZoomRequest(PdfZoomMode.FitWidth),
                "fit_page"  => new PdfZoomRequest(PdfZoomMode.FitPage),
                _           => null,
            };
        if (request is not { } asked)
            return Task.FromResult(ToolResult.Error("'mode' is in, out, fit_width or fit_page; 'percent' is more than 0."));

        return Task.FromResult(zoom(asked) is { } now
            ? ToolResult.Ok($"zoomed to {Percent(now)}", $"The reader now shows {FileName} at {Percent(now)}.")
            : ToolResult.Error("The reader has no room drawn yet to zoom to; try again in a moment."));
    }

    private static string Percent(double magnification) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(magnification * 100)}%");

    /// <summary><c>pdf_show_find</c>: the find bar looking for a phrase and stepped through its places, as the user's Enter does.</summary>
    private Task<ToolResult> ShowFindToolAsync(JsonObject args, CancellationToken ct)
    {
        if (!_opened || FindInPages is null)
            return Task.FromResult(ToolResult.Error("The on-screen reader isn't showing the document, so it can't look in it."));

        var step = ReadText(args, "step") ?? "next";
        if (step is not ("next" or "previous" or "clear"))
            return Task.FromResult(ToolResult.Error("'step' is next, previous or clear."));

        if (step == "clear")
        {
            ClearFind();
            return Task.FromResult(ToolResult.Ok("cleared the search", "The find bar no longer shows any places."));
        }

        if (args.TryGetPropertyValue("query", out var node) && node?.ToString().Trim() is { Length: > 0 } query)
            FindText = query;
        if (FindText.Trim().Length == 0)
            return Task.FromResult(ToolResult.Error("Say what to look for with 'query'."));

        FindStep(forward: step == "next");
        return Task.FromResult(ToolResult.Ok($"find bar: {FindStatus}", $"The find bar looks for \"{FindText.Trim()}\" in {FileName}: {FindStatus}."));
    }

    /// <summary><c>pdf_undo</c> and <c>pdf_redo</c>: the document's edits stepped back or forward, as the user's Undo and Redo step them.</summary>
    private async Task<ToolResult> StepEditsToolAsync(bool back)
    {
        if (!_opened) return Unreadable();
        var (can, word) = back ? (_session.CanUndo, "undo") : (_session.CanRedo, "redo");
        if (!can) return ToolResult.Ok($"nothing to {word}", $"{FileName} has no edit to {word}.");

        if (await EditPagesAsync(() =>
            {
                if (back) _session.Undo(); else _session.Redo();
                return Task.CompletedTask;
            }) is { } refused)
            return ToolResult.Error(refused);

        return ToolResult.Ok(back ? "undid the last edit" : "did the last undone edit again",
            $"{(back ? "Undid the last edit of" : "Did again the last edit undone of")} {FileName}; it has {_session.PageCount} pages"
            + (_session.IsDirty ? " and unsaved edits." : " and no unsaved edits."));
    }

    /// <summary><c>pdf_set_page_size</c>: the pages set on a paper, as one edit.</summary>
    private async Task<ToolResult> SetPageSizeToolAsync(JsonObject args, CancellationToken ct)
    {
        if (!_opened) return Unreadable();
        if (!PagesPanel.CanEdit) return ToolResult.Error("This document's pages can't be edited: an XFA form lays the whole document out itself.");

        var unit = ReadText(args, "unit") ?? "mm";
        double? perPoint = unit switch { "mm" => 25.4 / 72, "in" => 1.0 / 72, _ => null };
        if (perPoint is null) return ToolResult.Error($"'{unit}' is not a unit a size is given in: use mm or in.");

        LayoutSize size;
        string onPaper;
        if (ReadText(args, "paper") is { } asked)
        {
            if (PdfPaper.Named.FirstOrDefault(named => string.Equals(named.Key, asked, StringComparison.OrdinalIgnoreCase)) is not { } named)
                return ToolResult.Error($"'{asked}' is not a paper: use {string.Join(", ", PdfPaper.Named.Select(paper => paper.Key))}, or give width and height.");
            (size, onPaper) = (named.Size, named.Key);
        }
        else
        {
            if (ReadNumber(args, "width") is not { } width || ReadNumber(args, "height") is not { } height
                || !(width > 0) || !(height > 0) || !double.IsFinite(width) || !double.IsFinite(height))
                return ToolResult.Error("Name a 'paper', or give a 'width' and a 'height' of more than 0.");
            size = new LayoutSize(width / perPoint.Value, height / perPoint.Value);
            onPaper = string.Create(CultureInfo.InvariantCulture, $"{width:0.#} × {height:0.#} {unit}");
        }

        var orientation = (ReadText(args, "orientation") ?? "auto") switch
        {
            "auto"      => PdfOrientation.Auto,
            "portrait"  => PdfOrientation.Portrait,
            "landscape" => PdfOrientation.Landscape,
            _           => (PdfOrientation?)null,
        };
        var fit = (ReadText(args, "fit") ?? "scale") switch
        {
            "scale" => PdfContentFit.Scale,
            "keep"  => PdfContentFit.Keep,
            _       => (PdfContentFit?)null,
        };
        if (orientation is null) return ToolResult.Error("'orientation' is auto, portrait or landscape.");
        if (fit is null) return ToolResult.Error("'fit' is scale or keep.");

        if (Targets(args) is not { } targets) return ToolResult.Error(NoSuchPage(args));
        if (targets.Count == 0) return ToolResult.Error($"{FileName} has no pages to set.");
        var sizing = new PdfPageSizing(size, orientation.Value, fit.Value);
        if (await EditPagesAsync(() => _session.ResizeAsync(targets, sizing)) is { } refused) return ToolResult.Error(refused);

        return ToolResult.Ok($"set {targets.Count} page(s) on {onPaper}",
            $"Set {targets.Count} page(s) of {FileName} on {onPaper}, {ReadText(args, "orientation") ?? "auto"} way up, the content "
            + $"{(fit == PdfContentFit.Scale ? "scaled to fit" : "kept its size")}. The user can undo it, and keeps it by saving the PDF.");
    }

    /// <summary><c>pdf_save</c> and <c>pdf_save_as</c>: the document written, over its file or as a new one.</summary>
    private async Task<ToolResult> SaveToolAsync(string? target)
    {
        if (!_opened) return Unreadable();
        if (IsSaving) return ToolResult.Error($"{FileName} is already being saved.");

        if (target is null)
        {
            if (!IsDirty) return ToolResult.Ok("nothing to save", $"{FileName} has no unsaved edits.");
        }
        else
        {
            if (!Path.IsPathRooted(target) || !string.Equals(Path.GetExtension(target), ".pdf", StringComparison.OrdinalIgnoreCase))
                return ToolResult.Error("'path' is a full path ending in .pdf.");
            if (await _vfs.ExistsAsync(target)) return ToolResult.Error($"{target} already exists; choose a path of a file that is not there.");
        }

        await _shell.RunOnUiAsync(async () =>
        {
            await SaveToAsync(target);
            return true;
        });

        return IsDirty
            ? ToolResult.Error($"{FileName} was not saved: the user declined what a save would change, or it could not be written.")
            : ToolResult.Ok(target is null ? $"saved {FileName}" : $"saved as {FileName}", $"Saved the document as {_path}.");
    }

    /// <summary><c>pdf_extract_images</c>: the images written into a folder, as the user's Extract images writes them.</summary>
    private async Task<ToolResult> ExtractImagesToolAsync(string? folder)
    {
        if (!_opened) return Unreadable();
        if (folder is null || !Path.IsPathRooted(folder)) return ToolResult.Error("'folder' is a full path.");
        if (!await _vfs.IsDirectoryAsync(folder)) return ToolResult.Error($"There is no folder {folder}.");

        await _shell.RunOnUiAsync(async () =>
        {
            await ExtractImagesToAsync(folder);
            return true;
        });
        return ToolResult.Ok($"extracting the images into {folder}", $"The images of {FileName}, as it now stands, are being written into {folder}; the shell says when it is done.");
    }

    /// <summary><c>pdf_convert</c>: the whole document handed to a conversion, which opens its result beside the tab.</summary>
    private async Task<ToolResult> ConvertToolAsync(JsonObject args, CancellationToken ct)
    {
        if (!_opened || PageCount == 0) return Unreadable();

        var to = ReadText(args, "to");
        var conversion = to is null
            ? (Conversions.Count == 1 ? Conversions[0] : null)
            : Conversions.FirstOrDefault(offered => string.Equals(offered.To, to, StringComparison.OrdinalIgnoreCase));
        if (conversion is null)
            return ToolResult.Error($"Say what to convert into with 'to': {string.Join(", ", Conversions.Select(offered => offered.To))}.");

        using (var offer = _shell.OfferModels(conversion.Models))
        {
            if (!offer.IsReady)
                return ToolResult.Error($"Converting into {conversion.To} runs on models that are not on this machine yet. The user starts their download from Convert in the toolbar.");
        }

        await _shell.RunOnUiAsync(() =>
        {
            Begin(conversion);
            return Task.FromResult(true);
        });
        return ToolResult.Ok($"converting into {conversion.To}", $"Converting all {PageCount} page(s) of {FileName} into {conversion.Title}; the result opens beside this tab when it is done.");
    }
}
