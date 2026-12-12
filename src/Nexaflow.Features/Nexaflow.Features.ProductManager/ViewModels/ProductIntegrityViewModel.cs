using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.ProductManager.ClientTools;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Features.ProductManager.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>
/// The Integrity page: every snaplink whose target no longer exists, each selectable and repairable in place, with the
/// coverage suggestions and stale ast targets beside them. The repairs themselves are its <see cref="IntegrityLedger"/>'s;
/// what a document offers to be pointed at is its <see cref="SnaplinkTargetCatalog"/>'s.
/// </summary>
/// <remarks>
/// <para>
/// A full scan tree-sitter-parses every referenced source file — seconds of work — so it <b>never</b> runs on the UI
/// thread. The page opens at once on the last saved report (rows bound to the live tree where they still match), then a
/// <see cref="ValidateSnaplinksTask"/> refreshes them from the shell's background queue. <see cref="IsContextReady"/>
/// holds the AI send until that first scan lands.
/// </para>
/// <para>
/// Applying an edit re-checks only <em>that</em> link, so a fix is confirmed in milliseconds rather than by another
/// whole-tree scan.
/// </para>
/// </remarks>
public partial class ProductIntegrityViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IntegrityLedger _ledger;
    private readonly SnaplinkTargetCatalog _catalog;
    private readonly IShellServices _shell;
    private readonly IFileWatch? _watch;
    private IReadOnlyList<IClientTool>? _tools;

    public string ProductRoot { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    [NotifyPropertyChangedFor(nameof(CanScan))]
    [NotifyCanExecuteChangedFor(nameof(RescanCommand))]
    private bool _isScanning;

    [ObservableProperty] private string _headerLine = string.Empty;
    [ObservableProperty] private string _summaryLine = string.Empty;
    [ObservableProperty] private int _issueCount;
    [ObservableProperty] private bool _hasIssues;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveLinkCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenTargetCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenNodeCommand))]
    private IIntegrityRow? _selectedIssue;

    /// <summary>Free-text filter over node title, scope, kind and detail — 200+ rows is normal on a real tree.</summary>
    [ObservableProperty] private string _filter = string.Empty;

    /// <summary>
    /// Every row: broken snaplinks first (they gate), then the suggestions (they don't). One list, one count, one filter.
    /// </summary>
    public ObservableCollection<IIntegrityRow> Issues { get; } = [];

    /// <summary>The rows the filter lets through — what the list shows.</summary>
    public ObservableCollection<IIntegrityRow> ShownIssues { get; } = [];

    // ── Re-pointing aids: what the named document offers, and where a moved file went ──
    [ObservableProperty] private string _targetsHeader = string.Empty;

    /// <summary>Picking one writes it onto the selected row's fields — it does not save; "Apply fix" does.</summary>
    [ObservableProperty] private TargetChoice? _selectedTarget;

    /// <summary>Enables the "pick a target" list next to the class/method (or heading) fields.</summary>
    [ObservableProperty] private bool _hasTargets;

    /// <summary>Enables the "did it move?" list next to the document path.</summary>
    [ObservableProperty] private bool _hasFileSuggestions;

    public ObservableCollection<TargetChoice> AvailableTargets { get; } = [];

    /// <summary>Same-named files elsewhere under the product — the usual answer to a "missing file".</summary>
    public ObservableCollection<string> FileSuggestions { get; } = [];

    /// <summary>The tab showing this page, so what opens in the right-hand pane opens beside it.</summary>
    private readonly Page? _tab;

    /// <summary>The shell holds the AI send until the first scan has landed.</summary>
    public bool IsContextReady => !IsScanning;
    public bool CanScan => !IsScanning;

    /// <summary>This page's share in the product's live state, so its graph tools answer from the warm copy the Product page
    /// uses rather than reading the archive per call.</summary>
    private readonly ProductSession _session;

    /// <param name="tab">The tab showing this page, which what opens in the right-hand pane opens beside.</param>
    public ProductIntegrityViewModel(ProductStore store, string productRoot, IShellServices shell, Page? tab = null)
    {
        _ledger  = new IntegrityLedger(store, productRoot);
        _catalog = new SnaplinkTargetCatalog(productRoot);
        _shell   = shell;
        _tab     = tab;
        ProductRoot = productRoot;

        LoadStateAndSavedReport();

        // The tree can be edited from the Product tab while this page is open; reload, so the links written through are the
        // ones actually on disk.
        _watch = shell.WatchFile(store.TreeFilePath, () => { if (!IsScanning) LoadStateAndSavedReport(); });

        _session = ProductSession.Open(shell, productRoot);

        Rescan();
    }

    // ── Loading ──────────────────────────────────────────────────────────────

    private void LoadStateAndSavedReport()
    {
        _ledger.Reload();
        RebuildRows();
        HeaderLine = _ledger.Validated is { } when
            ? Str.Format("ProductManager.Integrity.Header.LastValidatedFormat", when)
            : Str.Get("ProductManager.Integrity.Header.NeverValidated");
    }

    private void RebuildRows()
    {
        // Keep the place: a reload after a repair lands on the next row, not back at the top of a 200-row list.
        var wasAt = SelectedIssue is null ? 0 : Math.Max(0, Issues.IndexOf(SelectedIssue));

        var report = _ledger.Report;
        var live = _ledger.LiveLinks();
        var rows = new List<IIntegrityRow>();
        for (var i = 0; i < report.Issues.Count; i++) rows.Add(new IntegrityIssueItem(report.Issues[i], live[i]));

        var brokenCount = rows.Count;
        var advisories = _ledger.CoverageAdvisories();
        rows.AddRange(advisories.Select(a => new CoverageAdvisoryItem(a)));

        // Stale ast targets ride the same non-gating channel. They come off the scan rather than a reconcile, so they are here
        // only once a scan has run — which is also when they are true.
        rows.AddRange(report.Advisories.Select(a => new SnaplinkAdvisoryItem(a)));

        Issues.Clear();
        foreach (var row in rows) Issues.Add(row);
        IssueCount = Issues.Count;
        HasIssues  = IssueCount > 0;
        SummaryLine = report.ScannedSnaplinks == 0 && advisories.Count == 0
            ? Str.Get("ProductManager.Integrity.Summary.NoScan")
            : Str.Format("ProductManager.Integrity.Summary.BrokenFormat", brokenCount)
              + (advisories.Count > 0
                  ? " · " + (advisories.Count == 1
                      ? Str.Format("ProductManager.Integrity.Summary.CoverageOneFormat", advisories.Count)
                      : Str.Format("ProductManager.Integrity.Summary.CoverageManyFormat", advisories.Count))
                  : "")
              + (report.Advisories.Count > 0 ? " · " + Str.Format("ProductManager.Integrity.Summary.StaleAstFormat", report.Advisories.Count) : "")
              + " · " + Str.Format("ProductManager.Integrity.Summary.ScannedFormat", report.ScannedSnaplinks, report.ScannedNodes);

        ApplyFilter();
        SelectedIssue = Issues.Count == 0 ? null : Issues[Math.Min(wasAt, Issues.Count - 1)];
    }

    // ── Re-pointing aids ─────────────────────────────────────────────────────

    partial void OnSelectedIssueChanged(IIntegrityRow? oldValue, IIntegrityRow? newValue)
    {
        if (oldValue is IntegrityIssueItem oldIssue) oldIssue.PropertyChanged -= OnRowChanged;
        if (newValue is IntegrityIssueItem newIssue) newIssue.PropertyChanged += OnRowChanged;
        RefreshTargets();
    }

    // Retyping the document path re-offers that document's targets, so fixing a moved file and then picking its class is one flow.
    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IntegrityIssueItem.Doc)) RefreshTargets();
    }

    /// <summary>A picked target fills the selected row's fields; the reader still presses "Apply fix" to save.</summary>
    partial void OnSelectedTargetChanged(TargetChoice? value)
    {
        if (value is null || SelectedIssue is not IntegrityIssueItem { CanEdit: true } row) return;
        if (value.TitlePath is not null)
            row.TitlePath = string.Join(IntegrityIssueItem.TitlePathSeparator, value.TitlePath);
        else
        {
            row.Class  = value.Class ?? string.Empty;
            row.Method = value.Method ?? string.Empty;
        }
    }

    /// <summary>Lists what the named document can be pointed at — or, when it is gone, where it went.</summary>
    private void RefreshTargets()
    {
        SelectedTarget = null;
        var offer = SelectedIssue is IntegrityIssueItem { IsUrl: false, Doc: { Length: > 0 } doc } && !string.IsNullOrWhiteSpace(doc)
            ? _catalog.For(doc)
            : new DocumentTargets([], [], string.Empty);

        AvailableTargets.SyncTo(offer.Targets);
        FileSuggestions.SyncTo(offer.MovedTo);
        TargetsHeader      = offer.Header;
        HasTargets         = AvailableTargets.Count > 0;
        HasFileSuggestions = FileSuggestions.Count > 0;
    }

    /// <summary>Points the row at a suggested file; its targets reload with it.</summary>
    [RelayCommand]
    private void UseSuggestion(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || SelectedIssue is not IntegrityIssueItem { CanEdit: true } row) return;
        row.Doc = relativePath;   // raises PropertyChanged → RefreshTargets
    }

    // ── Filtering ────────────────────────────────────────────────────────────

    partial void OnFilterChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var term = Filter.Trim();
        ShownIssues.SyncTo(term.Length == 0
            ? Issues
            : [.. Issues.Where(r => r.FilterText.Contains(term, StringComparison.OrdinalIgnoreCase))]);
    }

    // ── Scanning (background) ────────────────────────────────────────────────

    /// <summary>Queues a full rescan on the shell's background queue; the rows swap in when it lands.</summary>
    [RelayCommand(CanExecute = nameof(CanScan))]
    private void Rescan()
    {
        IsScanning = true;
        HeaderLine = Str.Get("ProductManager.Integrity.Header.Validating");

        var task = new ValidateSnaplinksTask(_ledger.State, ProductRoot);
        _shell.QueueBackgroundTask(task, ok =>          // onComplete runs on the UI thread
        {
            IsScanning = false;
            if (!ok || task.Result is null)
            {
                HeaderLine = Str.Get("ProductManager.Integrity.Header.ValidationFailed");
                return;
            }

            _ledger.Adopt(task.Result);
            RebuildRows();
            HeaderLine = Str.Format("ProductManager.Integrity.Header.ValidatedNowFormat", DateTime.Now);
        });
    }

    // ── Suggestions ──────────────────────────────────────────────────────────

    /// <summary>Turns a "declared but unlinked" suggestion into a real <c>tests</c> snaplink on its node.</summary>
    [RelayCommand]
    private void AddDeclaredLink(CoverageAdvisoryItem? item)
    {
        item ??= SelectedIssue as CoverageAdvisoryItem;
        if (item is null || _ledger.AddDeclaredLink(item.Advisory) is not { } promoted) return;

        var title = _ledger.State.Nodes[item.Advisory.NodeId].Title;
        LoadStateAndSavedReport();   // re-reads the tree just written and re-reconciles: the suggestion is gone
        _shell.ShowNotification(promoted
            ? Str.Format("ProductManager.Integrity.Notify.LinkedDoneFormat", item.TestDisplay, title)
            : Str.Format("ProductManager.Integrity.Notify.LinkedFormat", item.TestDisplay, title));
    }

    /// <summary>A stale <c>ast</c>: re-pointed at what the scan found, else cleared.</summary>
    [RelayCommand]
    private void FixAst(SnaplinkAdvisoryItem? item)
    {
        item ??= SelectedIssue as SnaplinkAdvisoryItem;
        if (item is null || !_ledger.FixAst(item.Advisory)) return;

        LoadStateAndSavedReport();
        _shell.ShowNotification(item.HasSuggestion
            ? Str.Format("ProductManager.Integrity.Notify.RepointedFormat", item.Advisory.Suggestion)
            : Str.Get("ProductManager.Integrity.Notify.AstCleared"));
    }

    // ── Repair ───────────────────────────────────────────────────────────────

    private bool CanRepair => SelectedIssue is IntegrityIssueItem { CanEdit: true };

    /// <summary>Writes the edited target to the live link, saves, and re-checks just that link.</summary>
    [RelayCommand(CanExecute = nameof(CanRepair))]
    private void Apply()
    {
        if (SelectedIssue is not IntegrityIssueItem { CanEdit: true } row) return;

        row.WriteBack();
        var check = _ledger.Recheck(row.Issue, row.Live!);
        switch (check.Verdict)
        {
            case LinkVerdict.Sound:
                Resolved(Str.Get("ProductManager.Integrity.Notify.Fixed"));
                return;

            // Nothing was established. The row still leaves the list — it is no longer *provably* broken, which is all the
            // report claims — but "fixed" would report a check that never ran.
            case LinkVerdict.Unverifiable:
                Resolved(Str.Format("ProductManager.Integrity.Notify.UnverifiedFormat", IntegrityLedger.WhyUnverifiable(row.Live!)));
                return;
        }

        row.SetDiagnosis(check.Kind, check.Detail!);
        _shell.ShowNotification(Str.Format("ProductManager.Integrity.Notify.StillBrokenFormat", check.Detail));
    }

    /// <summary>Drops the broken link altogether.</summary>
    [RelayCommand(CanExecute = nameof(CanRepair))]
    private void RemoveLink()
    {
        if (SelectedIssue is IntegrityIssueItem { CanEdit: true } row && _ledger.RemoveLink(row.Issue, row.Live!))
            Resolved(Str.Get("ProductManager.Integrity.Notify.Removed"));
    }

    private void Resolved(string message)
    {
        LoadStateAndSavedReport();   // re-reads the tree just written and re-binds every row
        _shell.ShowNotification(message);
    }

    // Both opens land in the right pane: the reader is repairing a link here and wants the evidence beside the list.

    private bool HasSelection => SelectedIssue is not null;

    /// <summary>Focuses the row's node in the Product tab, beside this page.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void OpenNode()
    {
        if (SelectedIssue is not { } row) return;
        _shell.OpenTab(ProductManagerTabRegistration.StaticPageKind,
            new Dictionary<string, string> { ["path"] = ProductRoot, ["node"] = row.NodeId }, _tab, inRightPane: true);
    }

    private bool IsBrokenLinkSelected => SelectedIssue is IntegrityIssueItem;

    /// <summary>Opens the link's target file beside this page, so the right class or heading can be read off it.</summary>
    [RelayCommand(CanExecute = nameof(IsBrokenLinkSelected))]
    [LocalDiskOnly("a file in the product's repository, a checkout on this disk")]
    private void OpenTarget()
    {
        if (SelectedIssue is not IntegrityIssueItem { } row || string.IsNullOrWhiteSpace(row.Doc)) return;
        var full = _catalog.FullPath(row.Doc);
        if (!File.Exists(full)) { _shell.ShowError(Str.Format("ProductManager.Integrity.Error.MissingFileFormat", row.Doc)); return; }
        _shell.OpenTab(row.IsMarkdown ? "Markdown" : "Code", new Dictionary<string, string> { ["path"] = full }, _tab, inRightPane: true);
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────

    public string GetContext()
    {
        if (IsScanning) return "Product integrity: a snaplink validation scan is still running.";

        // The rows hold two kinds of thing: links that point at nothing, and suggestions, which break nothing.
        var broken    = Issues.Where(row => row is IntegrityIssueItem).ToList();
        var suggested = Issues.Where(row => row is not IntegrityIssueItem).ToList();

        var text = new System.Text.StringBuilder(broken.Count == 0
            ? $"Product integrity for '{ProductRoot}': every snaplink points at a real target."
            : $"Product integrity for '{ProductRoot}': {SummaryLine}.");
        AppendRows(text, "Broken snaplinks", broken);
        AppendRows(text, "Suggestions (nothing is broken by these)", suggested);
        return text.ToString();
    }

    private static void AppendRows(System.Text.StringBuilder text, string heading, IReadOnlyList<IIntegrityRow> rows)
    {
        const int Shown = 30;
        if (rows.Count == 0) return;

        text.Append('\n').Append(heading).Append(':');
        foreach (var row in rows.Take(Shown)) text.Append($"\n  {row.NodeId} [{row.Scope}] {row.Kind}: {row.Detail}");
        if (rows.Count > Shown) text.Append($"\n  …and {rows.Count - Shown} more.");
    }

    /// <summary>
    /// The product surface every Product view offers. This page is where the model most needs it: looking at broken
    /// snaplinks, without these it could describe the breakage but not re-point a single link.
    /// </summary>
    public IReadOnlyList<IClientTool> GetClientTools() => _tools ??= ProductTools.ForRoot(ProductRoot);

    /// <summary>The product folder — this page, the sunburst and the graph are three views of one tree.</summary>
    public string? GetSecurityContext() => ProductRoot;

    /// <summary>The product's folder, with everything under it.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(ProductRoot);

    public string? GetAiSystemPromptGuidance() =>
        "A list of snaplinks whose target no longer exists (missing file, renamed heading, undeclared " +
        "class/method, malformed URL). Each can be re-pointed by editing its target, or removed — " +
        "product_remap_snaplinks follows a file that moved, and product_validate re-checks the whole tree.";

    public void Dispose()
    {
        _watch?.Dispose();
        _session.Dispose();
    }
}
