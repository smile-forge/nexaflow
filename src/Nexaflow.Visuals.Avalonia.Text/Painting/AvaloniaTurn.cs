using Avalonia;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>A turn, as the matrix Avalonia pushes — made once with the piece, so painting it again pushes what was made.</summary>
public sealed class AvaloniaTurn(LayoutMatrix matrix) : LayoutTurn
{
    public Matrix Transform { get; } = matrix.ToAvalonia();

    public override LayoutMatrix Matrix { get; } = matrix;
}

/// <summary>
/// The pixel grid a piece's edges land on, across and down, in its own frame — kept as the lines themselves, since Avalonia has no
/// guideline sets: the painter snaps the frame so the outermost of them fall on whole device pixels (<see cref="AvaloniaPainter"/>).
/// </summary>
public sealed class AvaloniaGuides(double[] across, double[] down) : LayoutGuides
{
    public double[] Across { get; } = across;

    public double[] Down { get; } = down;
}
