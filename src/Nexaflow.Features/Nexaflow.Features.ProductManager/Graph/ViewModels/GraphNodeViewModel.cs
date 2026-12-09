using System.Globalization;
using Nexaflow.Features.ProductManager.Graph.Model;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Graph.Model;

namespace Nexaflow.Features.ProductManager.Graph.ViewModels;

/// <summary>
/// A node on the graph canvas: where it is drawn (<see cref="X"/>/<see cref="Y"/>, its top-left) and where the layout wants it
/// (<see cref="Tx"/>/<see cref="Ty"/>), which the canvas eases it toward a frame at a time; whether the zoom shows it; and what
/// the property drawer says of it. Plain properties: the canvas reads them as it paints, so nothing listens for them.
/// </summary>
public sealed class GraphNodeViewModel(GraphNode model)
{
    public GraphNode Model { get; } = model;

    public string Id => Model.Id;

    /// <summary>The node kind (<see cref="NodeType"/>) — drives size and level of detail.</summary>
    public string Kind => Model.Type;

    public string Label => GraphIndex.LabelOf(Model);
    public int? Community => Model.Community;
    public double Confidence => Model.Confidence;

    /// <summary>The theme swatch it is filled with — its community's.</summary>
    public string SwatchKey => GraphPalette.CommunityKey(Model.Community);

    /// <summary>Where it is drawn (top-left).</summary>
    public double X { get; set; }
    public double Y { get; set; }

    /// <summary>Where the layout wants it (top-left); the canvas eases <see cref="X"/>/<see cref="Y"/> toward it.</summary>
    public double Tx { get; set; }
    public double Ty { get; set; }

    /// <summary>True for a node the current focus change revealed — the canvas grows it in.</summary>
    public bool IsNew { get; set; }

    /// <summary>Whether the zoom clears this kind's level of detail (see <see cref="MinScale"/>).</summary>
    public bool LodVisible { get; set; } = true;

    /// <summary>
    /// The zoom at and above which this kind is drawn — product always, then files, then types and externals, then members
    /// only zoomed in — so a zoomed-out view reads as structure and blooms into detail.
    /// </summary>
    public double MinScale => Model.Type switch
    {
        NodeType.Product  => 0.0,
        NodeType.File     => 0.12,
        NodeType.Type     => 0.28,
        NodeType.External => 0.28,
        _                 => 0.55,   // member
    };

    /// <summary>Diameter in canvas units, by kind.</summary>
    public double Size => Model.Type switch
    {
        NodeType.Product  => 24,
        NodeType.File     => 16,
        NodeType.Type     => 14,
        NodeType.External => 12,
        _                 => 9,   // member
    };

    public double CenterX => X + Size / 2;
    public double CenterY => Y + Size / 2;

    /// <summary>Places the node at once: drawn where the layout wants it, no easing.</summary>
    public void SnapTo(double x, double y)
    {
        Tx = X = x;
        Ty = Y = y;
    }

    // ── The property drawer ──────────────────────────────────────────────────
    public string? FilePath => Model.FilePath;
    public string? Language => Model.Language;
    public string? Source => Model.Source;
    public bool HasFile => !string.IsNullOrEmpty(Model.FilePath);
    public string ConfidenceText => Model.Confidence.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>The node's stable AST path, for opening a code node in the Code viewer at it.</summary>
    public string? Ast => Model.Metadata is { } m && m.TryGetValue("ast", out var a) ? a : null;

    public IReadOnlyList<KeyValuePair<string, string>> MetadataPairs =>
        Model.Metadata is { Count: > 0 } m ? [.. m] : [];

    // The drawer's lines, as it says them.
    public string FileLine => Str.Format("ProductManager.Graph.Drawer.FileFormat", FilePath);
    public string LanguageLine => Str.Format("ProductManager.Graph.Drawer.LanguageFormat", Language);
    public string ConfidenceLine => Str.Format("ProductManager.Graph.Drawer.ConfidenceFormat", ConfidenceText);

    /// <summary>Each metadata entry as the drawer lists it: its key, labelled, and its value.</summary>
    public IReadOnlyList<MetadataLine> MetadataLines =>
        [.. MetadataPairs.Select(p => new MetadataLine(Str.Format("ProductManager.Graph.Drawer.MetadataKeyFormat", p.Key), p.Value))];
}

/// <summary>One metadata entry as the property drawer lists it.</summary>
public sealed record MetadataLine(string Key, string Value);
