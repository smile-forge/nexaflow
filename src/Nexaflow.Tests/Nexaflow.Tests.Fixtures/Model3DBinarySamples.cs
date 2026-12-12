using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// The 3D formats with binary or structured layouts the file map opens, written from their specifications as their tools lay them out —
/// each the tetrahedron of <see cref="Model3DFormatSamples"/> (corners (0,0,0), (1,0,0), (0,1,0), (0,0,1)): 3D Studio's chunks, Blitz3D,
/// Quake's MD2, MD3 and MDL, MilkShape, LightWave's LWO2 object and a scene loading it, the Inter-Quake Model, MikuMikuDance's PMX, and
/// IFC as STEP text and zipped. Terragen's heightfield is the one that is not a tetrahedron: a 4×4 grid of heights.
/// </summary>
internal sealed class Model3DBinarySamples : ISampleSet
{
    private static readonly float[][] Corners = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]];
    private static readonly int[][] Faces = [[0, 2, 1], [0, 1, 3], [0, 3, 2], [1, 2, 3]];

    public string SubDirectory => "model3d-binary";

    public IReadOnlyList<SampleFile> Files { get; } =
    [
        SampleFile.Raw("tetra.3ds", Studio3ds()),
        SampleFile.Raw("tetra.b3d", Blitz3d()),
        SampleFile.Raw("tetra.md2", Md2()),
        SampleFile.Raw("tetra.md3", Md3()),
        SampleFile.Raw("tetra.mdl", QuakeMdl()),
        SampleFile.Raw("tetra.ms3d", MilkShape()),
        SampleFile.Raw("tetra.lwo", LightWaveObject()),
        SampleFile.Text("scene.lws", "LWSC\n3\n\nFirstFrame 1\nLastFrame 1\nFrameStep 1\nFramesPerSecond 30\n\nLoadObjectLayer 1 tetra.lwo\n"),
        SampleFile.Raw("tetra.iqm", InterQuake()),
        SampleFile.Raw("tetra.pmx", Pmx()),
        SampleFile.Raw("terrain.ter", Terragen()),
        SampleFile.Text("tetra.ifc", Ifc()),
        SampleFile.Raw("tetra.ifczip", IfcZip()),
    ];

    /// <summary>A little-endian writer of the fields these formats are made of.</summary>
    private sealed class Le
    {
        public readonly MemoryStream Bytes = new();
        public long At => Bytes.Position;
        public Le U8(int v) { Bytes.WriteByte((byte)v); return this; }
        public Le U16(int v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); Bytes.Write(b); return this; }
        public Le I32(int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); Bytes.Write(b); return this; }
        public Le F32(float v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteSingleLittleEndian(b, v); Bytes.Write(b); return this; }
        public Le Ascii(string s, int size = -1)
        {
            var b = Encoding.ASCII.GetBytes(s);
            Bytes.Write(b);
            for (var i = b.Length; i < size; i++) Bytes.WriteByte(0);
            return this;
        }
        public Le Raw(byte[] b) { Bytes.Write(b); return this; }
        public void PatchI32(long at, int v) { var buf = Bytes.GetBuffer(); BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan((int)at), v); }
        public void PatchU32(long at, uint v) { var buf = Bytes.GetBuffer(); BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan((int)at), v); }
        public byte[] ToArray() => Bytes.ToArray();
    }

    // ── 3D Studio ────────────────────────────────────────────────────────────────────────────

    /// <summary>3DS: the main chunk, its editor chunk, one named object holding a triangle mesh — its vertex and face lists.</summary>
    private static byte[] Studio3ds()
    {
        var vertices = new Le().U16(Corners.Length);
        foreach (var c in Corners) vertices.F32(c[0]).F32(c[1]).F32(c[2]);
        var faces = new Le().U16(Faces.Length);
        foreach (var f in Faces) faces.U16(f[0]).U16(f[1]).U16(f[2]).U16(0x0007);
        var mesh = Chunk(0x4100, Chunk(0x4110, vertices.ToArray()), Chunk(0x4120, faces.ToArray()));
        var named = new Le().Ascii("tetra\0").Raw(mesh).ToArray();
        var editor = Chunk(0x3D3D, Chunk(0x3D3E, new Le().I32(3).ToArray()), Chunk(0x4000, named));
        return Chunk(0x4D4D, Chunk(0x0002, new Le().I32(3).ToArray()), editor);

        static byte[] Chunk(int id, params byte[][] content)
        {
            var body = content.SelectMany(b => b).ToArray();
            return new Le().U16(id).I32(6 + body.Length).Raw(body).ToArray();
        }
    }

    // ── Blitz3D ──────────────────────────────────────────────────────────────────────────────

    /// <summary>B3D: the BB3D chunk and its version, one node — name, place, scale, turn — holding a mesh of vertices and triangles.</summary>
    private static byte[] Blitz3d()
    {
        var vrts = new Le().I32(0).I32(0).I32(0);
        foreach (var c in Corners) vrts.F32(c[0]).F32(c[1]).F32(c[2]);
        var tris = new Le().I32(-1);
        foreach (var f in Faces) tris.I32(f[0]).I32(f[1]).I32(f[2]);
        var mesh = Chunk("MESH", new Le().I32(-1).ToArray(), Chunk("VRTS", vrts.ToArray()), Chunk("TRIS", tris.ToArray()));
        var node = Chunk("NODE", new Le().Ascii("tetra\0").F32(0).F32(0).F32(0).F32(1).F32(1).F32(1).F32(1).F32(0).F32(0).F32(0).ToArray(), mesh);
        return Chunk("BB3D", new Le().I32(1).ToArray(), node);

        static byte[] Chunk(string tag, params byte[][] content)
        {
            var body = content.SelectMany(b => b).ToArray();
            return new Le().Ascii(tag).I32(body.Length).Raw(body).ToArray();
        }
    }

    // ── Quake ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// MD2 as Quake II's tools lay it out: the header, one texture coordinate, the triangles, one frame whose corners are bytes scaled
    /// back to 0–1, and last the GL command list (empty: its terminator alone).
    /// </summary>
    private static byte[] Md2()
    {
        const int header = 68, st = header, tris = st + 4, frames = tris + (4 * 12), frameSize = 40 + (4 * 4), glcmds = frames + frameSize, end = glcmds + 4;
        var md2 = new Le().Ascii("IDP2").I32(8).I32(8).I32(8).I32(frameSize)
            .I32(0).I32(4).I32(1).I32(4).I32(1).I32(1)
            .I32(header).I32(st).I32(tris).I32(frames).I32(glcmds).I32(end);
        md2.U16(0).U16(0);                                                   // the one texture coordinate
        foreach (var f in Faces) md2.U16(f[0]).U16(f[1]).U16(f[2]).U16(0).U16(0).U16(0);
        md2.F32(1 / 255f).F32(1 / 255f).F32(1 / 255f).F32(0).F32(0).F32(0).Ascii("frame1", 16);
        foreach (var c in Corners) md2.U8((int)(c[0] * 255)).U8((int)(c[1] * 255)).U8((int)(c[2] * 255)).U8(0);
        md2.I32(0);                                                          // the GL commands' terminator
        return md2.ToArray();
    }

    /// <summary>MD3: the header, one frame, and one surface — its shader, triangles, texture coordinates and corners in 1/64 units.</summary>
    private static byte[] Md3()
    {
        const int header = 108, frame = 56, surfaceHeader = 108;
        const int surfaceAt = header + frame;
        const int shaders = surfaceHeader, triangles = shaders + 68, st = triangles + (4 * 12), xyz = st + (4 * 8), surfaceEnd = xyz + (4 * 8);
        var md3 = new Le().Ascii("IDP3").I32(15).Ascii("tetra", 64).I32(0)
            .I32(1).I32(0).I32(1).I32(0)
            .I32(header).I32(surfaceAt).I32(surfaceAt).I32(surfaceAt + surfaceEnd);
        md3.F32(0).F32(0).F32(0).F32(1).F32(1).F32(1).F32(0).F32(0).F32(0).F32(1.8f).Ascii("frame1", 16);
        md3.Ascii("IDP3").Ascii("tetra", 64).I32(0).I32(1).I32(1).I32(4).I32(4)
            .I32(triangles).I32(shaders).I32(st).I32(xyz).I32(surfaceEnd);
        md3.Ascii("textures/tetra", 64).I32(0);
        foreach (var f in Faces) md3.I32(f[0]).I32(f[1]).I32(f[2]);
        foreach (var _ in Corners) md3.F32(0).F32(0);
        foreach (var c in Corners) md3.U16((int)(c[0] * 64)).U16((int)(c[1] * 64)).U16((int)(c[2] * 64)).U16(0);
        return md3.ToArray();
    }

    /// <summary>Quake's MDL: the header, one 8×8 skin of palette indices, texture coordinates, triangles, and one simple frame.</summary>
    private static byte[] QuakeMdl()
    {
        var mdl = new Le().Ascii("IDPO").I32(6)
            .F32(1 / 255f).F32(1 / 255f).F32(1 / 255f).F32(0).F32(0).F32(0).F32(1.8f).F32(0).F32(0).F32(0.5f)
            .I32(1).I32(8).I32(8).I32(4).I32(4).I32(1).I32(0).I32(0).F32(1);
        mdl.I32(0).Raw(Enumerable.Repeat((byte)0xF0, 64).ToArray());          // one single skin
        foreach (var _ in Corners) mdl.I32(0).I32(0).I32(0);                  // texture coordinates: not on a seam
        foreach (var f in Faces) mdl.I32(1).I32(f[0]).I32(f[1]).I32(f[2]);    // front-facing
        mdl.I32(0).U8(0).U8(0).U8(0).U8(0).U8(255).U8(255).U8(255).U8(0).Ascii("frame1", 16);
        foreach (var c in Corners) mdl.U8((int)(c[0] * 255)).U8((int)(c[1] * 255)).U8((int)(c[2] * 255)).U8(0);
        return mdl.ToArray();
    }

    // ── MilkShape ────────────────────────────────────────────────────────────────────────────

    /// <summary>MS3D: the header, the corners, the triangles with their normals and UVs, one group of them, and no materials or joints.</summary>
    private static byte[] MilkShape()
    {
        var ms3d = new Le().Ascii("MS3D000000").I32(4).U16(Corners.Length);
        foreach (var c in Corners) ms3d.U8(0).F32(c[0]).F32(c[1]).F32(c[2]).U8(0xFF).U8(1);
        ms3d.U16(Faces.Length);
        foreach (var f in Faces)
        {
            ms3d.U16(0).U16(f[0]).U16(f[1]).U16(f[2]);
            for (var k = 0; k < 9; k++) ms3d.F32(k % 3 == 2 ? 1 : 0);        // normals
            for (var k = 0; k < 6; k++) ms3d.F32(0);                          // s, t
            ms3d.U8(1).U8(0);
        }
        ms3d.U16(1).U8(0).Ascii("tetra", 32).U16(Faces.Length);
        for (var i = 0; i < Faces.Length; i++) ms3d.U16(i);
        ms3d.U8(0xFF);                                                        // no material
        ms3d.U16(0).F32(24).F32(0).I32(1).U16(0);                             // materials; fps, time, frames; joints
        return ms3d.ToArray();
    }

    // ── LightWave ────────────────────────────────────────────────────────────────────────────

    /// <summary>LWO2: an IFF form of the surface's tag, one layer, its points, its faces, the faces' surface tags, and the surface.</summary>
    private static byte[] LightWaveObject()
    {
        var pnts = new Be();
        foreach (var c in Corners) pnts.F32(c[0]).F32(c[1]).F32(c[2]);
        var pols = new Be().Ascii("FACE");
        foreach (var f in Faces) pols.U16(3).U16(f[0]).U16(f[1]).U16(f[2]);
        var ptag = new Be().Ascii("SURF");
        for (var i = 0; i < Faces.Length; i++) ptag.U16(i).U16(0);
        var surf = new Be().Ascii("Default\0").Ascii("\0\0").Ascii("COLR").U16(14).F32(0.9f).F32(0.5f).F32(0.2f).U16(0);
        var body = new Be().Ascii("LWO2")
            .Raw(Chunk("TAGS", new Be().Ascii("Default\0").ToArray()))
            .Raw(Chunk("LAYR", new Be().U16(0).U16(0).F32(0).F32(0).F32(0).Ascii("\0\0").ToArray()))
            .Raw(Chunk("PNTS", pnts.ToArray()))
            .Raw(Chunk("POLS", pols.ToArray()))
            .Raw(Chunk("PTAG", ptag.ToArray()))
            .Raw(Chunk("SURF", surf.ToArray()))
            .ToArray();
        return new Be().Ascii("FORM").U32((uint)body.Length).Raw(body).ToArray();

        static byte[] Chunk(string id, byte[] data)
        {
            var c = new Be().Ascii(id).U32((uint)data.Length).Raw(data);
            if (data.Length % 2 == 1) c.U8(0);
            return c.ToArray();
        }
    }

    /// <summary>A big-endian writer, for the IFF formats.</summary>
    private sealed class Be
    {
        private readonly MemoryStream _bytes = new();
        public Be U8(int v) { _bytes.WriteByte((byte)v); return this; }
        public Be U16(int v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v); _bytes.Write(b); return this; }
        public Be U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); _bytes.Write(b); return this; }
        public Be F32(float v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteSingleBigEndian(b, v); _bytes.Write(b); return this; }
        public Be Ascii(string s) { _bytes.Write(Encoding.ASCII.GetBytes(s)); return this; }
        public Be Raw(byte[] b) { _bytes.Write(b); return this; }
        public byte[] ToArray() => _bytes.ToArray();
    }

    // ── Inter-Quake Model ────────────────────────────────────────────────────────────────────

    /// <summary>IQM 2: the header, its text, one mesh, one vertex array of positions, and the triangles.</summary>
    private static byte[] InterQuake()
    {
        var text = Encoding.ASCII.GetBytes("\0tetra\0\0");
        const int header = 124;
        var ofsText = header;
        var ofsMeshes = ofsText + text.Length;
        var ofsArrays = ofsMeshes + 24;
        var ofsPositions = ofsArrays + 20;
        var ofsTriangles = ofsPositions + (Corners.Length * 12);
        var size = ofsTriangles + (Faces.Length * 12);

        var iqm = new Le().Ascii("INTERQUAKEMODEL\0").I32(2).I32(size).I32(0)
            .I32(text.Length).I32(ofsText)
            .I32(1).I32(ofsMeshes)
            .I32(1).I32(Corners.Length).I32(ofsArrays)
            .I32(Faces.Length).I32(ofsTriangles).I32(0)
            .I32(0).I32(0).I32(0).I32(0).I32(0).I32(0)
            .I32(0).I32(0).I32(0).I32(0)
            .I32(0).I32(0).I32(0).I32(0);
        iqm.Raw(text);
        iqm.I32(1).I32(0).I32(0).I32(Corners.Length).I32(0).I32(Faces.Length);    // the mesh: its name, no material, all of it
        iqm.I32(0).I32(0).I32(7).I32(3).I32(ofsPositions);                      // positions, as three floats each
        foreach (var c in Corners) iqm.F32(c[0]).F32(c[1]).F32(c[2]);
        foreach (var f in Faces) iqm.I32(f[0]).I32(f[1]).I32(f[2]);
        return iqm.ToArray();
    }

    // ── PMX ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// PMX 2.0: the header and its index sizes, the model's names and comments, the corners each weighted to the one bone, the faces,
    /// no textures, one material over all the faces, the bone, and no morphs, frames, bodies or joints.
    /// </summary>
    private static byte[] Pmx()
    {
        var pmx = new Le().Ascii("PMX ").F32(2).U8(8).U8(0).U8(0).U8(1).U8(1).U8(1).U8(1).U8(1).U8(1);
        Text(pmx, "tetra"); Text(pmx, "tetra"); Text(pmx, ""); Text(pmx, "");
        pmx.I32(Corners.Length);
        foreach (var c in Corners) pmx.F32(c[0]).F32(c[1]).F32(c[2]).F32(0).F32(0).F32(1).F32(0).F32(0).U8(0).U8(0).F32(1);
        pmx.I32(Faces.Length * 3);
        foreach (var f in Faces) pmx.U8(f[0]).U8(f[1]).U8(f[2]);
        pmx.I32(0);                                                            // textures
        pmx.I32(1);
        Text(pmx, "surface"); Text(pmx, "surface");
        pmx.F32(0.9f).F32(0.5f).F32(0.2f).F32(1)                               // diffuse
           .F32(0.5f).F32(0.5f).F32(0.5f).F32(5)                               // specular, its strength
           .F32(0.3f).F32(0.3f).F32(0.3f)                                      // ambient
           .U8(0).F32(0).F32(0).F32(0).F32(1).F32(1)                           // flags, edge colour and size
           .U8(0xFF).U8(0xFF).U8(0).U8(0).U8(0xFF);                            // no texture, no sphere, its mode, own toon, none
        Text(pmx, "");
        pmx.I32(Faces.Length * 3);                                             // the material's corners
        pmx.I32(1);
        Text(pmx, "root"); Text(pmx, "root");
        pmx.F32(0).F32(0).F32(0).U8(0xFF).I32(0).U16(0).F32(0).F32(1).F32(0); // no parent, layer 0, tail as an offset
        pmx.I32(0).I32(0).I32(0).I32(0);                                       // morphs, display frames, bodies, joints
        return pmx.ToArray();

        static void Text(Le w, string s)
        {
            var b = Encoding.Unicode.GetBytes(s);
            w.I32(b.Length).Raw(b);
        }
    }

    // ── Terragen ─────────────────────────────────────────────────────────────────────────────

    /// <summary>A Terragen terrain: the signature, its size and point counts, its altitudes — a 4×4 grid rising to one corner — and its end.</summary>
    private static byte[] Terragen()
    {
        var ter = new Le().Ascii("TERRAGENTERRAIN ")
            .Ascii("SIZE").U16(3).U16(0)
            .Ascii("XPTS").U16(4).U16(0)
            .Ascii("YPTS").U16(4).U16(0)
            .Ascii("ALTW").U16(64).U16(0);
        for (var y = 0; y < 4; y++)
            for (var x = 0; x < 4; x++) ter.U16((x + y) * 1000);
        return ter.Ascii("EOF ").ToArray();
    }

    // ── IFC ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// IFC 2x3 as STEP text: a project with its units and geometric context, a site under it, and in the site one building element
    /// proxy whose body is the tetrahedron as a faceted boundary representation.
    /// </summary>
    private static string Ifc()
    {
        var text = new StringBuilder(
            "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('ViewDefinition [CoordinationView]'),'2;1');\n" +
            "FILE_NAME('tetra.ifc','2020-01-01T00:00:00',(''),(''),'Nexaflow','Nexaflow','');\nFILE_SCHEMA(('IFC2X3'));\nENDSEC;\nDATA;\n" +
            "#1=IFCPERSON($,$,'',$,$,$,$,$);\n#2=IFCORGANIZATION($,'Nexaflow',$,$,$);\n#3=IFCPERSONANDORGANIZATION(#1,#2,$);\n" +
            "#4=IFCAPPLICATION(#2,'1.0','Nexaflow','Nexaflow');\n#5=IFCOWNERHISTORY(#3,#4,$,.ADDED.,$,$,$,1577836800);\n" +
            "#7=IFCSIUNIT(*,.LENGTHUNIT.,$,.METRE.);\n#8=IFCUNITASSIGNMENT((#7));\n#9=IFCCARTESIANPOINT((0.,0.,0.));\n" +
            "#10=IFCAXIS2PLACEMENT3D(#9,$,$);\n#11=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#10,$);\n" +
            "#12=IFCPROJECT('0YvctVUKr0kugbFTf53O9L',#5,'Project',$,$,$,$,(#11),#8);\n#13=IFCLOCALPLACEMENT($,#10);\n" +
            "#14=IFCSITE('2zS5Ee4L9Fau6u7pi2b3Xc',#5,'Site',$,$,#13,$,$,.ELEMENT.,$,$,$,$,$);\n" +
            "#15=IFCRELAGGREGATES('1aB2cD3eF4gH5iJ6kL7mN8',#5,$,$,#12,(#14));\n");
        for (var i = 0; i < Corners.Length; i++)
            text.Append($"#{20 + i}=IFCCARTESIANPOINT(({Corners[i][0]:0.0},{Corners[i][1]:0.0},{Corners[i][2]:0.0}));\n");
        var faces = new List<int>();
        for (var i = 0; i < Faces.Length; i++)
        {
            var at = 30 + (i * 3);
            text.Append($"#{at}=IFCPOLYLOOP((#{20 + Faces[i][0]},#{20 + Faces[i][1]},#{20 + Faces[i][2]}));\n");
            text.Append($"#{at + 1}=IFCFACEOUTERBOUND(#{at},.T.);\n#{at + 2}=IFCFACE((#{at + 1}));\n");
            faces.Add(at + 2);
        }
        text.Append($"#50=IFCCLOSEDSHELL(({string.Join(",", faces.Select(f => $"#{f}"))}));\n#51=IFCFACETEDBREP(#50);\n");
        text.Append("#52=IFCSHAPEREPRESENTATION(#11,'Body','Brep',(#51));\n#53=IFCPRODUCTDEFINITIONSHAPE($,$,(#52));\n");
        text.Append("#54=IFCLOCALPLACEMENT(#13,#10);\n#55=IFCBUILDINGELEMENTPROXY('3cD4eF5gH6iJ7kL8mN9oP0',#5,'Tetra',$,$,#54,#53,$,$);\n");
        text.Append("#56=IFCRELCONTAINEDINSPATIALSTRUCTURE('0aB1cD2eF3gH4iJ5kL6mN7',#5,$,$,(#55),#14);\nENDSEC;\nEND-ISO-10303-21;\n");
        return text.ToString();
    }

    /// <summary>The IFC file zipped, as an .ifczip holds one.</summary>
    private static byte[] IfcZip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("tetra.ifc", CompressionLevel.Optimal);
            entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var s = entry.Open();
            s.Write(Encoding.ASCII.GetBytes(Ifc()));
        }
        return ms.ToArray();
    }
}
