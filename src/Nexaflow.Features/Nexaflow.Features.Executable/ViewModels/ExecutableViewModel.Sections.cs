using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Executable.Models;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Executable.ViewModels;

/// <summary>
/// What each section shows, filled from the parse's <see cref="PeReport"/> on the UI thread once the parse has landed. The work of
/// saying it is the report's; what stands here is what the view binds.
/// </summary>
public sealed partial class ExecutableViewModel
{
    // ── Overview ──────────────────────────────────────────────────────────────
    public ObservableCollection<InspectorCard> OverviewCards  { get; } = [];
    public ObservableCollection<InspectorNode> SectionNodes   { get; } = [];
    public ObservableCollection<InspectorRow>  RelocationRows { get; } = [];

    /// <summary>The binary's own icon as a whole <c>.ico</c>, for the banner to decode and show at the size it draws — null where it has none.</summary>
    [ObservableProperty] private byte[]? _iconPicture;
    [ObservableProperty] private string  _relocationSummary = string.Empty;

    // ── Imports / exports ─────────────────────────────────────────────────────
    public ObservableCollection<InspectorNode> ImportNodes { get; } = [];
    public ObservableCollection<InspectorRow>  ExportRows  { get; } = [];
    [ObservableProperty] private string  _importSummary = string.Empty;
    [ObservableProperty] private string  _exportSummary = string.Empty;
    [ObservableProperty] private string? _comSummary;

    // ── Resources ─────────────────────────────────────────────────────────────
    public ObservableCollection<InspectorNode> ResourceNodes { get; } = [];
    [ObservableProperty] private string _resourceSummary = string.Empty;

    // ── Manifest ──────────────────────────────────────────────────────────────
    public ObservableCollection<InspectorCard> ManifestCards { get; } = [];

    /// <summary>The manifest as it is written, shown read-only behind the raw toggle.</summary>
    public EditedDocument ManifestDocument { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDecodedManifest))]
    private bool _showRawManifest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDecodedManifest))]
    [NotifyPropertyChangedFor(nameof(HasNoManifest))]
    private bool _hasManifest;

    /// <summary>The decoded cards are what the tab shows of a manifest, unless its raw XML was asked for.</summary>
    public bool ShowDecodedManifest => HasManifest && !ShowRawManifest;

    public bool HasNoManifest => !HasManifest;

    [RelayCommand]
    private void ToggleRawManifest() => ShowRawManifest = !ShowRawManifest;

    // ── .NET ──────────────────────────────────────────────────────────────────
    public ObservableCollection<InspectorCard> DotnetCards { get; } = [];
    [ObservableProperty] private bool _isManaged;

    // ── Analysis ──────────────────────────────────────────────────────────────
    public ObservableCollection<InspectorCard> AnalysisCards { get; } = [];
    [ObservableProperty] private IReadOnlyList<double> _entropyBuckets = [];
    [ObservableProperty] private string _entropySummary = string.Empty;

    public ObservableCollection<InspectorRow> Diagnostics { get; } = [];

    /// <summary>Drives the diagnostics block's visibility — a clean parse shows no empty heading.</summary>
    [ObservableProperty] private bool _hasDiagnostics;

    private void Show(PeReport report)
    {
        IconPicture = report.Icon();

        Fill(OverviewCards, report.OverviewCards());
        Fill(SectionNodes, report.SectionNodes());
        Fill(RelocationRows, report.RelocationRows());
        RelocationSummary = report.RelocationSummary();

        ImportSummary = report.ImportSummary();
        Fill(ImportNodes, report.ImportNodes());
        ExportSummary = report.ExportSummary();
        Fill(ExportRows, report.ExportRows());
        ComSummary = report.ComSummary();

        ResourceSummary = report.ResourceSummary();
        Fill(ResourceNodes, report.ResourceNodes());

        HasManifest = report.HasManifest;
        if (report.HasManifest)
        {
            ManifestDocument.Load(report.ManifestXml);
            Fill(ManifestCards, report.ManifestCards());
            if (report.ManifestIsUnreadable) ShowRawManifest = true;
        }

        IsManaged = report.IsManaged;
        Fill(DotnetCards, report.DotnetCards());

        EntropyBuckets = report.EntropyBuckets;
        EntropySummary = report.EntropySummary();
        Fill(AnalysisCards, report.AnalysisCards());

        ShowDiagnostics(report);
    }

    private void ShowDiagnostics(PeReport report)
    {
        Fill(Diagnostics, report.Diagnostics());
        HasDiagnostics = Diagnostics.Count > 0;
    }

    private static void Fill<T>(ObservableCollection<T> shown, IEnumerable<T> items)
    {
        shown.Clear();
        foreach (var item in items) shown.Add(item);
    }
}
