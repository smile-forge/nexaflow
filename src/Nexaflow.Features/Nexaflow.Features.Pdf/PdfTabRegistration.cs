using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Markdown.Layout.Printing;
using System.Collections.Generic;
using System.IO;

namespace Nexaflow.Features.Pdf;

/// <summary>
/// Registers the PDF reader page. Takes the document's path, and optionally the page to open at, so a
/// deep link from elsewhere ("see page 42 of the spec") lands where it means to. The document's pages are offered to what the
/// features convert pages into — Markdown, where page reading runs — and their text read for the assistant. A document's images
/// are published on the runtime's file system while its tab is open, for the image editor to open and save.
/// </summary>
public sealed class PdfTabRegistration(IShellServices shell, PdfConfig config, IVirtualFileSystem vfs, ILocationPublisher publisher,
                                       IPrinting printing, IContentConversions conversions, IPageTexts? texts = null) : IPageRegistration
{
    public static string StaticPageKind => "Pdf";
    public string PageKind => StaticPageKind;

    public IReadOnlyList<PageParameter> Parameters =>
    [
        new("path", "Full path to a .pdf file.", OnDisk: true),
        new("page", "1-based page to open at.", Required: false),
    ];

    public Page CreatePageDefinition(Dictionary<string, string>? pageParams = null)
    {
        var path  = pageParams?.GetValueOrDefault("path") ?? string.Empty;
        var title = vfs.GetDisplayName(path);

        var page = new Page
        {
            Icon  = "📕",
            Title = string.IsNullOrEmpty(title) ? "PDF" : title,
        };

        page.ViewModelFactory = () =>
        {
            var vm = new PdfViewModel(path, shell, vfs, config, conversions, texts, publisher, page, printing);

            // Unsaved page edits ride on the tab's title; a Save As makes the tab that file.
            vm.DirtyChanged += dirty => page.Title = (dirty ? "*" : string.Empty) + vm.FileName;
            vm.Moved        += moved => Follow(page, moved);

            if (pageParams?.GetValueOrDefault("page") is { } raw && int.TryParse(raw, out var at))
                vm.OpenAtPage(at);

            return vm;
        };

        if (!string.IsNullOrEmpty(path)) page.SetFileBreadcrumbs(path, title);
        return page;
    }

    private void Follow(Page page, string path)
    {
        page.Title      = vfs.GetDisplayName(path);
        page.PageParams = new Dictionary<string, string> { ["path"] = path };
        page.SetFileBreadcrumbs(path, page.Title);
    }
}
