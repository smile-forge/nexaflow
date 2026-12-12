using System.Globalization;
using System.Text;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// 3D model fixtures for the Model3D viewer. Every file is one the viewer opens by itself, with no sidecar beside it, so the sample sweep
/// can open each:
/// <list type="bullet">
/// <item>a tetrahedron as ASCII STL, whose facet normals are written as <c>0 0 0</c> (as many exporters write them), and as OBJ;</item>
/// <item>a single red triangle as glTF, with its buffer embedded as a data URI;</item>
/// <item><c>torus.obj</c>: a smooth surface with a normal at every vertex, 2.70 × 2.70 × 0.700 units;</item>
/// <item><c>cube.stl</c>: a binary STL unit cube with its real facet normals;</item>
/// <item><c>scene.gltf</c>: a textured quad and a plain triangle, two named materials, a base-colour texture (an 8×8 PNG checker)
///   embedded as a data URI, and an authored camera the viewer opens from.</item>
/// </list>
/// Everything is built by fixed arithmetic or written out byte for byte, so regeneration is reproducible.
/// </summary>
internal sealed class Model3DSamples : ISampleSet
{
    public string SubDirectory => "model3d";

    public IReadOnlyList<SampleFile> Files { get; } =
    [
        SampleFile.Text("tetra.stl", Stl),
        SampleFile.Text("tetra.obj", Obj),
        SampleFile.Text("triangle.gltf", Gltf()),
        SampleFile.Text("torus.obj", Torus()),
        SampleFile.Raw("cube.stl", BinaryCube()),
        SampleFile.Text("scene.gltf", Scene()),
        SampleFile.Text("lit.gltf", LitAndAnimated()),
    ];

    /// <summary>The 8×8 checker the scene's quad is painted with: 4-pixel cells, orange (230, 120, 40) at the top-left, blue (40, 90, 200)
    /// beside it — an RGB PNG.</summary>
    private const string CheckerPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAHElEQVR4nGN4VqEBRxpRJ+CIgYoSyBxkRVSUAAAulVoBPvdzLwAAAABJRU5ErkJggg==";

    // A tetrahedron: A(0,0,0) B(1,0,0) C(0,1,0) D(0,0,1), four triangular facets.
    private const string Stl =
        """
        solid tetra
          facet normal 0 0 0
            outer loop
              vertex 0 0 0
              vertex 1 0 0
              vertex 0 1 0
            endloop
          endfacet
          facet normal 0 0 0
            outer loop
              vertex 0 0 0
              vertex 0 1 0
              vertex 0 0 1
            endloop
          endfacet
          facet normal 0 0 0
            outer loop
              vertex 0 0 0
              vertex 0 0 1
              vertex 1 0 0
            endloop
          endfacet
          facet normal 0 0 0
            outer loop
              vertex 1 0 0
              vertex 0 0 1
              vertex 0 1 0
            endloop
          endfacet
        endsolid tetra
        """;

    private const string Obj =
        """
        # tetrahedron
        v 0 0 0
        v 1 0 0
        v 0 1 0
        v 0 0 1
        f 1 2 3
        f 1 3 4
        f 1 4 2
        f 2 4 3
        """;

    // A minimal glTF 2.0: one red triangle with the geometry buffer embedded as a base64 data URI,
    // so the fixture is a single self-contained text file the glTF loader can read by path.
    private static string Gltf()
    {
        var buffer = new byte[42];
        Buffer.BlockCopy(new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }, 0, buffer, 0, 36); // 3 × VEC3 positions
        Buffer.BlockCopy(new ushort[] { 0, 1, 2 }, 0, buffer, 36, 6);                  // 3 × SCALAR indices
        var data = Convert.ToBase64String(buffer);

        return
            """
            {
              "asset": { "version": "2.0" },
              "scene": 0,
              "scenes": [ { "nodes": [ 0 ] } ],
              "nodes": [ { "mesh": 0 } ],
              "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 }, "indices": 1, "material": 0 } ] } ],
              "materials": [ { "name": "Red", "pbrMetallicRoughness": { "baseColorFactor": [ 0.8, 0.1, 0.1, 1.0 ] } } ],
              "buffers": [ { "byteLength": 42, "uri": "data:application/octet-stream;base64,__BUFFER__" } ],
              "bufferViews": [
                { "buffer": 0, "byteOffset": 0, "byteLength": 36, "target": 34962 },
                { "buffer": 0, "byteOffset": 36, "byteLength": 6, "target": 34963 }
              ],
              "accessors": [
                { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3", "min": [ 0, 0, 0 ], "max": [ 1, 1, 0 ] },
                { "bufferView": 1, "componentType": 5123, "count": 3, "type": "SCALAR" }
              ]
            }
            """.Replace("__BUFFER__", data);
    }

    /// <summary>
    /// The triangle with what the viewer reads but does not draw: a point light (KHR_lights_punctual) on a node of its own, and a
    /// one-second animation sliding the triangle along x — so the inspector has a light and an animation to name as not rendered.
    /// </summary>
    private static string LitAndAnimated()
    {
        var buffer = new byte[76];
        Buffer.BlockCopy(new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }, 0, buffer, 0, 36); // 3 × VEC3 positions
        Buffer.BlockCopy(new ushort[] { 0, 1, 2 }, 0, buffer, 36, 6);                  // 3 × SCALAR indices, padded to 44
        Buffer.BlockCopy(new float[] { 0, 1 }, 0, buffer, 44, 8);                      // 2 key times
        Buffer.BlockCopy(new float[] { 0, 0, 0, 1, 0, 0 }, 0, buffer, 52, 24);         // 2 × VEC3 translations
        var data = Convert.ToBase64String(buffer);

        return
            """
            {
              "asset": { "version": "2.0" },
              "extensionsUsed": [ "KHR_lights_punctual" ],
              "extensions": { "KHR_lights_punctual": { "lights": [ { "type": "point", "color": [ 1, 1, 1 ], "intensity": 1 } ] } },
              "scene": 0,
              "scenes": [ { "nodes": [ 0, 1 ] } ],
              "nodes": [
                { "mesh": 0 },
                { "translation": [ 0, 0, 2 ], "extensions": { "KHR_lights_punctual": { "light": 0 } } }
              ],
              "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 }, "indices": 1, "material": 0 } ] } ],
              "materials": [ { "name": "Lit", "pbrMetallicRoughness": { "baseColorFactor": [ 0.1, 0.5, 0.8, 1.0 ] } } ],
              "animations": [ {
                "channels": [ { "sampler": 0, "target": { "node": 0, "path": "translation" } } ],
                "samplers": [ { "input": 2, "output": 3, "interpolation": "LINEAR" } ]
              } ],
              "buffers": [ { "byteLength": 76, "uri": "data:application/octet-stream;base64,__BUFFER__" } ],
              "bufferViews": [
                { "buffer": 0, "byteOffset": 0, "byteLength": 36, "target": 34962 },
                { "buffer": 0, "byteOffset": 36, "byteLength": 6, "target": 34963 },
                { "buffer": 0, "byteOffset": 44, "byteLength": 8 },
                { "buffer": 0, "byteOffset": 52, "byteLength": 24 }
              ],
              "accessors": [
                { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3", "min": [ 0, 0, 0 ], "max": [ 1, 1, 0 ] },
                { "bufferView": 1, "componentType": 5123, "count": 3, "type": "SCALAR" },
                { "bufferView": 2, "componentType": 5126, "count": 2, "type": "SCALAR", "min": [ 0 ], "max": [ 1 ] },
                { "bufferView": 3, "componentType": 5126, "count": 2, "type": "VEC3" }
              ]
            }
            """.Replace("__BUFFER__", data);
    }

    /// <summary>The torus's ring and tube radii, and how many steps go round each.</summary>
    private const double TorusRing = 1.0, TorusTube = 0.35;
    private const int TorusAround = 32, TorusAcross = 16;

    /// <summary>A torus about Z: a vertex and its outward normal at every step round the ring and round the tube, two triangles per
    /// quad between them, each face naming its normals (<c>f v//vn</c>).</summary>
    private static string Torus()
    {
        var text = new StringBuilder("# torus: ring 1, tube 0.35\n");
        string F(double v) => Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture);

        for (var i = 0; i < TorusAround; i++)
        {
            var u = 2 * Math.PI * i / TorusAround;
            for (var j = 0; j < TorusAcross; j++)
            {
                var v = 2 * Math.PI * j / TorusAcross;
                var ring = TorusRing + (TorusTube * Math.Cos(v));
                text.Append($"v {F(ring * Math.Cos(u))} {F(ring * Math.Sin(u))} {F(TorusTube * Math.Sin(v))}\n");
                text.Append($"vn {F(Math.Cos(v) * Math.Cos(u))} {F(Math.Cos(v) * Math.Sin(u))} {F(Math.Sin(v))}\n");
            }
        }

        for (var i = 0; i < TorusAround; i++)
            for (var j = 0; j < TorusAcross; j++)
            {
                int a = (i * TorusAcross) + j + 1,
                    b = ((i + 1) % TorusAround * TorusAcross) + j + 1,
                    c = ((i + 1) % TorusAround * TorusAcross) + ((j + 1) % TorusAcross) + 1,
                    d = (i * TorusAcross) + ((j + 1) % TorusAcross) + 1;
                text.Append($"f {a}//{a} {b}//{b} {c}//{c}\nf {a}//{a} {c}//{c} {d}//{d}\n");
            }
        return text.ToString();
    }

    /// <summary>A binary STL of the unit cube from (0,0,0) to (1,1,1): an 80-byte header, the facet count, then per facet its outward
    /// normal, three corners counter-clockwise seen from outside, and a zero attribute word.</summary>
    private static byte[] BinaryCube()
    {
        // Each side: its outward normal and its four corners counter-clockwise from outside.
        (float[] Normal, float[][] Corners)[] sides =
        [
            ([0, 0, -1], [[0, 0, 0], [0, 1, 0], [1, 1, 0], [1, 0, 0]]),
            ([0, 0, 1],  [[0, 0, 1], [1, 0, 1], [1, 1, 1], [0, 1, 1]]),
            ([0, -1, 0], [[0, 0, 0], [1, 0, 0], [1, 0, 1], [0, 0, 1]]),
            ([0, 1, 0],  [[0, 1, 0], [0, 1, 1], [1, 1, 1], [1, 1, 0]]),
            ([-1, 0, 0], [[0, 0, 0], [0, 0, 1], [0, 1, 1], [0, 1, 0]]),
            ([1, 0, 0],  [[1, 0, 0], [1, 1, 0], [1, 1, 1], [1, 0, 1]]),
        ];

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var header = new byte[80];
        Encoding.ASCII.GetBytes("Nexaflow test fixture: binary STL unit cube").CopyTo(header, 0);
        writer.Write(header);
        writer.Write((uint)(sides.Length * 2));
        foreach (var (normal, corners) in sides)
            foreach (var triangle in new[] { (0, 1, 2), (0, 2, 3) })
            {
                foreach (var n in normal) writer.Write(n);
                foreach (var corner in new[] { corners[triangle.Item1], corners[triangle.Item2], corners[triangle.Item3] })
                    foreach (var c in corner) writer.Write(c);
                writer.Write((ushort)0);
            }
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Where <c>scene.gltf</c>'s camera stands; it looks along +Y with Z up.</summary>
    private static readonly float[] SceneCameraAt = [1.25f, -4f, 0.5f];

    /// <summary>
    /// A two-material glTF: a unit quad on the XY plane painted with <see cref="CheckerPng"/> ("Painted", its texture named "checker"),
    /// and an upright triangle beside it in plain blue ("Plain"), each with its normals; the picture and the buffer are both data URIs.
    /// A camera node at <see cref="SceneCameraAt"/> is turned a quarter about X, so it looks along +Y with Z up.
    /// </summary>
    private static string Scene()
    {
        float[] quadPositions = [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0];
        float[] quadNormals = [0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1];
        float[] quadUvs = [0, 1, 1, 1, 1, 0, 0, 0];
        ushort[] quadIndices = [0, 1, 2, 0, 2, 3];
        float[] triPositions = [1.5f, 0, 0, 2.5f, 0, 0, 2, 0, 1];
        float[] triNormals = [0, -1, 0, 0, -1, 0, 0, -1, 0];
        ushort[] triIndices = [0, 1, 2];

        using var buffer = new MemoryStream();
        var views = new List<(int Offset, int Length, int Target)>();
        void View(Array data, int bytes, int target)
        {
            var offset = (int)buffer.Length;
            var raw = new byte[bytes];
            Buffer.BlockCopy(data, 0, raw, 0, bytes);
            buffer.Write(raw);
            while (buffer.Length % 4 != 0) buffer.WriteByte(0);   // keep every view on a 4-byte boundary
            views.Add((offset, bytes, target));
        }

        View(quadPositions, 48, 34962);
        View(quadNormals, 48, 34962);
        View(quadUvs, 32, 34962);
        View(quadIndices, 12, 34963);
        View(triPositions, 36, 34962);
        View(triNormals, 36, 34962);
        View(triIndices, 6, 34963);

        var bufferViews = string.Join(",\n    ", views.Select(v =>
            $"{{ \"buffer\": 0, \"byteOffset\": {v.Offset}, \"byteLength\": {v.Length}, \"target\": {v.Target} }}"));
        var camera = string.Join(", ", SceneCameraAt.Select(c => c.ToString(CultureInfo.InvariantCulture)));

        return
            """
            {
              "asset": { "version": "2.0" },
              "scene": 0,
              "scenes": [ { "nodes": [ 0, 1, 2 ] } ],
              "nodes": [
                { "name": "Painted quad", "mesh": 0 },
                { "name": "Plain triangle", "mesh": 1 },
                { "name": "Camera", "camera": 0, "translation": [ __CAMERA__ ], "rotation": [ 0.70710678, 0, 0, 0.70710678 ] }
              ],
              "cameras": [ { "type": "perspective", "perspective": { "yfov": 0.8, "znear": 0.01 } } ],
              "meshes": [
                { "primitives": [ { "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 }, "indices": 3, "material": 0 } ] },
                { "primitives": [ { "attributes": { "POSITION": 4, "NORMAL": 5 }, "indices": 6, "material": 1 } ] }
              ],
              "materials": [
                { "name": "Painted", "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 } } },
                { "name": "Plain", "pbrMetallicRoughness": { "baseColorFactor": [ 0.1, 0.3, 0.8, 1.0 ] } }
              ],
              "textures": [ { "source": 0 } ],
              "images": [ { "name": "checker", "uri": "data:image/png;base64,__PICTURE__" } ],
              "buffers": [ { "byteLength": __LENGTH__, "uri": "data:application/octet-stream;base64,__BUFFER__" } ],
              "bufferViews": [
                __VIEWS__
              ],
              "accessors": [
                { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3", "min": [ 0, 0, 0 ], "max": [ 1, 1, 0 ] },
                { "bufferView": 1, "componentType": 5126, "count": 4, "type": "VEC3" },
                { "bufferView": 2, "componentType": 5126, "count": 4, "type": "VEC2" },
                { "bufferView": 3, "componentType": 5123, "count": 6, "type": "SCALAR" },
                { "bufferView": 4, "componentType": 5126, "count": 3, "type": "VEC3", "min": [ 1.5, 0, 0 ], "max": [ 2.5, 0, 1 ] },
                { "bufferView": 5, "componentType": 5126, "count": 3, "type": "VEC3" },
                { "bufferView": 6, "componentType": 5123, "count": 3, "type": "SCALAR" }
              ]
            }
            """
            .Replace("__CAMERA__", camera)
            .Replace("__PICTURE__", CheckerPng)
            .Replace("__LENGTH__", buffer.Length.ToString(CultureInfo.InvariantCulture))
            .Replace("__BUFFER__", Convert.ToBase64String(buffer.ToArray()))
            .Replace("__VIEWS__", bufferViews);
    }
}
