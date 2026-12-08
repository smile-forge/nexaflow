using Avalonia.OpenGL;

namespace Nexaflow.Features.Model3D.Rendering;

/// <summary>
/// The few OpenGL (ES 3.0 / GL 3.3) entry points the stage needs that Avalonia's <see cref="GlInterface"/> does not carry. They are
/// looked up once per context through the context's own <see cref="GlInterface.GetProcAddress"/>, so they belong to the same driver
/// (ANGLE on Windows) the rest of the drawing goes through.
/// </summary>
internal sealed unsafe class GlExtras
{
    private readonly delegate* unmanaged<int, float, float, float, void> _uniform3f;
    private readonly delegate* unmanaged<int, float, float, float, float, void> _uniform4f;
    private readonly delegate* unmanaged<int, void> _generateMipmap;
    private readonly delegate* unmanaged<int, int*, void> _getIntegerv;
    private readonly delegate* unmanaged<int, int, void> _pixelStorei;
    private readonly delegate* unmanaged<int, int, int, int, int, void> _renderbufferStorageMultisample;

    public GlExtras(GlInterface gl)
    {
        _uniform3f = (delegate* unmanaged<int, float, float, float, void>)Required(gl, "glUniform3f");
        _uniform4f = (delegate* unmanaged<int, float, float, float, float, void>)Required(gl, "glUniform4f");
        _generateMipmap = (delegate* unmanaged<int, void>)Required(gl, "glGenerateMipmap");
        _getIntegerv = (delegate* unmanaged<int, int*, void>)Required(gl, "glGetIntegerv");
        _pixelStorei = (delegate* unmanaged<int, int, void>)Required(gl, "glPixelStorei");
        _renderbufferStorageMultisample = (delegate* unmanaged<int, int, int, int, int, void>)gl.GetProcAddress("glRenderbufferStorageMultisample");
    }

    /// <summary>Whether the context can keep a multisampled picture, which the stage smooths its edges with.</summary>
    public bool CanMultisample => _renderbufferStorageMultisample is not null;

    public void Uniform3(int location, float x, float y, float z) => _uniform3f(location, x, y, z);

    public void Uniform4(int location, float x, float y, float z, float w) => _uniform4f(location, x, y, z, w);

    public void GenerateMipmap(int target) => _generateMipmap(target);

    public int GetInteger(int name)
    {
        int value = 0;
        _getIntegerv(name, &value);
        return value;
    }

    public void PixelStore(int name, int value) => _pixelStorei(name, value);

    public void RenderbufferStorageMultisample(int target, int samples, int format, int width, int height) =>
        _renderbufferStorageMultisample(target, samples, format, width, height);

    private static nint Required(GlInterface gl, string name)
    {
        var entry = gl.GetProcAddress(name);
        return entry != 0 ? entry : throw new NotSupportedException($"The OpenGL driver offers no {name}.");
    }
}
