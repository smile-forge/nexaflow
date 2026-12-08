namespace Nexaflow.Features.Model3D.Models;

/// <summary>
/// An opaque sRGB colour of the model's own: a material's, or one the viewer tinted it with. It is kept free of any UI toolkit so the
/// loaders and the model can hold it off the UI thread. The view turns it into a swatch brush or a shader colour.
/// </summary>
public readonly record struct SceneColour(byte R, byte G, byte B)
{
    /// <summary>The colour of a material the file gives none, and that no tint was given either.</summary>
    public static SceneColour Untinted { get; } = new(0xD3, 0xD3, 0xD3);

    /// <summary>From linear-light channels in 0..1 (glTF's base colour factor), as the sRGB the screen shows.</summary>
    public static SceneColour FromLinear(float r, float g, float b) => new(ToByte(ToSrgb(r)), ToByte(ToSrgb(g)), ToByte(ToSrgb(b)));

    /// <summary>From channels in 0..1 that are already sRGB (Assimp's diffuse colour).</summary>
    public static SceneColour FromUnit(float r, float g, float b) => new(ToByte(r), ToByte(g), ToByte(b));

    /// <summary>The colour as <c>#RRGGBB</c>, as the inspector shows it.</summary>
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    private static float ToSrgb(float linear)
    {
        var c = Math.Clamp(linear, 0f, 1f);
        return c <= 0.0031308f ? c * 12.92f : (1.055f * MathF.Pow(c, 1f / 2.4f)) - 0.055f;
    }

    private static byte ToByte(float unit) => (byte)(unit <= 0 ? 0 : unit >= 1 ? 255 : (unit * 255f) + 0.5f);
}
