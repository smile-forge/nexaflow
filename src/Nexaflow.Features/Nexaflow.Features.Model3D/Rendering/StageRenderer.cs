using System.Numerics;
using Avalonia.OpenGL;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.Viewing;

namespace Nexaflow.Features.Model3D.Rendering;

/// <summary>A texture's pixels, decoded by the view: <see cref="Width"/> × <see cref="Height"/>, four bytes each (R, G, B, A), top row first.</summary>
internal sealed record DecodedPicture(int Width, int Height, byte[] Rgba);

/// <summary>What one frame of the stage shows: the camera's pose, how the model is drawn, and the colours it is drawn in (0..1 RGB).</summary>
internal readonly record struct StageFrame(CameraPose Pose, SceneBounds Bounds, bool Wireframe, Vector3 Background, Vector3 Wire);

/// <summary>
/// Draws a <see cref="ModelScene"/> with OpenGL ES 3.0 (ANGLE on Windows) or desktop GL 3.3, on the stage control's context. Each mesh is
/// uploaded to the GPU once, as a vertex buffer and an index buffer, and its edges are uploaded the first time the wireframe is asked
/// for. A frame is drawn into a multisampled picture where the driver allows, so edges are smooth, then copied to the control's own. The
/// lighting is a key and a fill light that ride with the camera, over an ambient floor. Both faces of every triangle are lit, because a
/// file's back faces are drawn too.
/// </summary>
/// <remarks>Lives and dies with the GL context: built in the stage's <c>OnOpenGlInit</c>, used only on its render calls, and let go in
/// <c>OnOpenGlDeinit</c>.</remarks>
internal sealed unsafe class StageRenderer
{
    // ── GL enumerants ─────────────────────────────────────────────────────────────────────────
    private const int GL_LINES = 0x0001, GL_TRIANGLES = 0x0004;
    private const int GL_COLOR_BUFFER_BIT = 0x4000, GL_DEPTH_BUFFER_BIT = 0x0100;
    private const int GL_DEPTH_TEST = 0x0B71, GL_LEQUAL = 0x0203, GL_CULL_FACE = 0x0B44, GL_BLEND = 0x0BE2, GL_SCISSOR_TEST = 0x0C11;
    private const int GL_ARRAY_BUFFER = 0x8892, GL_ELEMENT_ARRAY_BUFFER = 0x8893, GL_STATIC_DRAW = 0x88E4;
    private const int GL_FLOAT = 0x1406, GL_UNSIGNED_INT = 0x1405, GL_UNSIGNED_BYTE = 0x1401;
    private const int GL_VERTEX_SHADER = 0x8B31, GL_FRAGMENT_SHADER = 0x8B30;
    private const int GL_TEXTURE_2D = 0x0DE1, GL_TEXTURE0 = 0x84C0, GL_RGBA = 0x1908, GL_RGBA8 = 0x8058;
    private const int GL_TEXTURE_MIN_FILTER = 0x2801, GL_TEXTURE_MAG_FILTER = 0x2800, GL_TEXTURE_WRAP_S = 0x2802, GL_TEXTURE_WRAP_T = 0x2803;
    private const int GL_LINEAR = 0x2601, GL_LINEAR_MIPMAP_LINEAR = 0x2703, GL_REPEAT = 0x2901, GL_NEAREST = 0x2600;
    private const int GL_FRAMEBUFFER = 0x8D40, GL_READ_FRAMEBUFFER = 0x8CA8, GL_DRAW_FRAMEBUFFER = 0x8CA9, GL_RENDERBUFFER = 0x8D41;
    private const int GL_COLOR_ATTACHMENT0 = 0x8CE0, GL_DEPTH_STENCIL_ATTACHMENT = 0x821A, GL_DEPTH24_STENCIL8 = 0x88F0;
    private const int GL_FRAMEBUFFER_COMPLETE = 0x8CD5, GL_MAX_SAMPLES = 0x8D57;
    private const int GL_PACK_ALIGNMENT = 0x0D05, GL_UNPACK_ALIGNMENT = 0x0CF5;

    /// <summary>The most samples a pixel of the smoothed picture takes.</summary>
    private const int Samples = 4;

    private readonly GlInterface _gl;
    private readonly GlExtras _extras;
    private readonly int _program;
    private readonly int _viewProjection, _colour, _mode, _picture, _eye, _key, _fill;

    private readonly Dictionary<SceneMesh, Uploaded> _meshes = [];
    private readonly Dictionary<SceneTexture, int> _textures = [];
    private ModelScene? _scene;

    // The multisampled picture a frame is drawn into, kept while the stage keeps its size.
    private int _msFramebuffer, _msColour, _msDepth, _msWidth, _msHeight;

    public StageRenderer(GlInterface gl, GlVersion version)
    {
        _gl = gl;
        _extras = new GlExtras(gl);
        _program = Link(gl, StageShaders.Vertex(version), StageShaders.Fragment(version));

        _viewProjection = gl.GetUniformLocationString(_program, "uViewProjection");
        _colour = gl.GetUniformLocationString(_program, "uColour");
        _mode = gl.GetUniformLocationString(_program, "uMode");
        _picture = gl.GetUniformLocationString(_program, "uPicture");
        _eye = gl.GetUniformLocationString(_program, "uEye");
        _key = gl.GetUniformLocationString(_program, "uKey");
        _fill = gl.GetUniformLocationString(_program, "uFill");
    }

    /// <summary>Takes the scene the next frames draw. What was uploaded for the last one is let go.</summary>
    public void Show(ModelScene? scene)
    {
        if (ReferenceEquals(scene, _scene)) return;
        ReleaseScene();
        _scene = scene;
    }

    /// <summary>Uploads a texture's decoded pixels; the meshes painted with it draw it from the next frame.</summary>
    public void Paint(SceneTexture texture, DecodedPicture picture)
    {
        if (_textures.ContainsKey(texture)) return;

        var name = _gl.GenTexture();
        _gl.BindTexture(GL_TEXTURE_2D, name);
        _extras.PixelStore(GL_UNPACK_ALIGNMENT, 1);
        fixed (byte* pixels = picture.Rgba)
            _gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, picture.Width, picture.Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, (nint)pixels);
        _extras.GenerateMipmap(GL_TEXTURE_2D);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR_MIPMAP_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_REPEAT);
        _gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_REPEAT);
        _gl.BindTexture(GL_TEXTURE_2D, 0);
        _textures[texture] = name;
    }

    /// <summary>Draws one frame into <paramref name="framebuffer"/>, which is <paramref name="width"/> × <paramref name="height"/> pixels.</summary>
    public void Draw(int framebuffer, int width, int height, in StageFrame frame)
    {
        if (width <= 0 || height <= 0) return;

        var smoothed = Multisampled(width, height);
        _gl.BindFramebuffer(GL_FRAMEBUFFER, smoothed ? _msFramebuffer : framebuffer);
        _gl.Viewport(0, 0, width, height);
        _gl.Disable(GL_SCISSOR_TEST);
        _gl.Disable(GL_BLEND);
        _gl.Disable(GL_CULL_FACE);
        _gl.Enable(GL_DEPTH_TEST);
        _gl.DepthFunc(GL_LEQUAL);
        _gl.DepthMask(1);
        _gl.ClearColor(frame.Background.X, frame.Background.Y, frame.Background.Z, 1);
        _gl.ClearDepth(1);
        _gl.Clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);

        if (_scene is { Meshes.Count: > 0 } scene) DrawScene(scene, (float)width / height, frame);

        if (smoothed)
        {
            _gl.BindFramebuffer(GL_READ_FRAMEBUFFER, _msFramebuffer);
            _gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, framebuffer);
            _gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        }
        _gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
    }

    /// <summary>The frame just drawn into <paramref name="framebuffer"/>, as RGBA bytes with the top row first.</summary>
    public byte[] Read(int framebuffer, int width, int height)
    {
        var rows = new byte[width * height * 4];
        _gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        _extras.PixelStore(GL_PACK_ALIGNMENT, 1);
        fixed (byte* p = rows) _gl.ReadPixels(0, 0, width, height, GL_RGBA, GL_UNSIGNED_BYTE, (nint)p);

        // GL reads from the bottom row up; a picture is kept from the top down.
        var stride = width * 4;
        var flipped = new byte[rows.Length];
        for (var y = 0; y < height; y++)
            Buffer.BlockCopy(rows, (height - 1 - y) * stride, flipped, y * stride, stride);
        return flipped;
    }

    /// <summary>Lets every GPU object go. The context is about to be destroyed; nothing is drawn after this.</summary>
    public void Release()
    {
        ReleaseScene();
        ReleaseMultisampled();
        _gl.DeleteProgram(_program);
    }

    private void DrawScene(ModelScene scene, float aspect, in StageFrame frame)
    {
        var pose = frame.Pose;
        var (right, up) = CameraMath.Frame(pose);
        var view = Matrix4x4.CreateLookAt(pose.Position, pose.Target, up);
        var projection = Perspective(pose, frame.Bounds, aspect);
        var viewProjection = view * projection;

        // Lights ride with the camera: a key from above and to the left, a fill from below and to the right, both a little in front.
        var toward = -Vector3.Normalize(pose.LookDirection);
        var key = Vector3.Normalize((toward * 0.8f) + (up * 0.7f) - (right * 0.5f));
        var fill = Vector3.Normalize((toward * 0.6f) - (up * 0.4f) + (right * 0.8f));

        _gl.UseProgram(_program);
        _gl.UniformMatrix4fv(_viewProjection, 1, false, &viewProjection);
        _extras.Uniform3(_eye, pose.Position.X, pose.Position.Y, pose.Position.Z);
        _extras.Uniform3(_key, key.X, key.Y, key.Z);
        _extras.Uniform3(_fill, fill.X, fill.Y, fill.Z);
        _gl.Uniform1i(_picture, 0);
        _gl.ActiveTexture(GL_TEXTURE0);

        foreach (var mesh in scene.Meshes)
        {
            var uploaded = Upload(mesh);
            _gl.BindVertexArray(uploaded.VertexArray);

            if (frame.Wireframe)
            {
                var edges = Edges(mesh, ref uploaded);
                _gl.Uniform1i(_mode, StageShaders.FlatMode);
                _extras.Uniform4(_colour, frame.Wire.X, frame.Wire.Y, frame.Wire.Z, 1);
                _gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, edges);
                _gl.DrawElements(GL_LINES, uploaded.EdgeIndexCount, GL_UNSIGNED_INT, 0);
            }
            else
            {
                var texture = 0;
                var textured = mesh.Texture is { } picture && _textures.TryGetValue(picture, out texture);
                if (textured) _gl.BindTexture(GL_TEXTURE_2D, texture);
                _gl.Uniform1i(_mode, textured ? StageShaders.TexturedMode : StageShaders.LitMode);
                _extras.Uniform4(_colour, mesh.Colour.R / 255f, mesh.Colour.G / 255f, mesh.Colour.B / 255f, 1);
                _gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, uploaded.Indices);
                _gl.DrawElements(GL_TRIANGLES, mesh.Indices.Length, GL_UNSIGNED_INT, 0);
                if (textured) _gl.BindTexture(GL_TEXTURE_2D, 0);
            }
        }

        _gl.BindVertexArray(0);
        _gl.UseProgram(0);
    }

    /// <summary>
    /// A perspective of the camera's vertical field of view whose near and far planes hug the model, so the depth buffer's precision is
    /// spent on it.
    /// </summary>
    private static Matrix4x4 Perspective(CameraPose pose, SceneBounds bounds, float aspect)
    {
        var radius = bounds.IsEmpty ? 1f : Math.Max(bounds.Radius, 1e-4f);
        var away = (bounds.Centre - pose.Position).Length();
        var far = away + (radius * 1.5f);
        var near = Math.Max(away - (radius * 1.5f), far * 1e-4f);

        var f = 1f / MathF.Tan((float)(CameraMath.VerticalFieldOfView(StageCamera.FieldOfView, aspect) * Math.PI / 360));
        // Row-vector form (System.Numerics): uploaded as it is, GL reads it as the column-vector matrix it expects.
        return new Matrix4x4(
            f / aspect, 0, 0, 0,
            0, f, 0, 0,
            0, 0, (far + near) / (near - far), -1,
            0, 0, 2 * far * near / (near - far), 0);
    }

    private Uploaded Upload(SceneMesh mesh)
    {
        if (_meshes.TryGetValue(mesh, out var uploaded)) return uploaded;

        var vertexArray = _gl.GenVertexArray();
        _gl.BindVertexArray(vertexArray);

        var vertices = _gl.GenBuffer();
        _gl.BindBuffer(GL_ARRAY_BUFFER, vertices);
        fixed (float* data = mesh.Vertices)
            _gl.BufferData(GL_ARRAY_BUFFER, mesh.Vertices.Length * sizeof(float), (nint)data, GL_STATIC_DRAW);

        const int stride = SceneMesh.Stride * sizeof(float);
        _gl.EnableVertexAttribArray(StageShaders.PositionAt);
        _gl.VertexAttribPointer(StageShaders.PositionAt, 3, GL_FLOAT, 0, stride, 0);
        _gl.EnableVertexAttribArray(StageShaders.NormalAt);
        _gl.VertexAttribPointer(StageShaders.NormalAt, 3, GL_FLOAT, 0, stride, SceneMesh.NormalOffset * sizeof(float));
        _gl.EnableVertexAttribArray(StageShaders.TexCoordAt);
        _gl.VertexAttribPointer(StageShaders.TexCoordAt, 2, GL_FLOAT, 0, stride, SceneMesh.TexCoordOffset * sizeof(float));

        var indices = _gl.GenBuffer();
        _gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, indices);
        fixed (uint* data = mesh.Indices)
            _gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, mesh.Indices.Length * sizeof(uint), (nint)data, GL_STATIC_DRAW);

        _gl.BindVertexArray(0);
        uploaded = new Uploaded(vertexArray, vertices, indices, 0, 0);
        _meshes[mesh] = uploaded;
        return uploaded;
    }

    /// <summary>The mesh's edge buffer, uploaded the first time the wireframe draws it.</summary>
    private int Edges(SceneMesh mesh, ref Uploaded uploaded)
    {
        if (uploaded.EdgeIndices != 0) return uploaded.EdgeIndices;

        var edges = mesh.Edges;
        var buffer = _gl.GenBuffer();
        _gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, buffer);
        fixed (uint* data = edges)
            _gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, edges.Length * sizeof(uint), (nint)data, GL_STATIC_DRAW);

        uploaded = uploaded with { EdgeIndices = buffer, EdgeIndexCount = edges.Length };
        _meshes[mesh] = uploaded;
        return buffer;
    }

    /// <summary>Makes (or keeps) the multisampled picture at this size; false when the driver cannot, and frames go straight to the control's.</summary>
    private bool Multisampled(int width, int height)
    {
        if (!_extras.CanMultisample || !_gl.IsBlitFramebufferAvailable) return false;
        if (_msFramebuffer != 0 && _msWidth == width && _msHeight == height) return true;

        ReleaseMultisampled();
        var samples = Math.Min(Samples, _extras.GetInteger(GL_MAX_SAMPLES));
        if (samples < 2) return false;

        _msFramebuffer = _gl.GenFramebuffer();
        _gl.BindFramebuffer(GL_FRAMEBUFFER, _msFramebuffer);

        _msColour = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(GL_RENDERBUFFER, _msColour);
        _extras.RenderbufferStorageMultisample(GL_RENDERBUFFER, samples, GL_RGBA8, width, height);
        _gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, _msColour);

        _msDepth = _gl.GenRenderbuffer();
        _gl.BindRenderbuffer(GL_RENDERBUFFER, _msDepth);
        _extras.RenderbufferStorageMultisample(GL_RENDERBUFFER, samples, GL_DEPTH24_STENCIL8, width, height);
        _gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_STENCIL_ATTACHMENT, GL_RENDERBUFFER, _msDepth);
        _gl.BindRenderbuffer(GL_RENDERBUFFER, 0);

        if (_gl.CheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
        {
            ReleaseMultisampled();
            return false;
        }

        (_msWidth, _msHeight) = (width, height);
        return true;
    }

    private void ReleaseMultisampled()
    {
        if (_msFramebuffer != 0) _gl.DeleteFramebuffer(_msFramebuffer);
        if (_msColour != 0) _gl.DeleteRenderbuffer(_msColour);
        if (_msDepth != 0) _gl.DeleteRenderbuffer(_msDepth);
        _msFramebuffer = _msColour = _msDepth = _msWidth = _msHeight = 0;
    }

    private void ReleaseScene()
    {
        foreach (var uploaded in _meshes.Values)
        {
            _gl.DeleteVertexArray(uploaded.VertexArray);
            _gl.DeleteBuffer(uploaded.Vertices);
            _gl.DeleteBuffer(uploaded.Indices);
            if (uploaded.EdgeIndices != 0) _gl.DeleteBuffer(uploaded.EdgeIndices);
        }
        foreach (var texture in _textures.Values) _gl.DeleteTexture(texture);
        _meshes.Clear();
        _textures.Clear();
        _scene = null;
    }

    private static int Link(GlInterface gl, string vertexSource, string fragmentSource)
    {
        var vertex = Compile(gl, GL_VERTEX_SHADER, vertexSource);
        var fragment = Compile(gl, GL_FRAGMENT_SHADER, fragmentSource);
        var program = gl.CreateProgram();
        gl.AttachShader(program, vertex);
        gl.AttachShader(program, fragment);
        gl.BindAttribLocationString(program, StageShaders.PositionAt, "aPosition");
        gl.BindAttribLocationString(program, StageShaders.NormalAt, "aNormal");
        gl.BindAttribLocationString(program, StageShaders.TexCoordAt, "aTexCoord");
        var error = gl.LinkProgramAndGetError(program);
        gl.DeleteShader(vertex);
        gl.DeleteShader(fragment);
        if (!string.IsNullOrEmpty(error))
        {
            gl.DeleteProgram(program);
            throw new NotSupportedException($"The stage's shaders did not link: {error}");
        }
        return program;
    }

    private static int Compile(GlInterface gl, int kind, string source)
    {
        var shader = gl.CreateShader(kind);
        var error = gl.CompileShaderAndGetError(shader, source);
        if (string.IsNullOrEmpty(error)) return shader;
        gl.DeleteShader(shader);
        throw new NotSupportedException($"A stage shader did not compile: {error}");
    }

    /// <summary>One mesh on the GPU: its vertex array, its vertex and index buffers, and its edge buffer once the wireframe has asked for it.</summary>
    private readonly record struct Uploaded(int VertexArray, int Vertices, int Indices, int EdgeIndices, int EdgeIndexCount);
}
