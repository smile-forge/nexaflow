namespace Nexaflow.Features.Font.Models;

/// <summary>
/// One family on the compare list, wherever it came from: a family installed on this machine, a family read from a font file
/// (a <c>.ttc</c> can hold several), or a file that could not be read, which keeps its name and says why. A file's faces are
/// known as soon as it is read; an installed family's are read from the font store the first time they are asked for, and kept.
/// <para>
/// Owned by the list that shows it: <see cref="Dispose"/> ends its <see cref="Lifetime"/>, which is how whoever drew its faces
/// knows to let them go.
/// </para>
/// </summary>
public sealed class LoadedFont : IDisposable
{
    private readonly CancellationTokenSource _life = new();
    private readonly Lazy<Task<IReadOnlyList<FontFace>>> _faces;

    private LoadedFont(string displayName, string? sourcePath, bool decoded, string? loadError, Func<Task<IReadOnlyList<FontFace>>> faces,
                       IReadOnlyList<FontFace>? knownFaces)
    {
        DisplayName = displayName;
        SourcePath = sourcePath;
        IsDecoded = decoded;
        LoadError = loadError;
        KnownFaces = knownFaces;
        _faces = new(faces, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>A family installed on this machine, its faces read from <paramref name="installed"/> when first asked for.</summary>
    public static LoadedFont Installed(string family, InstalledFonts installed) =>
        new(family, sourcePath: null, decoded: false, loadError: null, () => Task.Run(() => installed.ReadFaces(family)), knownFaces: null);

    /// <summary>A family of faces read from the file at <paramref name="sourcePath"/>; <paramref name="decoded"/> when the file was a
    /// wrapped web font unwrapped to read it.</summary>
    public static LoadedFont FromFile(string sourcePath, bool decoded, IReadOnlyList<FontFace> faces) =>
        new(faces[0].FamilyName, sourcePath, decoded, loadError: null, () => Task.FromResult(faces), faces);

    /// <summary>A file that could not be read: listed under its file name, with the reason.</summary>
    public static LoadedFont Failed(string sourcePath, string error) =>
        new(Path.GetFileName(sourcePath), sourcePath, decoded: false, error, () => Task.FromResult<IReadOnlyList<FontFace>>([]), knownFaces: []);

    public string DisplayName { get; }

    /// <summary>The file the family was read from; null for an installed family.</summary>
    public string? SourcePath { get; }

    public bool IsDecoded { get; }

    /// <summary>Why the file could not be read; null when it was.</summary>
    public string? LoadError { get; }

    public bool CanRender => LoadError is null;

    public bool IsInstalled => SourcePath is null;

    /// <summary>The faces, when they are already known — a file's — and null while an installed family's are still to be read.</summary>
    public IReadOnlyList<FontFace>? KnownFaces { get; }

    /// <summary>The family's faces: at once for a file, read off the calling thread for an installed family. Empty for a file that
    /// could not be read; an installed family whose faces cannot be read throws.</summary>
    public Task<IReadOnlyList<FontFace>> ReadFacesAsync() => _faces.Value;

    /// <summary>The face a family is represented by: its regular one, or its first.</summary>
    public static FontFace? RepresentativeOf(IReadOnlyList<FontFace> faces) => faces.FirstOrDefault(f => f.IsRegular) ?? faces.FirstOrDefault();

    /// <summary>Ends when the list lets the family go.</summary>
    public CancellationToken Lifetime => _life.Token;

    public void Dispose() => _life.Cancel();
}
