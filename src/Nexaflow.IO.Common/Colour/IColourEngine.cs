namespace Nexaflow.IO.Common.Colour;

/// <summary>
/// The system's colour engine: ICC profiles linked into transforms, and colours put through them — what a colour-managed reader draws a
/// document's colours with — and the profiles the system installs with itself. Bound once for the process
/// (<see cref="NativeBinding.ColourEngine"/>).
/// </summary>
public interface IColourEngine
{
    /// <summary>The bytes of a profile the system installs with itself, or null where it has none.</summary>
    byte[]? Installed(SystemProfile profile);

    /// <summary>
    /// The transform from the profile <paramref name="from"/> holds to the one <paramref name="to"/> holds, under <paramref name="intent"/>;
    /// null where the engine reads neither.
    /// </summary>
    IColourTransform? Link(byte[] from, byte[] to, ColourIntent intent);
}

/// <summary>A transform the engine made, safe to translate through from several threads at once.</summary>
public interface IColourTransform : IDisposable
{
    /// <summary>One colour, its components sixteen bits each in the order <paramref name="from"/> names them, as a colour of kind <paramref name="to"/>.</summary>
    ColourWords Translate(ColourWords colour, ColourKind from, ColourKind to);

    /// <summary><paramref name="pixels"/> samples laid as <paramref name="from"/>, one row, into <paramref name="into"/> laid as <paramref name="to"/>.</summary>
    void Translate(ReadOnlySpan<byte> samples, SampleLayout from, int pixels, Span<byte> into, SampleLayout to);
}

/// <summary>The profiles a system installs with itself that a reader converts through.</summary>
public enum SystemProfile
{
    /// <summary>sRGB, what a screen shows.</summary>
    Srgb,

    /// <summary>The press most documents are made for — US Web Coated (SWOP) — what device CMYK means where a document says nothing more.</summary>
    PressCmyk,
}

/// <summary>How a colour outside the target's gamut is brought into it (ICC rendering intents).</summary>
public enum ColourIntent
{
    Perceptual,
    RelativeColorimetric,
    Saturation,
    AbsoluteColorimetric,
}

/// <summary>What one colour's components are.</summary>
public enum ColourKind
{
    Gray,
    Rgb,
    Xyz,
    Lab,
    Cmyk,
}

/// <summary>How a row of samples lies in memory: a byte a component for a profile's own space, or CIELAB at sixteen bits a component.</summary>
public enum SampleLayout
{
    Gray,

    /// <summary>Red, green, blue.</summary>
    Rgb,

    /// <summary>Cyan, magenta, yellow, black.</summary>
    Cmyk,

    /// <summary>L*, a*, b*.</summary>
    Lab,

    /// <summary>X, Y, Z.</summary>
    Xyz,

    /// <summary>L*, a*, b*, sixteen bits each.</summary>
    Lab16,
}

/// <summary>One colour's components, sixteen bits each, each across its span in the encoding of its kind; unused ones are zero.</summary>
public readonly record struct ColourWords(ushort First, ushort Second, ushort Third, ushort Fourth);
