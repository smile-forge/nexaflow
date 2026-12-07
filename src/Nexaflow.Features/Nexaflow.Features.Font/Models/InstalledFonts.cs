using System.Text.RegularExpressions;
using Microsoft.Win32;
using SkiaSharp;

namespace Nexaflow.Features.Font.Models;

/// <summary>
/// The font families installed on this machine, as the system's font manager lists them — the same list, by the same names, the
/// shell draws text from — and each family's faces, read from the font store as bytes and described by <see cref="OpenTypeReader"/>.
/// The family list is read once, off the calling thread, and kept; a family's faces are read whenever asked for, and kept by
/// whoever asked (<see cref="LoadedFont"/>), so an installed font is held only while it is on a list.
/// </summary>
public sealed partial class InstalledFonts
{
    private readonly Lazy<Task<IReadOnlyList<string>>> _families = new(() => Task.Run(ListFamilies));
    private readonly Lazy<IReadOnlyDictionary<string, string>> _files = new(ReadFontStore, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Every installed family's name, sorted as a reader looks for one.</summary>
    public Task<IReadOnlyList<string>> FamilyNamesAsync() => _families.Value;

    /// <summary>
    /// The faces of the installed <paramref name="family"/> — one per style the font manager offers, each read from the file that
    /// holds it (its own face where the file is a collection). A variable font's named instances share one set of outlines, so a
    /// face that is already listed is not listed again.
    /// </summary>
    public IReadOnlyList<FontFace> ReadFaces(string family)
    {
        var faces = new List<FontFace>();
        using var styles = SKFontManager.Default.GetFontStyles(family);
        if (styles is null) return faces;

        for (var i = 0; i < styles.Count; i++)
        {
            using var typeface = styles.CreateTypeface(i);
            if (typeface is null) continue;

            using var stream = typeface.OpenStream(out var index);
            if (stream is null) continue;

            var all = OpenTypeReader.ReadFaces(ReadAll(stream));
            var face = all[Math.Clamp(index, 0, all.Count - 1)];
            if (faces.Any(f => f.FullName == face.FullName && f.Weight == face.Weight && f.Slant == face.Slant && f.WidthClass == face.WidthClass))
                continue;

            face.FilePath = face.FullName is { } full && _files.Value.TryGetValue(full, out var file) ? file : null;
            faces.Add(face);
        }
        return faces;
    }

    private static IReadOnlyList<string> ListFamilies() =>
        SKFontManager.Default.GetFontFamilies()
            .Where(name => !string.IsNullOrWhiteSpace(name) && !name.StartsWith('@'))   // '@' names are the vertical CJK variants
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static byte[] ReadAll(SKStreamAsset stream)
    {
        using var data = SKData.Create(stream);
        return data?.ToArray() ?? throw new InvalidDataException("The font store gave a face no bytes.");
    }

    /// <summary>
    /// Which file each installed face is in, by its full name, from the font store's registry (the machine's and this user's): a
    /// value is named by the face — "Arial Bold (TrueType)", or "Cambria &amp; Cambria Math (TrueType)" for a collection — and holds
    /// its file, relative to the Fonts folder unless it is a path of its own.
    /// </summary>
    private static IReadOnlyDictionary<string, string> ReadFontStore()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var fontsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var store = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts");
            if (store is null) continue;

            foreach (var name in store.GetValueNames())
            {
                if (store.GetValue(name) is not string file || file.Length == 0) continue;
                var path = Path.IsPathRooted(file) ? file : Path.Combine(fontsFolder, file);
                foreach (var face in KindSuffix().Replace(name, "").Split(" & "))
                    files.TryAdd(face.Trim(), path);
            }
        }
        return files;
    }

    [GeneratedRegex(@"\s*\([^)]*\)\s*$")]
    private static partial Regex KindSuffix();
}
