using Nexaflow.Features.Model3D.Models;

namespace Nexaflow.Features.Model3D.Loaders;

/// <summary>
/// Distinct colours used to tint materials a file doesn't colour itself, so each one is visually separable in the viewport and the
/// inspector. The view supplies the theme's categorical <c>Swatch.*</c> bank at load time, which keeps the colours theme-driven.
/// <see cref="Fallback"/> is the last-resort literal set, used only when those resources can't be resolved, e.g. in a unit test with no
/// application.
/// </summary>
public static class CategoricalPalette
{
    public static readonly IReadOnlyList<SceneColour> Fallback =
    [
        new(0x4F, 0x8E, 0xF7), // blue
        new(0x3F, 0xB9, 0x50), // green
        new(0xFF, 0x8B, 0x3D), // orange
        new(0xAB, 0x47, 0xBC), // purple
        new(0xF0, 0x62, 0x92), // pink
        new(0x29, 0xB6, 0xF6), // cyan
        new(0xE5, 0xC0, 0x7B), // amber
        new(0x2B, 0xB5, 0xA0), // teal
        new(0x9C, 0xCC, 0x65), // lime
        new(0xEF, 0x53, 0x50), // red
        new(0xE5, 0xC1, 0x00), // yellow
        new(0x87, 0x94, 0xA8), // slate
    ];
}
