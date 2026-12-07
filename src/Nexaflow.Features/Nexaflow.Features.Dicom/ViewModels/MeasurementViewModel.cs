using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.Features.Dicom.Services;

namespace Nexaflow.Features.Dicom.ViewModels;

/// <summary>
/// The image pane's measuring: the armed tool, the shape being drawn until it has all its points, and the committed annotations per
/// frame of an image (so switching series or frames and back restores them). Label computation and pixel sampling are delegated to
/// <see cref="MeasurementMath"/> / <see cref="PixelSampler"/>.
/// </summary>
public sealed partial class MeasurementViewModel : ObservableObject
{
    private readonly Dictionary<string, ObservableCollection<Measurement>> _byFrame = new(StringComparer.Ordinal);
    private DicomInstanceInfo? _info;
    private PixelSampler? _sampler;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PointsNeeded), nameof(IsAnnotating))]
    private MeasurementTool _activeTool = MeasurementTool.None;

    /// <summary>Committed annotations for the frame currently shown.</summary>
    [ObservableProperty] private ObservableCollection<Measurement> _current = [];

    /// <summary>The points of the shape being drawn, before it has all it needs — a fresh list on every change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDrawing))]
    private IReadOnlyList<ImagePoint> _pending = [];

    /// <summary>Points the active tool wants collected before it commits (2 length, 3 angle, 2 ROI corners).</summary>
    public int PointsNeeded => ActiveTool.PointsNeeded();

    /// <summary>A shape tool is armed: a click on the image places a point rather than starting a pan.</summary>
    public bool IsAnnotating => PointsNeeded > 0;

    /// <summary>A shape has some of its points and is waiting for the rest.</summary>
    public bool IsDrawing => Pending.Count > 0;

    partial void OnActiveToolChanged(MeasurementTool value) => CancelPending();

    /// <summary>Switches the pixel context to a specific frame of an image instance — sampled from
    /// <paramref name="dataset"/>, the instance as the renderer read it — and surfaces that frame's annotation
    /// collection. A shape half drawn on the frame left is let go.</summary>
    public void SetFrame(DicomInstanceInfo? info, FellowOakDicom.DicomDataset? dataset, int frame)
    {
        CancelPending();
        _info = info;
        _sampler = info is { IsImage: true } && dataset is not null ? new PixelSampler(info, dataset, frame) : null;

        var key = info is null ? null : $"{info.FilePath}#{frame}";
        if (key is null) { Current = []; return; }
        if (!_byFrame.TryGetValue(key, out var coll)) _byFrame[key] = coll = [];
        Current = coll;
    }

    /// <summary>
    /// A click on the image with a shape tool armed: the point is added to the shape being drawn, and the shape is committed once it
    /// has all its points. Returns the measurement that completed, if this click completed one; nothing is placed while no shape tool
    /// is armed.
    /// </summary>
    public Measurement? Place(ImagePoint point)
    {
        if (!IsAnnotating) return null;
        var points = new List<ImagePoint>(Pending) { point };
        if (points.Count < PointsNeeded)
        {
            Pending = points;
            return null;
        }
        Pending = [];
        return Commit(ActiveTool, points);
    }

    /// <summary>Lets go of a shape half drawn; true when there was one.</summary>
    public bool CancelPending()
    {
        if (Pending.Count == 0) return false;
        Pending = [];
        return true;
    }

    /// <summary>Commits a completed annotation from image-space points, computing its label.</summary>
    public Measurement Commit(MeasurementTool tool, IReadOnlyList<ImagePoint> points)
    {
        var label = tool switch
        {
            MeasurementTool.Length when points.Count >= 2 => MeasurementMath.LengthLabel(points[0], points[1], _info),
            MeasurementTool.Angle when points.Count >= 3 => MeasurementMath.AngleLabel(points[0], points[1], points[2]),
            MeasurementTool.Rectangle when points.Count >= 2 => MeasurementMath.RoiLabel(points[0], points[1], ellipse: false, _info, _sampler),
            MeasurementTool.Ellipse when points.Count >= 2 => MeasurementMath.RoiLabel(points[0], points[1], ellipse: true, _info, _sampler),
            _ => string.Empty,
        };
        var m = new Measurement(tool, points, label);
        Current.Add(m);
        return m;
    }

    /// <summary>Empties the frame shown, and lets go of a shape half drawn on it.</summary>
    public void Clear()
    {
        CancelPending();
        Current.Clear();
    }

    /// <summary>Hover readout for the pixel probe: coordinate + raw value (or HU for CT), or null.</summary>
    public string? ProbeAt(ImagePoint imagePoint)
    {
        if (_sampler is null || !_sampler.Available) return null;
        var x = (int)Math.Floor(imagePoint.X);
        var y = (int)Math.Floor(imagePoint.Y);
        var v = _sampler.Value(x, y);
        if (v is null) return null;
        return _sampler.IsHounsfield ? $"({x}, {y})  {v:0} HU" : $"({x}, {y})  {v:0}";
    }
}
