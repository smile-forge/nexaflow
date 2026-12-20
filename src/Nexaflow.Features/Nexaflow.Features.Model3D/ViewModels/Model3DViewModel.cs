using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Model3D.ClientTools;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.Viewing;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Previews;

namespace Nexaflow.Features.Model3D.ViewModels;

/// <summary>
/// The 3D viewer page's view-model: what the view shows of the <see cref="Model3DFile"/> it stands over, and what the assistant is told
/// and given. That is the scene the stage draws and the camera it looks through, the footer's figures, the inspector's materials and
/// omissions, the error that stands in for a model, and whether it is drawn solid or as a wireframe. The file reads itself once, off the
/// UI thread, when the view first asks. The camera is state of its own (<see cref="StageCamera"/>), so the toolbar, the mouse and the
/// assistant's camera tools all move the same one. Only the picture of the stage needs the GPU, so the view lends
/// <see cref="CaptureViewportPngAsync"/>.
/// </summary>
public sealed partial class Model3DViewModel : ObservableObject, IPageViewModel, IContextPreview, ILoadsWhenUsed
{
    public Model3DViewModel(string filePath, IVirtualFileSystem vfs, ModelLoaderRegistry registry, TimeProvider? clock = null)
    {
        File = new Model3DFile(filePath, vfs, registry);
        Camera = new StageCamera(clock);
    }

    /// <summary>The file this page shows, and everything it says of itself.</summary>
    public Model3DFile File { get; }

    public string FilePath => File.Path;

    public string FileName => File.Name;

    /// <summary>The camera the stage looks through. Nothing moves it until the model has arrived and the stage has a shape.</summary>
    public StageCamera Camera { get; }

    /// <summary>Distinct colours used to tint materials the file doesn't colour itself. The view sets this from the theme's
    /// <c>Swatch.*</c> bank before loading; it defaults to a literal fallback for tests.</summary>
    public IReadOnlyList<SceneColour> CategoricalPalette { get; set; } = Loaders.CategoricalPalette.Fallback;

    /// <summary>The geometry the stage draws. Null until loaded, and when the file could not be read.</summary>
    [ObservableProperty] private ModelScene? _scene;

    /// <summary>A small picture of the model as it was first framed, for the context preview; null until one is taken.</summary>
    [ObservableProperty] private Bitmap? _snapshot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoaded;

    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = string.Empty;

    [ObservableProperty] private string _formatName = string.Empty;
    [ObservableProperty] private int _triangleCount;
    [ObservableProperty] private int _vertexCount;
    [ObservableProperty] private int _meshCount;
    [ObservableProperty] private string _trianglesText = string.Empty;
    [ObservableProperty] private string _verticesText = string.Empty;
    [ObservableProperty] private string _meshesText = string.Empty;
    [ObservableProperty] private string _fileSizeText = string.Empty;
    [ObservableProperty] private string _dimensionsText = string.Empty;
    [ObservableProperty] private bool _hasDimensions;

    /// <summary>True when the model is drawn only as its edges. The toolbar toggle and the assistant's <c>set_render_mode</c> both flip it.</summary>
    [ObservableProperty] private bool _showWireframe;

    /// <summary>Whether the right-hand inspector (materials and omissions) shows. It opens by itself when there is something to show.</summary>
    [ObservableProperty] private bool _showInspector;

    [ObservableProperty] private bool _hasInspectorContent;
    [ObservableProperty] private bool _hasMaterials;
    [ObservableProperty] private bool _hasUnsupported;

    public ObservableCollection<MaterialRowViewModel> Materials { get; } = [];
    public ObservableCollection<string> UnsupportedElements { get; } = [];

    /// <summary>Draws the stage as it stands into a PNG; null when there is no stage to draw. The view lends it once its stage exists.</summary>
    public Func<CancellationToken, Task<byte[]?>>? CaptureViewportPngAsync { get; set; }

    private Task? _firstRead;

    /// <inheritdoc/>
    public Task EnsureLoadedAsync() => _firstRead ??= LoadAsync();

    /// <summary>Reads the file (once, however often asked) and publishes what it came to. Its continuation runs on the caller's thread.</summary>
    public async Task LoadAsync()
    {
        if (IsLoaded) return;
        await File.ReadAsync(CategoricalPalette);
        if (IsLoaded) return;

        if (File.Model is { } model)
        {
            FormatName = model.FormatName;
            TriangleCount = model.TriangleCount;
            VertexCount = model.VertexCount;
            MeshCount = model.MeshCount;
            TrianglesText = Str.Format("Model3D.Footer.TrianglesFormat", TriangleCount);
            VerticesText = Str.Format("Model3D.Footer.VerticesFormat", VertexCount);
            MeshesText = Str.Format("Model3D.Footer.MeshesFormat", MeshCount);

            Materials.Clear();
            foreach (var m in model.Materials) Materials.Add(new MaterialRowViewModel(m));
            UnsupportedElements.Clear();
            foreach (var u in model.UnsupportedElements) UnsupportedElements.Add(u);

            if (File.Failure is null)
            {
                Scene = model.Scene;
                Camera.Show(model.Scene.Bounds, model.InitialView);
            }
        }

        FileSizeText = File.SizeText;
        DimensionsText = File.DimensionsText;
        HasDimensions = DimensionsText.Length > 0;
        HasMaterials = Materials.Count > 0;
        HasUnsupported = UnsupportedElements.Count > 0;
        HasInspectorContent = HasMaterials || HasUnsupported;
        ShowInspector = HasInspectorContent;
        HasError = File.Failure is not null;
        ErrorMessage = File.Failure ?? string.Empty;
        IsLoaded = true;   // releases the AI send gate even on failure
    }

    /// <summary>Glides back to the opening view: the file's authored one, or the opening framing.</summary>
    [RelayCommand]
    private void ResetView() => Camera.GlideHome();

    /// <summary>Multi-line summary of the model for the AI's <c>get_model_info</c> tool.</summary>
    public string DescribeInfo() => File.Describe(ShowWireframe);

    /// <summary>
    /// A reminder of the model for the conversation context panel: its <see cref="Snapshot"/> and format. It shows what the conversation
    /// is about, not a second viewport (the live one cannot be shown twice). The panel's header names the file. It is a fresh control each
    /// time the chip is selected, per the contract; it binds to the snapshot but owns none of it.
    /// </summary>
    public object CreateContextPreview() => new PagePreview<Model3DViewModel>(this);

    /// <summary>
    /// Takes <see cref="Snapshot"/> of the stage as it now stands. The view calls this once the model is first drawn. With nothing loaded,
    /// or a capture that comes back empty, the last snapshot stands.
    /// </summary>
    public async Task TakeSnapshotAsync(CancellationToken ct)
    {
        if (Scene is null || CaptureViewportPngAsync is null) return;

        var png = await CaptureViewportPngAsync(ct);
        if (ct.IsCancellationRequested || png is not { Length: > 0 }) return;

        Snapshot = PageSnapshot.Decode(png);
    }

    // ── IPageViewModel ──────────────────────────────────────────────────────────────────────────
    public bool IsContextReady => IsLoaded;

    public string GetContext() => File.Context(ShowWireframe);

    public IReadOnlyList<IClientTool> GetClientTools() => Model3DTools.For(this);

    public string? GetSecurityContext() => FilePath;

    /// <summary>The model this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public string? GetAiSystemPromptGuidance() =>
        "This is a 3D model viewer. Use capture_viewport_image to see the model, orbit_model / roll_model / " +
        "zoom_model / pan_model / reset_view / view_from (front, top...) to change the camera, set_render_mode to toggle wireframe, and " +
        "get_model_info for exact counts, size and materials. After moving the camera, capture the viewport again to " +
        "see the result.";
}
