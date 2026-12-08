using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;

namespace Nexaflow.Features.Model3D.ViewModels;

/// <summary>One row in the inspector's material list: the material's name plus what can be shown of it. That is a colour swatch (the
/// model's own diffuse colour, which is file content rather than UI chrome) and a detail line with the hex value and any texture
/// reference.</summary>
public sealed class MaterialRowViewModel
{
    public MaterialRowViewModel(ModelMaterial material)
    {
        Name = material.Name;
        if (material.DiffuseColor is { } c) Swatch = new ImmutableSolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        Detail = Model3DFile.Detail(material);
    }

    public string Name { get; }

    /// <summary>The material's own diffuse colour as a brush, or null when the material defines none.</summary>
    public IBrush? Swatch { get; }

    public bool HasSwatch => Swatch is not null;

    public string Detail { get; }
}
