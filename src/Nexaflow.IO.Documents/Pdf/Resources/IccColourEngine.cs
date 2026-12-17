using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Colour;
using UglyToad.PdfPig.Graphics.Colors.Icc;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// The system's colour engine (<see cref="NativeBinding.ColourEngine"/>) as the PDF reader's, PdfPig's ICC profile service: colours an
/// ICC profile describes — an ICCBased colour space, a JPEG 2000 image's own profile, the press profile device CMYK means
/// (<see cref="PdfPressCmyk"/>) — converted to sRGB through the profile under the rendering intent the page asks for. Where the system
/// has no sRGB profile to convert to, no profile is read, and a colour space falls back to its alternate, as the PDF specification
/// directs. One engine serves every document, so a profile many documents embed is read once, however many carry it.
/// <para>
/// A document's output intent is not drawn through: it says what the document was made for, and 14.11.5 leaves a reader free
/// to disregard it, as readers showing a page on a screen do.
/// </para>
/// </summary>
internal sealed class IccColourEngine : IIccProfileService
{
    private const int ProfilesKept = 64;

    /// <summary>The engine every document is read with.</summary>
    public static IccColourEngine Shared { get; } = new();

    private readonly Lazy<IccTargets?> _targets = new(static () =>
        NativeBinding.ColourEngine.Installed(SystemProfile.Srgb) is { } srgb ? new IccTargets(srgb, IccLabIdentity.Bytes) : null);
    private readonly ConcurrentDictionary<string, Lazy<IccProfileRead?>> _profiles = new();

    private IccColourEngine()
    {
    }

    public bool UseOutputIntent => false;

    public string? PreferredOutputIntentSubtype => null;

    public bool TryGetProfile(ReadOnlyMemory<byte> profileBytes, [NotNullWhen(true)] out IIccProfile? profile)
    {
        profile = Profile(profileBytes);
        return profile is not null;
    }

    /// <summary>
    /// The profile <paramref name="bytes"/> hold, or <see langword="null"/> where they hold none the engine can convert through, or
    /// the system has no sRGB profile to convert to.
    /// </summary>
    public IccProfileRead? Profile(ReadOnlyMemory<byte> bytes)
    {
        if (_targets.Value is not { } targets) return null;

        // Profiles are known by their bytes: two documents embedding the same one share it, and its transforms.
        var key = Convert.ToHexString(SHA256.HashData(bytes.Span));
        if (!_profiles.TryGetValue(key, out var read))
        {
            // Held to a few dozen; one let go here lives on in whatever colour space still converts through it.
            if (_profiles.Count >= ProfilesKept) _profiles.Clear();
            read = _profiles.GetOrAdd(key, _ => new Lazy<IccProfileRead?>(() => IccProfileRead.TryRead(bytes, targets)));
        }

        return read.Value;
    }

    /// <summary>A profile the system installs with itself, or <see langword="null"/> where it has none, or it cannot be read.</summary>
    public IccProfileRead? Installed(SystemProfile profile) => NativeBinding.ColourEngine.Installed(profile) is { } bytes ? Profile(bytes) : null;
}
