using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Model;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Plugins;
using System;
using System.Collections.Generic;
using System.IO;

namespace Nexaflow.Features.Writing;

/// <summary>
/// Registers the Writing page with <see cref="FeatureManager"/>: one document of flowing text — Markdown, rich text, or a plain text file opened
/// as writing — in the format a sub-feature supplies (<see cref="IWritingFormat"/>). Accepts a "path" page parameter (the file — a package,
/// such as a Markdown Package, is edited unpacked and packed again on save); an optional "format" naming the kind of document to open it as,
/// where its extension should not decide; an optional "&gt;"-joined "heading" to scroll to or saved reference "place" to land on; and an
/// optional "draft" — the folder a document made for the reader and kept in a temp folder is offered to be saved in. A document saved as
/// another file moves its tab with it, and an unsaved one marks its tab.
/// </summary>
/// <param name="formats">The formats the Writing sub-features supply, each loaded the first time a document of it is opened.</param>
public sealed class WritingTabRegistration(IShellServices shell, IAIService ai, IVirtualFileSystem vfs, IPrinting printing,
                                           IReadOnlyList<ISubfeatureHandle<IWritingFormat>> formats) : IPageRegistration
{
    public static string StaticPageKind => "Writing";
    public string PageKind => StaticPageKind;

    /// <summary>The kind of document to open the file as — a format's id — where its extension should not decide.</summary>
    public const string FormatParameter = "format";

    /// <summary>A saved reference to land on in the document — <c>heading:getting-started</c>.</summary>
    public const string PlaceParameter = "place";

    public IReadOnlyList<PageParameter> Parameters =>
    [
        new("path", "Full path of the document to open: a Markdown file or Markdown Package (.mdz), a rich text file (.rtf), or a text file.", OnDisk: true),
        new(FormatParameter, "The kind of document to open it as — markdown, rtf or text — where its extension should not decide.", Required: false),
        new("heading", "Headings to scroll to, outermost first, joined by '>'.", Required: false),
        new(PlaceParameter, "A saved reference to land on, such as heading:getting-started.", Required: false),
    ];

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        var filePath = pageParams?.GetValueOrDefault("path") ?? "";
        var format   = FormatFor(filePath, pageParams?.GetValueOrDefault(FormatParameter));
        var title    = vfs.GetDisplayName(filePath);
        var heading  = pageParams?.GetValueOrDefault("heading") is { Length: > 0 } h
            ? h.Split('>', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : null;
        var draft    = pageParams?.GetValueOrDefault("draft") is { Length: > 0 } d ? d : null;
        var place    = pageParams?.GetValueOrDefault(PlaceParameter) is { Length: > 0 } p ? p : null;
        var page = new Page
        {
            Title          = title,
            Icon           = "📝",
            // Where in the document to land says nothing about which document it is: a tab open on it is brought forward and moved there.
            LocationParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "heading", PlaceParameter },
        };
        page.ViewModelFactory = () =>
        {
            var viewModel = new WritingViewModel(format, filePath, shell, vfs, heading, draft, ai, place, printing);
            viewModel.Moved        += moved => Follow(page, moved, format);
            viewModel.DirtyChanged += dirty => page.Title = (dirty ? "*" : "") + vfs.GetDisplayName(viewModel.FilePath);
            page.Closed            += (_, _) => viewModel.Release();
            return viewModel;
        };
        page.SetFileBreadcrumbs(filePath, title);
        return page;
    }

    /// <summary>
    /// The format to open <paramref name="path"/> as: the one <paramref name="named"/>, where it names one; otherwise the first, in the order
    /// the sub-features ask for, whose extensions take the file's — loading each it asks, so a page names its format where it can — and plain
    /// text where none does.
    /// </summary>
    internal IWritingFormat FormatFor(string path, string? named)
    {
        if (named is { Length: > 0 })
        {
            if (string.Equals(named, PlainWritingFormat.FormatId, StringComparison.OrdinalIgnoreCase)) return PlainWritingFormat.Instance;
            if (formats.FirstOrDefault(handle => string.Equals(handle.Id, named, StringComparison.OrdinalIgnoreCase)) is { } chosen) return chosen.Value;
        }

        return WritingFormats.Claiming(formats, path) ?? PlainWritingFormat.Instance;
    }

    /// <summary>The tab is the file the document now is: named after it, reopened as it in the same format, its crumbs its folders.</summary>
    private void Follow(Page page, string path, IWritingFormat format)
    {
        page.Title      = vfs.GetDisplayName(path);
        page.PageParams = new Dictionary<string, string> { ["path"] = path, [FormatParameter] = format.Id };
        page.SetFileBreadcrumbs(path, page.Title);
    }
}
