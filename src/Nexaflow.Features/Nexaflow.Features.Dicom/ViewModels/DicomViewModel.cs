using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.Features.Dicom.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Dicom.ViewModels;

/// <summary>
/// Drives the DICOM viewer tab: loads a container off the UI thread, lists its Patient→Study→Series→Instance tree, draws the selected
/// image at its window and level with cine through a multi-frame one, holds the frame's measurements (<see cref="Measure"/>), and opens
/// an encapsulated report in its own viewer with a breadcrumb back here. Patient identifiers are shown by default with a
/// <see cref="HidePatientInfo"/> toggle; the assistant is only ever given de-identified data (the <c>.Ai</c> part).
/// <para>
/// What it holds that no view needs sits beside it: the renderer (<see cref="DicomRenderer"/>), the words in the image's corners
/// (<see cref="DicomOverlayWords"/>), the standard windows (<see cref="DicomWindowPresets"/>) and the reports it took out
/// (<see cref="DicomReportShelf"/>). Frames are drawn off the UI thread one at a time — a frame asked for while one is drawing is drawn
/// next, at whatever is current then — and handed to the view as bitmaps ready to show.
/// </para>
/// </summary>
public sealed partial class DicomViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IReadOnlyList<string> _paths;
    private readonly IShellServices _shell;

    /// <summary>How the instances are read — through the runtime's file system, on disk, in an archive or on a location.</summary>
    private readonly DicomIo _io;
    private readonly Dictionary<string, string> _originParams;   // params that re-open THIS tab
    private readonly IUiTimer _cineTimer;
    private readonly DicomReportShelf _reports;
    private readonly DicomOverlayWords _overlayWords = new();
    private readonly CancellationTokenSource _cts = new();

    private DicomRenderer? _renderer;
    private IReadOnlyList<DicomNode>? _currentSeries;   // the series being scrolled (to persist W/L across it)
    private double _defaultWidth, _defaultCenter;        // the current image's native window (for Reset)

    /// <summary>The selected node being opened and first drawn — what the assistant waits on before it looks.</summary>
    private Task _showing = Task.CompletedTask;

    // The drawing of frames: one at a time, the latest request drawn next.
    private readonly object _renderGate = new();
    private bool _renderWanted, _renderLoopRunning;
    private Task _rendering = Task.CompletedTask;

    public MeasurementViewModel Measure { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoading = true;

    [ObservableProperty] private string _statusText = Str.Get("Dicom.Status.Loading");
    [ObservableProperty] private DicomContainer? _container;
    [ObservableProperty] private ObservableCollection<DicomNode> _patients = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage), nameof(HasInstance))]
    private DicomNode? _selectedNode;

    // ── DICOM tag drawer ──────────────────────────────────────────────────
    [ObservableProperty] private bool _tagsOpen;
    [ObservableProperty] private string _tagFilter = string.Empty;
    [ObservableProperty] private ObservableCollection<DicomTagItem> _tags = [];
    private IReadOnlyList<DicomTagItem> _allTags = [];

    /// <summary>True when a node with an on-disk/virtual instance is selected — gates the tag drawer.</summary>
    public bool HasInstance => SelectedNode?.FilePath is not null;

    /// <summary>The frame on screen, drawn at the current window and level; null while there is none.</summary>
    [ObservableProperty] private Bitmap? _currentBitmap;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FrameText))]
    private int _frameIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MultiFrame), nameof(LastFrameIndex), nameof(FrameText))]
    private int _frameCount = 1;

    [ObservableProperty] private bool _isCine;
    [ObservableProperty] private double _windowWidth;
    [ObservableProperty] private double _windowCenter;
    [ObservableProperty] private bool _invert;
    [ObservableProperty] private string _activePreset = DicomWindowPresets.Default;   // default | bone | lung | soft | brain | custom
    [ObservableProperty] private string _probeText = string.Empty;
    [ObservableProperty] private string _techOverlay = string.Empty;
    [ObservableProperty] private string _patientOverlay = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PatientOverlayVisible))]
    private bool _hidePatientInfo;

    /// <summary>True while an image instance is selected (gates the image-pane tools).</summary>
    public bool HasImage => SelectedNode is { Kind: DicomNodeKind.Image };

    /// <summary>Whether the PHI overlay line is shown (hidden by the toggle).</summary>
    public bool PatientOverlayVisible => !HidePatientInfo;

    public bool MultiFrame => FrameCount > 1;

    /// <summary>The last frame's index — the end of the frame slider.</summary>
    public int LastFrameIndex => FrameCount - 1;

    /// <summary>Where the cine transport is in the sequence, counted from one: "3 / 8".</summary>
    public string FrameText => $"{FrameIndex + 1} / {FrameCount}";

    public DicomViewModel(IReadOnlyList<string> paths, IShellServices shell, IVirtualFileSystem vfs, Dictionary<string, string> originParams)
    {
        _paths = paths;
        _shell = shell;
        _io    = new DicomIo(vfs);
        _originParams = originParams;
        _reports = new DicomReportShelf(_io, originParams);

        _cineTimer = shell.CreateUiTimer(TimeSpan.FromMilliseconds(100), AdvanceFrame);

        _ = LoadAsync();
    }

    // ── Loading ───────────────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        DicomContainer container;
        try
        {
            container = await Task.Run(() => DicomContainerLoader.LoadAsync(_io, _paths, _cts.Token), _cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            IsLoading = false;
            StatusText = Str.Format("Dicom.Status.LoadFailedFormat", ex.Message);
            return;
        }

        Container = container;
        Patients = container.Patients;
        container.ApplyPhiMask(HidePatientInfo);
        StatusText = container.IsEmpty ? Str.Get("Dicom.Status.Empty") : container.DisplaySummary;

        // Auto-select the first image so the pane isn't blank — before saying it has loaded, so whoever waits for that finds it.
        if (container.Images.Count > 0)
            SelectedNode = container.Images[0];
        else if (container.Patients.Count > 0)
            container.Patients[0].IsExpanded = true;

        IsLoading = false;
    }

    // ── Selection & rendering ─────────────────────────────────────────────

    partial void OnSelectedNodeChanged(DicomNode? value)
    {
        if (value is null) return;

        switch (value.Kind)
        {
            case DicomNodeKind.Image when value.FilePath is not null && value.Instance is not null:
                _showing = OpenImageAsync(value);
                LoadTagsIfOpen();
                break;
            case DicomNodeKind.Report when value.FilePath is not null:
                ClearImage();
                _ = OpenReportAsync(value);
                LoadTagsIfOpen();
                break;
            default:
                // A Patient/Study/Series container — jump to its first image so the pane and tools are live.
                if (value.SelfAndDescendants().FirstOrDefault(n => n.Kind == DicomNodeKind.Image) is { } firstImage)
                    SelectedNode = firstImage;
                break;
        }
    }

    /// <summary>Steps the selected image within its series (the wheel, the arrow keys). Clamped at the ends — no wrap.</summary>
    public void StepImage(int delta)
    {
        if (SelectedNode is not { Kind: DicomNodeKind.Image, SeriesImages: { Count: > 1 } imgs }) return;
        var i = -1;
        for (var k = 0; k < imgs.Count; k++)
            if (ReferenceEquals(imgs[k], SelectedNode)) { i = k; break; }
        if (i < 0) return;
        var next = (int)Math.Clamp((long)i + delta, 0, imgs.Count - 1);
        if (next != i) SelectedNode = imgs[next];
    }

    private async Task OpenImageAsync(DicomNode node)
    {
        StopCine();
        // Keep the window/level, invert and preset while scrolling within one series; reset them for a new one.
        var sameSeries = node.SeriesImages is not null && ReferenceEquals(node.SeriesImages, _currentSeries);
        _currentSeries = node.SeriesImages;
        try
        {
            var renderer = await Task.Run(() => DicomRenderer.OpenAsync(_io, node.FilePath!, _cts.Token), _cts.Token);
            lock (_renderGate) _renderer = renderer;
            FrameCount = Math.Max(1, renderer.Frames);
            FrameIndex = 0;
            _defaultWidth = renderer.WindowWidth;
            _defaultCenter = renderer.WindowCenter;
            if (!sameSeries)
            {
                WindowWidth = renderer.WindowWidth;
                WindowCenter = renderer.WindowCenter;
                Invert = false;
                ActivePreset = DicomWindowPresets.Default;
            }

            Measure.SetFrame(node.Instance, renderer.Dataset, 0);
            UpdateOverlays(node);
            await RenderAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            lock (_renderGate) _renderer = null;
            ShowBitmap(null);
            TechOverlay = node.Instance is { } i ? DicomOverlayWords.RenderFailed(i, ex.Message) : ex.Message;
        }
    }

    private void ClearImage()
    {
        StopCine();
        lock (_renderGate) _renderer = null;
        _currentSeries = null;
        ShowBitmap(null);
        FrameCount = 1;
        FrameIndex = 0;
        Measure.SetFrame(null, null, 0);
    }

    /// <summary>
    /// Asks for the current frame to be drawn at the current window and level. Completes once a drawing that started after this
    /// request has been shown — so the assistant, awaiting it, captures what it asked for.
    /// </summary>
    private Task RenderAsync()
    {
        lock (_renderGate)
        {
            _renderWanted = true;
            if (!_renderLoopRunning)
            {
                _renderLoopRunning = true;
                _rendering = RenderLoopAsync();
            }
            return _rendering;
        }
    }

    /// <summary>Draws while there is a request: each pass takes whatever frame, window and inversion are current when it starts.</summary>
    private async Task RenderLoopAsync()
    {
        while (true)
        {
            DicomRenderer renderer;
            int frame;
            double width, center;
            bool invert;
            lock (_renderGate)
            {
                if (!_renderWanted || _renderer is null || _cts.IsCancellationRequested)
                {
                    _renderWanted = false;
                    _renderLoopRunning = false;
                    return;
                }
                _renderWanted = false;
                (renderer, frame, width, center, invert) = (_renderer, FrameIndex, WindowWidth, WindowCenter, Invert);
            }

            try
            {
                var bitmap = await Task.Run(() =>
                {
                    renderer.WindowWidth = width;
                    renderer.WindowCenter = center;
                    renderer.Invert = invert;
                    return ToBitmap(renderer.Render(frame));
                }, _cts.Token);

                if (ReferenceEquals(renderer, _renderer) && !_cts.IsCancellationRequested)
                {
                    ShowBitmap(bitmap);
                    if (SelectedNode is { } n) UpdateOverlays(n);
                }
                else
                {
                    bitmap.Dispose();
                }
            }
            catch (OperationCanceledException) { }
            catch { /* a transient render failure leaves the previous frame up */ }
        }
    }

    /// <summary>A drawn frame as the bitmap the view shows — made here, off the UI thread, so showing it costs the view nothing.</summary>
    private static Bitmap ToBitmap(DicomFrame frame)
    {
        var pinned = GCHandle.Alloc(frame.Bgra, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pinned.AddrOfPinnedObject(),
                              new PixelSize(frame.Width, frame.Height), new Vector(96, 96), frame.Width * 4);
        }
        finally
        {
            pinned.Free();
        }
    }

    /// <summary>Puts <paramref name="bitmap"/> on screen and lets go of the one it replaces — what was drawn of that is the renderer's own.</summary>
    private void ShowBitmap(Bitmap? bitmap)
    {
        var was = CurrentBitmap;
        CurrentBitmap = bitmap;
        if (!ReferenceEquals(was, bitmap)) was?.Dispose();
    }

    private void UpdateOverlays(DicomNode node)
    {
        if (node.Instance is not { } i) { TechOverlay = string.Empty; return; }
        TechOverlay = _overlayWords.Technical(i, WindowWidth, WindowCenter, FrameIndex, FrameCount);
        PatientOverlay = _overlayWords.Patient(_renderer?.Dataset);
    }

    // ── Window / level ────────────────────────────────────────────────────

    /// <summary>The window set by hand — a right-drag over the image. No preset is lit afterwards, and the width never falls below
    /// one, where every stored value would map to the same shade.</summary>
    public void SetWindow(double width, double center)
    {
        if (_renderer is null) return;
        WindowWidth = Math.Max(1, width);
        WindowCenter = center;
        ActivePreset = DicomWindowPresets.Custom;
        _ = RenderAsync();
    }

    public void NudgeWindowLevel(double deltaWidth, double deltaCenter) => SetWindow(WindowWidth + deltaWidth, WindowCenter + deltaCenter);

    [RelayCommand]
    private void ApplyWindowPreset(string preset)
    {
        if (_renderer is null) return;

        // "default" restores the image's native window (the Reset control); an unknown key leaves the window alone.
        if (preset == DicomWindowPresets.Default)
            (WindowWidth, WindowCenter) = (_defaultWidth, _defaultCenter);
        else if (DicomWindowPresets.TryGet(preset, out var width, out var center))
            (WindowWidth, WindowCenter) = (width, center);
        else
            return;

        ActivePreset = preset;
        _ = RenderAsync();
    }

    partial void OnInvertChanged(bool value) { if (_renderer is not null) _ = RenderAsync(); }

    // ── Cine ──────────────────────────────────────────────────────────────

    partial void OnIsCineChanged(bool value)
    {
        if (value && MultiFrame) _cineTimer.Start();
        else _cineTimer.Stop();
    }

    partial void OnFrameIndexChanged(int value)
    {
        Measure.SetFrame(SelectedNode?.Instance, _renderer?.Dataset, value);
        _ = RenderAsync();
    }

    private void AdvanceFrame()
    {
        if (FrameCount <= 1) return;
        FrameIndex = (FrameIndex + 1) % FrameCount;
    }

    [RelayCommand] private void NextFrame() { if (MultiFrame) FrameIndex = (FrameIndex + 1) % FrameCount; }
    [RelayCommand] private void PrevFrame() { if (MultiFrame) FrameIndex = (FrameIndex - 1 + FrameCount) % FrameCount; }
    [RelayCommand] private void ToggleCine() => IsCine = !IsCine;

    private void StopCine() { IsCine = false; _cineTimer.Stop(); }

    // ── Measurement tools ─────────────────────────────────────────────────

    [RelayCommand] private void SetTool(string tool)
        => Measure.ActiveTool = Enum.TryParse<MeasurementTool>(tool, ignoreCase: true, out var t) ? t : MeasurementTool.None;

    [RelayCommand] private void ClearMeasurements() => Measure.Clear();

    // ── Probe (the view reports where the pointer is over the image) ─────

    public void ProbeAt(ImagePoint imagePoint) => ProbeText = Measure.ProbeAt(imagePoint) ?? string.Empty;

    /// <summary>The pointer left the image: the probe has nothing to read.</summary>
    public void ClearProbe() => ProbeText = string.Empty;

    // ── DICOM tag drawer ──────────────────────────────────────────────────

    [RelayCommand] private void ToggleTags() => TagsOpen = !TagsOpen;

    partial void OnTagsOpenChanged(bool value) { if (value) _ = LoadTagsAsync(); }
    partial void OnTagFilterChanged(string value) => ApplyTagFilter();

    private void LoadTagsIfOpen() { if (TagsOpen) _ = LoadTagsAsync(); }

    private async Task LoadTagsAsync()
    {
        if (SelectedNode?.FilePath is not { } path) { _allTags = []; Tags = []; return; }
        var hide = HidePatientInfo;
        var wording = DicomTagWording.ForDisplay();   // the drawer's words, in the shown language
        try
        {
            _allTags = await Task.Run(() => DicomTagReader.ReadAsync(_io, path, hide, wording, _cts.Token), _cts.Token);
            ApplyTagFilter();
        }
        catch (OperationCanceledException) { }
    }

    private void ApplyTagFilter()
    {
        var f = TagFilter?.Trim();
        Tags = new ObservableCollection<DicomTagItem>(string.IsNullOrEmpty(f) ? _allTags : _allTags.Where(t => t.Matches(f)));
    }

    [RelayCommand] private Task CopyTagValueAsync(DicomTagItem? tag) => CopyAsync(tag?.Value);
    [RelayCommand] private Task CopyTagNameAsync(DicomTagItem? tag) => CopyAsync(tag?.Name);
    [RelayCommand] private Task CopyTagIdAsync(DicomTagItem? tag) => CopyAsync(tag?.Tag);
    [RelayCommand] private Task CopyTagRowAsync(DicomTagItem? tag) => CopyAsync(tag?.AsRow);

    private async Task CopyAsync(string? text)
    {
        if (text is not null) await _shell.Clipboard.WriteAsync(ComposedPayload.OfText(text));
    }

    // ── PHI ───────────────────────────────────────────────────────────────

    partial void OnHidePatientInfoChanged(bool value)
    {
        Container?.ApplyPhiMask(value);
        LoadTagsIfOpen();   // re-read so identifying tag values mask/unmask
    }

    [RelayCommand] private void ToggleHidePatientInfo() => HidePatientInfo = !HidePatientInfo;

    // ── Reports (open elsewhere, breadcrumb back here) ────────────────────

    private async Task OpenReportAsync(DicomNode node)
    {
        if (node.Instance is not { IsEncapsulatedDocument: true } || node.FilePath is null)
        {
            _shell.ShowNotification(Str.Get("Dicom.Report.NoDocument"));
            return;
        }

        try
        {
            if (await _reports.ExtractAsync(node, Container, _cts.Token) is not { } report)
            {
                _shell.ShowError(Str.Get("Dicom.Report.ExtractFailed"));
                return;
            }
            _shell.HandleObject(report);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Dicom.Report.OpenFailedFormat", ex.Message));
        }
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────

    public void OnActivated() { if (IsCine && MultiFrame) _cineTimer.Start(); }
    public void OnDeactivated() => _cineTimer.Stop();

    public void Dispose()
    {
        _cts.Cancel();
        _cineTimer.Dispose();
        _reports.Dispose();
        ShowBitmap(null);
    }
}
