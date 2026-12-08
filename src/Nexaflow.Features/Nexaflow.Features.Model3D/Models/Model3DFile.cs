using System.IO;
using System.Text;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.Model3D.Models;

/// <summary>
/// The 3D file a page shows, and everything it says of itself. It reads the file once, off the UI thread, through the loader the
/// registry picks for its extension. That gives the scene the stage draws, the figures the footer shows, the materials and omissions
/// the inspector lists, or why it could not be shown. It describes the model to the assistant in the same terms. It knows nothing of the
/// stage: how the model is drawn (solid or wireframe) is told to it when it describes the model.
/// </summary>
public sealed class Model3DFile
{
    private readonly IVirtualFileSystem _vfs;
    private readonly ModelLoaderRegistry _registry;
    private Task? _reading;

    public Model3DFile(string path, IVirtualFileSystem vfs, ModelLoaderRegistry registry)
    {
        Path = path;
        _vfs = vfs;
        _registry = registry;
    }

    public string Path { get; }

    public string Name => _vfs.GetDisplayName(Path);

    /// <summary>What the file holds, once read; null before, and when it could not be read.</summary>
    public LoadedModel? Model { get; private set; }

    /// <summary>Why the file shows nothing, once read; null when it shows its model.</summary>
    public string? Failure { get; private set; }

    public bool IsRead { get; private set; }

    /// <summary>The file's size, as the footer shows it.</summary>
    public string SizeText { get; private set; } = string.Empty;

    /// <summary>The model's extent along X, Y and Z in its own units, as the footer shows it; empty with no geometry.</summary>
    public string DimensionsText { get; private set; } = string.Empty;

    /// <summary>
    /// Reads the file, once however often asked. Assimp and SharpGLTF read a file by its path, so a model inside a disk image or an archive
    /// is first copied to this disk (a real file passes through unchanged). The read never throws: an unreadable file leaves its reason in
    /// <see cref="Failure"/>.
    /// </summary>
    /// <param name="palette">The colours untinted materials are told apart by.</param>
    public Task ReadAsync(IReadOnlyList<SceneColour> palette) => _reading ??= ReadOnceAsync(palette);

    private async Task ReadOnceAsync(IReadOnlyList<SceneColour> palette)
    {
        try
        {
            var loader = _registry.LoaderFor(Path);
            if (loader is null)
            {
                Failure = Str.Format("Model3D.Error.NoLoaderFormat", System.IO.Path.GetExtension(Path));
                return;
            }

            long size = 0;
            try { size = (await _vfs.GetEntryAsync(Path).ConfigureAwait(false))?.Size ?? 0; }
            catch (IOException) { /* the size is cosmetic */ }
            SizeText = SizeFormatter.FormatBytes(size);

            var real = await _vfs.MaterializeFileAsync(Path).ConfigureAwait(false);
            var model = await Task.Run(() => loader.Load(real, palette)).ConfigureAwait(false);

            Model = model;
            DimensionsText = Dimensions(model.Scene.Bounds);
            if (model.TriangleCount == 0) Failure = Str.Get("Model3D.Error.NoMesh");
        }
        catch (Exception ex)
        {
            Failure = Str.Format("Model3D.Error.OpenFailedFormat", ex.Message);
        }
        finally
        {
            IsRead = true;
        }
    }

    /// <summary>A multi-line summary of the model, for the assistant's <c>get_model_info</c> tool.</summary>
    public string Describe(bool wireframe)
    {
        var model = Model;
        var sb = new StringBuilder();
        sb.AppendLine($"{Name} — {model?.FormatName}");
        sb.AppendLine($"Triangles: {model?.TriangleCount ?? 0:N0}, vertices: {model?.VertexCount ?? 0:N0}, meshes: {model?.MeshCount ?? 0:N0}.");
        if (DimensionsText.Length > 0) sb.AppendLine($"Size (X × Y × Z, model units): {DimensionsText}.");
        sb.AppendLine($"Render mode: {(wireframe ? "wireframe" : "solid")}.");

        if (model is { Materials.Count: > 0 })
        {
            sb.AppendLine($"Materials ({model.Materials.Count}):");
            foreach (var m in model.Materials)
            {
                var detail = Detail(m);
                sb.AppendLine($"  - {m.Name}{(detail.Length == 0 ? "" : $" ({detail})")}");
            }
        }

        if (model is { UnsupportedElements.Count: > 0 })
        {
            sb.AppendLine("Declared but not rendered:");
            foreach (var u in model.UnsupportedElements) sb.AppendLine($"  - {u}");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>One line for the assistant's context: the model, its counts and how it is drawn.</summary>
    public string Context(bool wireframe)
    {
        if (!IsRead) return $"3D model \"{Name}\": still loading…";
        if (Failure is not null) return $"3D model \"{Name}\": failed to load — {Failure}";

        var model = Model!;
        var sb = new StringBuilder(
            $"3D model \"{Name}\" ({model.FormatName}): {model.TriangleCount:N0} triangles, {model.VertexCount:N0} vertices, " +
            $"{model.MeshCount:N0} mesh(es), {model.Materials.Count} material(s), {DimensionsText} model units. " +
            $"Rendered {(wireframe ? "as wireframe" : "solid")}.");
        if (model.UnsupportedElements.Count > 0)
            sb.Append($" Not rendered: {string.Join("; ", model.UnsupportedElements)}.");
        return sb.ToString();
    }

    /// <summary>What the inspector says under a material's name: its colour's hex value and the texture it names.</summary>
    public static string Detail(ModelMaterial material)
    {
        var parts = new List<string>();
        if (material.DiffuseColor is { } c) parts.Add(c.Hex);
        if (!string.IsNullOrWhiteSpace(material.Texture)) parts.Add(material.Texture!);
        return string.Join("  ·  ", parts);
    }

    private static string Dimensions(SceneBounds bounds)
    {
        if (bounds.IsEmpty) return string.Empty;
        var size = bounds.Size;
        return $"{Figure(size.X)} × {Figure(size.Y)} × {Figure(size.Z)}";
    }

    /// <summary>A length to three significant figures, so a millimetre part and a kilometre terrain both read plainly.</summary>
    private static string Figure(float length) =>
        length == 0 ? "0" : length.ToString("N" + Math.Clamp(2 - (int)Math.Floor(Math.Log10(Math.Abs(length))), 0, 15), System.Globalization.CultureInfo.CurrentCulture);
}
