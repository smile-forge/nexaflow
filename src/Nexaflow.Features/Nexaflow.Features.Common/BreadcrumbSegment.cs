namespace Nexaflow.Features.Common;

/// <summary>One crumb in the breadcrumb nav bar.</summary>
public class BreadcrumbSegment
{
    public string Label { get; set; } = string.Empty;
    /// <summary>
    /// Reads the places beside the one this crumb names, itself among them, each saying how to go there as a crumb does; the
    /// crumb then carries a ▾ that lists them. Read each time the list is opened, never before. Null for a crumb with nothing
    /// beside it to offer.
    /// </summary>
    public Func<CancellationToken, Task<IReadOnlyList<BreadcrumbSegment>>>? SiblingsReader { get; set; }
    /// <summary>Optional action invoked when the crumb is clicked (same-tab navigation).</summary>
    public Action? Navigate { get; set; }
    /// <summary>
    /// When set, clicking this crumb asks the shell to open (or focus) a tab of the
    /// given page kind instead of navigating within the current tab.
    /// </summary>
    public string? TargetPageKind { get; set; }
    /// <summary>Optional parameters passed to the tab factory when <see cref="TargetPageKind"/> is set.</summary>
    public Dictionary<string, string>? TargetPageParams { get; set; }

    /// <summary>
    /// The location this crumb names — a folder, a file, a URL. Optional: a crumb that stands for something
    /// with no location of its own (a summary leaf such as "6 images", a synthetic root) leaves it null.
    /// The bar offers it as <b>Copy path</b> on right-click, so setting it is how a feature opts a crumb in; a display
    /// filter that knows the crumb's <see cref="Content"/> may restate what is copied (a distro's folder copies as its
    /// <c>wsl://</c> address).
    /// </summary>
    public string? Path { get; set; }

    /// <summary>
    /// What the crumb stands for, read by the display filters that restate how it reads
    /// (<see cref="IBreadcrumbDisplayFilter"/>) — a place in the file system (<see cref="PlaceContent"/>), say. Null for
    /// a crumb that stands for nothing a filter would know: it is drawn as <see cref="Label"/> says.
    /// </summary>
    public BreadcrumbContent? Content { get; set; }
}
