namespace Nexaflow.Features.Dicom.Models;

/// <summary>The armed measurement/annotation tool. <see cref="Probe"/> is a hover readout, not a committed
/// annotation.</summary>
public enum MeasurementTool
{
    None,
    Length,
    Angle,
    Rectangle,
    Ellipse,
    Probe,
}

/// <summary>What each tool asks of the image before it has a shape.</summary>
public static class MeasurementToolShapes
{
    /// <summary>The clicks a tool collects before it commits: two ends of a length, two arms and the vertex of an angle, two
    /// opposite corners of a region. None for panning or the probe, which place nothing.</summary>
    public static int PointsNeeded(this MeasurementTool tool) => tool switch
    {
        MeasurementTool.Length => 2,
        MeasurementTool.Angle => 3,
        MeasurementTool.Rectangle or MeasurementTool.Ellipse => 2,
        _ => 0,
    };
}

/// <summary>
/// A committed annotation on one frame of an image. <see cref="Points"/> are in <b>image space</b> (source-pixel coordinates), so
/// the overlay re-projects them correctly under any zoom or pan. <see cref="Label"/> is the computed readout (mm / degrees /
/// mm² + HU).
/// </summary>
public sealed record Measurement(MeasurementTool Tool, IReadOnlyList<ImagePoint> Points, string Label);
