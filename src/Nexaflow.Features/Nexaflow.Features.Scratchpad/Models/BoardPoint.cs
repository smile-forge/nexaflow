namespace Nexaflow.Features.Scratchpad.Models;

/// <summary>
/// A point on the board, in the board's own coordinates — where a note is put, whatever zoom and pan it is being looked at through.
/// The board is endless, so either coordinate may be negative.
/// </summary>
public readonly record struct BoardPoint(double X, double Y)
{
    /// <summary>This point moved by (<paramref name="dx"/>, <paramref name="dy"/>).</summary>
    public BoardPoint Offset(double dx, double dy) => new(X + dx, Y + dy);
}
