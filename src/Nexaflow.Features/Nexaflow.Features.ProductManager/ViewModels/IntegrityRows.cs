using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Model;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>What a row's badge says about it, which the view gives a colour: broken, something to act on, or something to
/// look at.</summary>
public enum RowTone { Danger, Accent, Warning }

/// <summary>
/// A clickable count tile shown on the <em>product root</em>, in the slot a node uses for its properties. Open-ended:
/// integrity is the first, and another metric is one more tile in <c>ProductViewModel.RootWidgets</c>.
/// </summary>
public partial class CountWidget(string icon, string label, int count, Action open) : ObservableObject
{
    public string Icon { get; } = icon;
    public string Label { get; } = label;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlarming))]
    private int _count = count;

    /// <summary>A non-zero count reads as a problem; zero is the calm, healthy state.</summary>
    public bool IsAlarming => Count > 0;

    [RelayCommand] private void Open() => open();
}

/// <summary>
/// A row of the Integrity list — a broken snaplink (<see cref="IntegrityIssueItem"/>), a coverage suggestion
/// (<see cref="CoverageAdvisoryItem"/>) or a stale ast (<see cref="SnaplinkAdvisoryItem"/>). One list, one count, one
/// filter; they differ in the badge's tone and in what the detail pane offers.
/// </summary>
public interface IIntegrityRow
{
    string NodeId { get; }
    string NodeTitle { get; }
    /// <summary>Badge one — "node" or the concern tag the row is about.</summary>
    string Scope { get; }
    /// <summary>Badge two — the short kind ("missing file", "not linked", …).</summary>
    string Kind { get; }
    /// <summary>The line under the title.</summary>
    string Detail { get; }
    /// <summary>True for a suggestion (non-gating), false for a broken snaplink (gating).</summary>
    bool IsAdvisory { get; }
    /// <summary>The Kind badge's tone — danger for a broken link, accent for one the page can fix, warning otherwise.</summary>
    RowTone Tone { get; }
    /// <summary>The text the free-text filter matches.</summary>
    string FilterText { get; }
}

/// <summary>
/// One broken snaplink: the diagnosis, and the link's target as <em>editable</em> fields so it can be re-pointed in place.
/// </summary>
/// <remarks>
/// <see cref="Live"/> is the <see cref="Snaplink"/> instance inside the loaded tree — writing back goes straight to it. A
/// row restored from a saved report that no longer binds to a live link (the tree changed underneath) has none and is
/// read-only until the rescan lands, because writing to a detached copy would silently lose the edit.
/// </remarks>
public partial class IntegrityIssueItem : ObservableObject, IIntegrityRow
{
    /// <summary>Heading paths are edited as one line; this joins and splits the levels.</summary>
    public const string TitlePathSeparator = " > ";

    public IntegrityIssueItem(IntegrityIssue issue, Snaplink? live)
    {
        Issue = issue;
        Live  = live;

        var link   = live ?? issue.Link;
        _doc       = link.Doc ?? string.Empty;
        _class     = link.Class ?? string.Empty;
        _method    = link.Method ?? string.Empty;
        _titlePath = link.TitlePath is { Count: > 0 } tp ? string.Join(TitlePathSeparator, tp) : string.Empty;
        _target    = link.Target ?? string.Empty;

        SetDiagnosis(issue.Kind, issue.Detail);
    }

    public IntegrityIssue Issue { get; }
    public Snaplink? Live { get; }

    public bool IsAdvisory => false;
    public RowTone Tone => RowTone.Danger;
    public string FilterText => $"{NodeTitle} {Scope} {Kind} {Detail} {Doc}";

    public string NodeId    => Issue.NodeId;
    public string NodeTitle => Issue.NodeTitle;
    public string Scope     => Issue.Scope;

    public string LinkType => (Live ?? Issue.Link).Type;
    public bool IsUrl      => LinkType == "url";
    public bool IsMarkdown => LinkType == "markdown";
    public bool IsCode     => !IsUrl && !IsMarkdown;

    /// <summary>False for a row restored from a stale report — its actions stay off rather than lose an edit.</summary>
    public bool CanEdit => Live is not null;

    // The diagnosis refreshes in place when an edit is applied and the link re-checked.
    [ObservableProperty] private string _kind = string.Empty;
    [ObservableProperty] private string _detail = string.Empty;

    // The target's fields (only those its link type uses are shown).
    [ObservableProperty] private string _doc;
    [ObservableProperty] private string _class;
    [ObservableProperty] private string _method;
    [ObservableProperty] private string _titlePath;
    [ObservableProperty] private string _target;

    /// <summary>Copies the edited fields onto the live link. Nothing for a detached row.</summary>
    public void WriteBack()
    {
        if (Live is null) return;
        Live.Doc    = Blank(Doc);
        Live.Class  = Blank(Class);
        Live.Method = Blank(Method);
        Live.Target = Blank(Target);
        Live.TitlePath = string.IsNullOrWhiteSpace(TitlePath)
            ? null
            : [.. TitlePath.Split('>', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    public void SetDiagnosis(IntegrityKind kind, string detail)
    {
        Kind   = KindLabel(kind);
        Detail = detail;
    }

    private static string? Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static string KindLabel(IntegrityKind kind) => kind switch
    {
        IntegrityKind.MissingDoc         => Str.Get("ProductManager.Integrity.Kind.MissingDoc"),
        IntegrityKind.MissingFile        => Str.Get("ProductManager.Integrity.Kind.MissingFile"),
        IntegrityKind.WorktreePath       => Str.Get("ProductManager.Integrity.Kind.WorktreePath"),
        IntegrityKind.MissingHeading     => Str.Get("ProductManager.Integrity.Kind.MissingHeading"),
        IntegrityKind.MissingClass       => Str.Get("ProductManager.Integrity.Kind.MissingClass"),
        IntegrityKind.MissingMethod      => Str.Get("ProductManager.Integrity.Kind.MissingMethod"),
        IntegrityKind.EmptyTarget        => Str.Get("ProductManager.Integrity.Kind.EmptyTarget"),
        IntegrityKind.InvalidUrl         => Str.Get("ProductManager.Integrity.Kind.InvalidUrl"),
        IntegrityKind.MissingNode        => Str.Get("ProductManager.Integrity.Kind.MissingNode"),
        IntegrityKind.MissingSnaplink    => Str.Get("ProductManager.Integrity.Kind.MissingSnaplink"),
        IntegrityKind.StaleCoverageNode  => Str.Get("ProductManager.Integrity.Kind.StaleCoverageNode"),
        IntegrityKind.UnlinkedProject    => Str.Get("ProductManager.Integrity.Kind.UnlinkedProject"),
        IntegrityKind.StaleCoverageBuild => Str.Get("ProductManager.Integrity.Kind.StaleCoverageBuild"),
        _                                => kind.ToString()
    };
}

/// <summary>
/// A non-gating coverage suggestion: a test declares (<c>[CoversNode]</c>) that it covers a node the tree has not linked to
/// it, or names a node id the tree no longer has. One the page can add becomes a snaplink with one click.
/// </summary>
public sealed class CoverageAdvisoryItem(CoverageAdvisory advisory) : IIntegrityRow
{
    public CoverageAdvisory Advisory { get; } = advisory;

    public bool IsUnknownNode => Advisory.Kind == CoverageAdvisoryKind.UnknownNode;

    public string NodeId    => Advisory.NodeId;
    public string NodeTitle => IsUnknownNode ? Str.Format("ProductManager.Integrity.Row.UnknownNodeFormat", Advisory.NodeId) : Advisory.NodeTitle;
    public string Scope     => "tests";
    public string Kind      => IsUnknownNode ? Str.Get("ProductManager.Integrity.Row.StaleId") : Str.Get("ProductManager.Integrity.Row.NotLinked");

    /// <summary>The declaring test — <c>Class.Method</c>, or the class for a class-level declaration.</summary>
    public string TestDisplay => string.IsNullOrEmpty(Advisory.Method)
        ? CoverageAdvisory.SimpleName(Advisory.Class)
        : $"{CoverageAdvisory.SimpleName(Advisory.Class)}.{Advisory.Method}";

    public string File => Advisory.File.Length > 0 ? Advisory.File : Str.Get("ProductManager.Integrity.Row.SourceUnresolved");

    public string Detail => $"{TestDisplay}  ·  {File}";

    public bool CanAdd => Advisory.CanAdd;

    public bool IsAdvisory => true;
    public RowTone Tone => CanAdd ? RowTone.Accent : RowTone.Warning;
    public string FilterText => $"{NodeTitle} {Scope} {Kind} {TestDisplay} {File}";
}

/// <summary>
/// A stale <em>ast</em>: a link whose file and class are sound but whose finer element target no longer resolves.
/// Non-gating, like a coverage suggestion — and often already knowing the answer, which the row carries when it does.
/// </summary>
public sealed class SnaplinkAdvisoryItem(SnaplinkAdvisory advisory) : IIntegrityRow
{
    public SnaplinkAdvisory Advisory { get; } = advisory;

    public string NodeId    => Advisory.NodeId;
    public string NodeTitle => Advisory.NodeTitle;
    public string Scope     => Advisory.Concern ?? "node";
    public string Kind      => Str.Get("ProductManager.Integrity.Row.StaleAst");

    public string Detail => HasSuggestion
        ? Str.Format("ProductManager.Integrity.Row.StaleAstDetailFormat", Advisory.Current, Advisory.Doc, Advisory.Suggestion)
        : Str.Format("ProductManager.Integrity.Row.StaleAstNoMatchFormat", Advisory.Current, Advisory.Doc);

    /// <summary>Whether the one-click fix re-points the link; without one the honest fix is to clear it.</summary>
    public bool HasSuggestion => Advisory.Suggestion is { Length: > 0 };

    public bool IsAdvisory => true;

    // Accent when it can be re-pointed, warning when all there is to do is drop a value that means nothing.
    public RowTone Tone => HasSuggestion ? RowTone.Accent : RowTone.Warning;
    public string FilterText => $"{NodeTitle} {Scope} {Kind} {Advisory.Current} {Advisory.Doc} {Advisory.Suggestion}";
}
