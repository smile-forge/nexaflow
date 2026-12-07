namespace Nexaflow.Features.Dicom.Models;

/// <summary>
/// One frame as drawn at a window, a level and an inversion: its pixels blue, green, red and alpha, row by row, top to bottom. What
/// the renderer hands back, free of any toolkit, for the page to turn into what its view shows.
/// </summary>
public sealed record DicomFrame(int Width, int Height, byte[] Bgra);
