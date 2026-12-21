using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Executable.Models;
using Nexaflow.Features.Executable.Services;
using Nexaflow.IO.Pe;
using Nexaflow.Localization;

namespace Nexaflow.Features.Executable.ViewModels;

/// <summary>
/// Every piece of work too expensive to do during the initial parse: the signature verdict (calls into the OS and consults
/// catalogs), the string sweep (touches every byte), the antivirus scan, and writing resources out. The first two are triggered by
/// their tab becoming visible, and each runs once.
/// </summary>
public sealed partial class ExecutableViewModel
{
    private bool _dependenciesRequested;
    private bool _stringsRequested;
    private bool _signatureRequested;

    // ── Signature (lazy) ──────────────────────────────────────────────────────

    [ObservableProperty] private bool    _signatureLoading;
    [ObservableProperty] private string? _antivirusProduct;

    private void EnsureSignature()
    {
        if (_signatureRequested || _report is null) return;
        _signatureRequested = true;
        SignatureLoading    = true;

        _shell.QueueBackgroundTask(new SignatureTask(this), ct: _cts.Token);
    }

    private sealed class SignatureTask(ExecutableViewModel owner) : IBackgroundTask
    {
        public string Description => Str.Format("Executable.Task.VerifyingFormat", owner.FileName);

        public async Task RunAsync(CancellationToken ct)
        {
            string path = owner._localPath!;

            // Re-read with verification on rather than mutating the shared image: WinVerifyTrust may
            // consult catalogs and the cached CRL store, which is far too slow for the first paint.
            var security = await Task.Run(
                () =>
                {
                    using var verified = PeReader.Read(path, new PeReadOptions
                    {
                        IncludeImports       = false,
                        IncludeExports       = false,
                        IncludeResources     = false,
                        IncludeEntropy       = false,
                        IncludeFileHashes    = false,
                        IncludeSectionHashes = false,
                        VerifySignature      = true,
                    });
                    return verified.Security;
                }, ct);

            var products = await Task.Run(
                () => OperatingSystem.IsWindows() ? AntivirusProducts.Enumerate() : [], ct);

            ct.ThrowIfCancellationRequested();
            await owner._shell.RunOnUiAsync(() => owner.PublishSignature(security, products));
        }
    }

    private void PublishSignature(PeSecurity security, IReadOnlyList<AntivirusProduct> products)
    {
        SignatureLoading = false;
        AnalysisCards.Insert(0, PeReport.SignatureCard(security));
        AntivirusProduct = PeReport.AntivirusLine(products);
    }

    // ── Antivirus scan ────────────────────────────────────────────────────────

    [ObservableProperty] private string?       _scanResult;
    [ObservableProperty] private InspectorTone _scanTone;
    [ObservableProperty] private bool          _scanRunning;

    [RelayCommand]
    private void ScanWithAntivirus()
    {
        if (ScanRunning) return;
        ScanRunning = true;
        ScanResult  = Str.Get("Executable.Inspector.Scanning");
        ScanTone    = InspectorTone.None;

        _shell.QueueBackgroundTask(new ScanTask(this), ct: _cts.Token);
    }

    private sealed class ScanTask(ExecutableViewModel owner) : IBackgroundTask
    {
        public string Description => Str.Format("Executable.Task.ScanningFormat", owner.FileName);

        public async Task RunAsync(CancellationToken ct)
        {
            var result = await Task.Run(
                () => OperatingSystem.IsWindows()
                    ? AmsiScanner.ScanFileAsync(owner._vfs, owner.FilePath, ct)
                    : Task.FromResult(new AmsiResult(AmsiVerdict.Unavailable, 0, Str.Get("Executable.Inspector.AMSIIsOnlyAvailableOnWindows"), false)),
                ct);

            await owner._shell.RunOnUiAsync(() =>
            {
                owner.ScanRunning = false;
                owner.ScanResult  = PeReport.ScanMessage(result);
                owner.ScanTone    = PeReport.ScanTone(result);
            });
        }
    }

    // ── Strings (lazy) ────────────────────────────────────────────────────────

    [ObservableProperty] private bool   _stringsLoading;
    [ObservableProperty] private int    _minimumStringLength = PeStrings.DefaultMinimumLength;
    [ObservableProperty] private string _stringSummary = string.Empty;

    /// <summary>Every extracted run, as the sweep found them.</summary>
    private PeStringTable _strings = PeStringTable.Empty;

    /// <summary>
    /// The rows the Strings tab shows: every run, or only the matches while a search is on. Searching a string table means narrowing
    /// it to the matches — tinting forty rows somewhere inside a hundred thousand is not a result anyone can find. Swapped wholesale
    /// behind one notification rather than filled row by row, which would raise a hundred thousand change events.
    /// </summary>
    [ObservableProperty] private IReadOnlyList<InspectorRow> _stringRows = [];

    private void EnsureStrings()
    {
        if (_stringsRequested || _report is null) return;
        _stringsRequested = true;
        StringsLoading    = true;

        _shell.QueueBackgroundTask(new StringsTask(this), ct: _cts.Token);
    }

    private sealed class StringsTask(ExecutableViewModel owner) : IBackgroundTask
    {
        public string Description => Str.Format("Executable.Task.ExtractingStringsFormat", owner.FileName);

        public async Task RunAsync(CancellationToken ct)
        {
            var image = owner.Image;
            if (image is null) return;

            int minimum = owner.MinimumStringLength;
            var table   = await Task.Run(() => PeStringTable.Extract(image, owner.FilePath, minimum, ct), ct);

            ct.ThrowIfCancellationRequested();
            await owner._shell.RunOnUiAsync(() =>
            {
                owner.StringsLoading = false;
                owner.ShowStrings(table);
            });
        }
    }

    private void ShowStrings(PeStringTable table)
    {
        _strings      = table;
        StringRows    = table.Rows;
        StringSummary = table.Rows.Count > 0 || table.Minimum > 0 ? table.Summary : string.Empty;
    }

    /// <summary>Re-runs the sweep after the minimum-length filter changes.</summary>
    [RelayCommand]
    private void RefreshStrings()
    {
        // Drop any active search filter first, or the rescanned rows land behind a stale narrowing
        // and the list comes back holding rows of the sweep before.
        ClearSearch();

        _stringsRequested = false;
        ShowStrings(PeStringTable.Empty);
        EnsureStrings();
    }

    // ── Resource extraction ───────────────────────────────────────────────────

    [RelayCommand]
    private async Task ExtractResource(InspectorNode? node)
    {
        if (Image is not { } image || node?.Payload is not PeResourceNode { IsLeaf: true } resource) return;

        string type  = PeResourceFiles.TypeOf(ResourceNodes, node);
        var    bytes = PeResourceFiles.BytesOf(image, resource, type);
        if (bytes.Length == 0)
        {
            _shell.ShowError(Str.Get("Executable.Inspector.ThatResourceHasNoReadableData"));
            return;
        }

        string suggested = PeResourceFiles.SuggestedName(FileName, node, type);
        var target = await _shell.PickSaveFileAsync(suggested, [Path.GetExtension(suggested)], Path.GetDirectoryName(FilePath), bytes.Length);
        if (string.IsNullOrEmpty(target)) return;

        try
        {
            await _vfs.WriteAllBytesAsync(target, bytes, _cts.Token);
            _shell.ShowNotification(Str.Format("Executable.Resources.ExtractedOneFormat", PeReport.FormatSize(bytes.Length), Path.GetFileName(target)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _shell.ShowError(Str.Format("Executable.Resources.WriteFailedFormat", e.Message));
        }
    }

    [RelayCommand]
    private async Task ExtractAllResources()
    {
        if (Image is not { } image || ResourceNodes.Count == 0) return;

        var folder = await _shell.PickFolderAsync(Path.GetDirectoryName(FilePath));
        if (string.IsNullOrEmpty(folder)) return;

        var (written, failed) = await WriteAllResourcesAsync(folder);

        _shell.ShowNotification(failed == 0
            ? Str.Format("Executable.Resources.ExtractedAllFormat", written, folder)
            : Str.Format("Executable.Resources.ExtractedSomeFormat", written, folder, failed));
    }

    /// <summary>Writes every extractable resource into <paramref name="folder"/>, and says how many landed and how many could not be written.</summary>
    private async Task<(int Written, int Failed)> WriteAllResourcesAsync(string folder)
    {
        int written = 0, failed = 0;
        if (Image is not { } image) return (written, failed);

        foreach (var node in ResourceNodes.SelectMany(n => n.Descend()).Where(n => n.CanExtract))
        {
            if (node.Payload is not PeResourceNode resource) continue;

            string type  = PeResourceFiles.TypeOf(ResourceNodes, node);
            var    bytes = PeResourceFiles.BytesOf(image, resource, type);
            if (bytes.Length == 0) continue;

            try
            {
                await _vfs.WriteAllBytesAsync(Path.Combine(folder, PeResourceFiles.FolderName(node, type)), bytes, _cts.Token);
                written++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed++; }
        }

        return (written, failed);
    }
}
