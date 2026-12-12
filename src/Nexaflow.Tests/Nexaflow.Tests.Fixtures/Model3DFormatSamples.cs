using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// One valid file of every 3D model format the file map opens beyond the STL, OBJ and glTF in <c>model3d/</c>, each the same
/// tetrahedron — corners (0,0,0), (1,0,0), (0,1,0), (0,0,1), four faces wound outward — written as that format writes a mesh: the text
/// formats as their exporters write them, the zipped ones as their packagers zip them, and glb (and VRM, which is a glb) as a JSON
/// chunk and a binary chunk. Every one loads through the viewer's own importers.
/// </summary>
internal sealed class Model3DFormatSamples : ISampleSet
{
    private static readonly float[][] Corners = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]];
    private static readonly int[][] Faces = [[0, 2, 1], [0, 1, 3], [0, 3, 2], [1, 2, 3]];

    public string SubDirectory => "model3d-formats";

    public IReadOnlyList<SampleFile> Files { get; } =
    [
        SampleFile.Text("tetra.off", Off()),
        SampleFile.Text("tetra.ply", Ply()),
        SampleFile.Text("tetra.x", DirectX()),
        SampleFile.Text("tetra.nff", Nff()),
        SampleFile.Text("tetra.enff", Sense8()),
        SampleFile.Text("tetra.ac", Ac3d()),
        SampleFile.Text("tetra.ac3d", Ac3d()),
        SampleFile.Text("tetra.acc", Ac3d()),
        SampleFile.Text("tetra.ase", Ase()),
        SampleFile.Text("tetra.smd", Smd()),
        SampleFile.Text("tetra.dxf", Dxf()),
        SampleFile.Text("tetra.dae", Collada()),
        SampleFile.Text("tetra.amf", Amf()),
        SampleFile.Text("tetra.x3d", X3d()),
        SampleFile.Text("tetra.xgl", Xgl()),
        SampleFile.Raw("tetra.zgl", Zlib(Encoding.UTF8.GetBytes(Xgl()))),
        SampleFile.Text("tetra.irrmesh", IrrMesh()),
        SampleFile.Text("scene.irr", IrrScene()),
        SampleFile.Text("tetra.ogex", OpenGex()),
        SampleFile.Text("tetra.md5mesh", Md5Mesh()),
        SampleFile.Text("tetra.cob", Caligari()),
        SampleFile.Text("tetra.fbx", FbxAscii()),
        SampleFile.Raw("tetra.3mf", ThreeMf()),
        SampleFile.Raw("tetra.zae", Zae()),
        SampleFile.Raw("tetra.glb", Glb(vrm: false)),
        SampleFile.Raw("avatar.vrm", Glb(vrm: true)),
    ];

    private static string F(float v) => v.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture);

    private static string Lines(Func<float[], string> corner) => string.Concat(Corners.Select(c => corner(c) + "\n"));

    private static string Off() =>
        "OFF\n4 4 0\n" + Lines(c => $"{F(c[0])} {F(c[1])} {F(c[2])}") + string.Concat(Faces.Select(f => $"3 {f[0]} {f[1]} {f[2]}\n"));

    private static string Ply() =>
        "ply\nformat ascii 1.0\ncomment a tetrahedron\nelement vertex 4\nproperty float x\nproperty float y\nproperty float z\n" +
        "element face 4\nproperty list uchar int vertex_indices\nend_header\n" +
        Lines(c => $"{F(c[0])} {F(c[1])} {F(c[2])}") + string.Concat(Faces.Select(f => $"3 {f[0]} {f[1]} {f[2]}\n"));

    private static string DirectX() =>
        "xof 0303txt 0032\n\nMesh tetra {\n 4;\n" +
        string.Join(",\n", Corners.Select(c => $" {F(c[0])};{F(c[1])};{F(c[2])};")) + ";\n 4;\n" +
        string.Join(",\n", Faces.Select(f => $" 3;{f[0]},{f[1]},{f[2]};")) + ";\n}\n";

    /// <summary>Neutral File Format: a viewpoint, a background, a fill colour, then each face as a polygon of its corners.</summary>
    private static string Nff()
    {
        var text = new StringBuilder("v\nfrom 2 2 2\nat 0 0 0\nup 0 0 1\nangle 45\nhither 0.1\nresolution 640 480\nb 0.1 0.1 0.1\nf 0.9 0.5 0.2 1 0 0 0 0\n");
        foreach (var face in Faces)
        {
            text.Append("p 3\n");
            foreach (var i in face) text.Append($"{F(Corners[i][0])} {F(Corners[i][1])} {F(Corners[i][2])}\n");
        }
        return text.ToString();
    }

    /// <summary>Sense8's enhanced NFF: an object's name, its corners, then its faces — count, corners, colour.</summary>
    private static string Sense8() =>
        "nff\nversion 2.0\ntetra\n4\n" + Lines(c => $"{F(c[0])} {F(c[1])} {F(c[2])}") + "4\n" +
        string.Concat(Faces.Select((f, n) => $"3 {f[0]} {f[1]} {f[2]} 0x{(0xFF0000 >> (n * 4)) | 0x2040:x6}\n"));

    private static string Ac3d()
    {
        var text = new StringBuilder("AC3Db\nMATERIAL \"orange\" rgb 0.9 0.5 0.2  amb 0.2 0.2 0.2  emis 0 0 0  spec 0.5 0.5 0.5  shi 10  trans 0\n");
        text.Append("OBJECT world\nkids 1\nOBJECT poly\nname \"tetra\"\nnumvert 4\n").Append(Lines(c => $"{F(c[0])} {F(c[1])} {F(c[2])}"));
        text.Append("numsurf 4\n");
        foreach (var face in Faces)
            text.Append("SURF 0x10\nmat 0\nrefs 3\n").Append(string.Concat(face.Select(i => $"{i} 0 0\n")));
        return text.Append("kids 0\n").ToString();
    }

    /// <summary>3ds Max's ASCII export: one geometry object holding its mesh's corner and face lists.</summary>
    private static string Ase()
    {
        var text = new StringBuilder("*3DSMAX_ASCIIEXPORT\t200\n*COMMENT \"a tetrahedron\"\n*GEOMOBJECT {\n\t*NODE_NAME \"tetra\"\n\t*MESH {\n\t\t*TIMEVALUE 0\n");
        text.Append("\t\t*MESH_NUMVERTEX 4\n\t\t*MESH_NUMFACES 4\n\t\t*MESH_VERTEX_LIST {\n");
        for (var i = 0; i < Corners.Length; i++) text.Append($"\t\t\t*MESH_VERTEX {i}\t{F(Corners[i][0])}\t{F(Corners[i][1])}\t{F(Corners[i][2])}\n");
        text.Append("\t\t}\n\t\t*MESH_FACE_LIST {\n");
        for (var i = 0; i < Faces.Length; i++)
            text.Append($"\t\t\t*MESH_FACE {i}:\tA:\t{Faces[i][0]} B:\t{Faces[i][1]} C:\t{Faces[i][2]} AB:\t1 BC:\t1 CA:\t1\t*MESH_SMOOTHING 1\t*MESH_MTLID 0\n");
        return text.Append("\t\t}\n\t}\n}\n").ToString();
    }

    /// <summary>Valve's studiomdl source: one bone at rest, then each triangle — its material, and per corner its bone, place, normal and UV.</summary>
    private static string Smd()
    {
        var text = new StringBuilder("version 1\nnodes\n0 \"root\" -1\nend\nskeleton\ntime 0\n0 0 0 0 0 0 0\nend\ntriangles\n");
        foreach (var face in Faces)
        {
            text.Append("tetra\n");
            foreach (var i in face) text.Append($"0 {F(Corners[i][0])} {F(Corners[i][1])} {F(Corners[i][2])} 0 0 1 0 0\n");
        }
        return text.Append("end\n").ToString();
    }

    /// <summary>AutoCAD's exchange format: an entities section of 3DFACEs, each triangle's third corner given again as its fourth.</summary>
    private static string Dxf()
    {
        var text = new StringBuilder("0\nSECTION\n2\nENTITIES\n");
        foreach (var face in Faces)
        {
            text.Append("0\n3DFACE\n8\ntetra\n");
            int[] corners = [face[0], face[1], face[2], face[2]];
            for (var k = 0; k < 4; k++)
            {
                var c = Corners[corners[k]];
                text.Append($"1{k}\n{F(c[0])}\n2{k}\n{F(c[1])}\n3{k}\n{F(c[2])}\n");
            }
        }
        return text.Append("0\nENDSEC\n0\nEOF\n").ToString();
    }

    private static string Positions => string.Join(" ", Corners.SelectMany(c => c).Select(F));

    private static string Indices => string.Join(" ", Faces.SelectMany(f => f));

    private static string Collada() => $$"""
        <?xml version="1.0" encoding="utf-8"?>
        <COLLADA xmlns="http://www.collada.org/2005/11/COLLADASchema" version="1.4.1">
          <asset><unit name="meter" meter="1"/><up_axis>Z_UP</up_axis></asset>
          <library_geometries>
            <geometry id="tetra" name="tetra">
              <mesh>
                <source id="tetra-positions">
                  <float_array id="tetra-positions-array" count="12">{{Positions}}</float_array>
                  <technique_common>
                    <accessor source="#tetra-positions-array" count="4" stride="3">
                      <param name="X" type="float"/><param name="Y" type="float"/><param name="Z" type="float"/>
                    </accessor>
                  </technique_common>
                </source>
                <vertices id="tetra-vertices"><input semantic="POSITION" source="#tetra-positions"/></vertices>
                <triangles count="4"><input semantic="VERTEX" source="#tetra-vertices" offset="0"/><p>{{Indices}}</p></triangles>
              </mesh>
            </geometry>
          </library_geometries>
          <library_visual_scenes>
            <visual_scene id="scene"><node id="tetra-node" name="tetra"><instance_geometry url="#tetra"/></node></visual_scene>
          </library_visual_scenes>
          <scene><instance_visual_scene url="#scene"/></scene>
        </COLLADA>
        """;

    private static string Amf() =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<amf unit=\"millimeter\" version=\"1.1\">\n <object id=\"0\">\n  <mesh>\n   <vertices>\n" +
        string.Concat(Corners.Select(c => $"    <vertex><coordinates><x>{F(c[0])}</x><y>{F(c[1])}</y><z>{F(c[2])}</z></coordinates></vertex>\n")) +
        "   </vertices>\n   <volume>\n" +
        string.Concat(Faces.Select(f => $"    <triangle><v1>{f[0]}</v1><v2>{f[1]}</v2><v3>{f[2]}</v3></triangle>\n")) +
        "   </volume>\n  </mesh>\n </object>\n</amf>\n";

    private static string X3d() =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE X3D PUBLIC \"ISO//Web3D//DTD X3D 3.3//EN\" \"http://www.web3d.org/specifications/x3d-3.3.dtd\">\n" +
        "<X3D profile=\"Interchange\" version=\"3.3\">\n <Scene>\n  <Shape>\n   <Appearance><Material diffuseColor=\"0.9 0.5 0.2\"/></Appearance>\n" +
        $"   <IndexedFaceSet coordIndex=\"{string.Join(" ", Faces.Select(f => $"{f[0]} {f[1]} {f[2]} -1"))}\">\n" +
        $"    <Coordinate point=\"{Positions}\"/>\n   </IndexedFaceSet>\n  </Shape>\n </Scene>\n</X3D>\n";

    /// <summary>XGL: the mesh's material, points and faces — each face naming its material and its three corners' points — and an object
    /// placing the mesh.</summary>
    private static string Xgl()
    {
        var text = new StringBuilder("<WORLD>\n <BACKGROUND><BACKCOLOR>0.1,0.1,0.1</BACKCOLOR></BACKGROUND>\n <MESH ID=\"0\">\n");
        text.Append("  <MAT ID=\"0\"><AMB>0.2,0.2,0.2</AMB><DIFF>0.9,0.5,0.2</DIFF><SPEC>0.5,0.5,0.5</SPEC><EMISS>0,0,0</EMISS><SHINE>10</SHINE><ALPHA>1</ALPHA></MAT>\n");
        for (var i = 0; i < Corners.Length; i++) text.Append($"  <P ID=\"{i}\">{F(Corners[i][0])},{F(Corners[i][1])},{F(Corners[i][2])}</P>\n");
        foreach (var f in Faces)
            text.Append($"  <F><MATREF>0</MATREF><FV1><PREF>{f[0]}</PREF></FV1><FV2><PREF>{f[1]}</PREF></FV2><FV3><PREF>{f[2]}</PREF></FV3></F>\n");
        return text.Append(" </MESH>\n <OBJECT><MESHREF>0</MESHREF></OBJECT>\n</WORLD>\n").ToString();
    }

    private static byte[] Zlib(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }

    /// <summary>Irrlicht's mesh: one buffer of standard vertices — place, normal, colour, UV — and the triangles' indices.</summary>
    private static string IrrMesh() =>
        "<?xml version=\"1.0\"?>\n<mesh xmlns=\"http://irrlicht.sourceforge.net/IRRMESH_09_2007\" version=\"1.0\">\n<buffer>\n" +
        "<material>\n<color name=\"Diffuse\" value=\"ffe68033\" />\n</material>\n" +
        "<vertices type=\"standard\" vertexCount=\"4\">\n" + Lines(c => $"{F(c[0])} {F(c[1])} {F(c[2])} 0 0 1 ffffffff 0 0") + "</vertices>\n" +
        $"<indices indexCount=\"12\">{Indices}</indices>\n</buffer>\n</mesh>\n";

    /// <summary>An Irrlicht scene placing the mesh beside it.</summary>
    private static string IrrScene() =>
        "<?xml version=\"1.0\"?>\n<irr_scene>\n<attributes>\n<string name=\"Name\" value=\"root\" />\n</attributes>\n" +
        "<node type=\"mesh\">\n<attributes>\n<string name=\"Name\" value=\"tetra\" />\n<vector3d name=\"Position\" value=\"0.000000, 0.000000, 0.000000\" />\n" +
        "<vector3d name=\"Rotation\" value=\"0.000000, 0.000000, 0.000000\" />\n<vector3d name=\"Scale\" value=\"1.000000, 1.000000, 1.000000\" />\n" +
        "<string name=\"Mesh\" value=\"tetra.irrmesh\" />\n</attributes>\n</node>\n</irr_scene>\n";

    private static string OpenGex() =>
        "Metric (key = \"distance\") {float {1.0}}\nMetric (key = \"up\") {string {\"z\"}}\n\n" +
        "GeometryNode $node1\n{\n\tName {string {\"tetra\"}}\n\tObjectRef {ref {$geometry1}}\n}\n\n" +
        "GeometryObject $geometry1\n{\n\tMesh (primitive = \"triangles\")\n\t{\n" +
        $"\t\tVertexArray (attrib = \"position\")\n\t\t{{\n\t\t\tfloat[3] {{{string.Join(", ", Corners.Select(c => $"{{{F(c[0])}, {F(c[1])}, {F(c[2])}}}"))}}}\n\t\t}}\n" +
        $"\t\tIndexArray\n\t\t{{\n\t\t\tunsigned_int32[3] {{{string.Join(", ", Faces.Select(f => $"{{{f[0]}, {f[1]}, {f[2]}}}"))}}}\n\t\t}}\n\t}}\n}}\n";

    /// <summary>id Tech 4's MD5 mesh: one joint at the origin, every corner a single full weight on it at the corner's place.</summary>
    private static string Md5Mesh()
    {
        var text = new StringBuilder("MD5Version 10\ncommandline \"\"\n\nnumJoints 1\nnumMeshes 1\n\njoints {\n\t\"origin\"\t-1 ( 0 0 0 ) ( 0 0 0 )\n}\n\n");
        text.Append("mesh {\n\tshader \"tetra\"\n\n\tnumverts 4\n");
        for (var i = 0; i < Corners.Length; i++) text.Append($"\tvert {i} ( 0 0 ) {i} 1\n");
        text.Append("\n\tnumtris 4\n");
        for (var i = 0; i < Faces.Length; i++) text.Append($"\ttri {i} {Faces[i][0]} {Faces[i][1]} {Faces[i][2]}\n");
        text.Append("\n\tnumweights 4\n");
        for (var i = 0; i < Corners.Length; i++) text.Append($"\tweight {i} 0 1.0 ( {F(Corners[i][0])} {F(Corners[i][1])} {F(Corners[i][2])} )\n");
        return text.Append("}\n").ToString();
    }

    /// <summary>Caligari trueSpace's ASCII scene: the fixed 32-byte header, then one polygon chunk — its frame, corners and faces.</summary>
    private static string Caligari()
    {
        var text = new StringBuilder("Caligari V00.01ALH".PadRight(31) + "\n");
        text.Append("PolH V0.08 Id 1 Parent 0 Size 00000000\nName tetra\ncenter 0 0 0\nx axis 1 0 0\ny axis 0 1 0\nz axis 0 0 1\n");
        text.Append("Transform\n1 0 0 0\n0 1 0 0\n0 0 1 0\n0 0 0 1\nWorld Vertices 4\n").Append(Lines(c => $"{F(c[0])} {F(c[1])} {F(c[2])}"));
        text.Append("Texture Vertices 1\n0 0\nFaces 4\n");
        foreach (var f in Faces) text.Append($"Face verts 3 flags 0 mat 0\n<{f[0]},0> <{f[1]},0> <{f[2]},0>\n");
        return text.Append("END V1.00 Id 0 Parent 0 Size 0\n").ToString();
    }

    /// <summary>
    /// FBX 7.4 as text: the header extension, a mesh geometry (each polygon's last index written as its one's complement, which is how
    /// FBX ends a polygon), a model, and the connections hanging the geometry on the model and the model on the scene.
    /// </summary>
    private static string FbxAscii() =>
        "; FBX 7.4.0 project file\nFBXHeaderExtension:  {\n\tFBXHeaderVersion: 1003\n\tFBXVersion: 7400\n\tCreator: \"Nexaflow\"\n}\n" +
        "GlobalSettings:  {\n\tVersion: 1000\n}\n" +
        "Objects:  {\n\tGeometry: 1000, \"Geometry::tetra\", \"Mesh\" {\n" +
        $"\t\tVertices: *12 {{\n\t\t\ta: {string.Join(",", Corners.SelectMany(c => c).Select(F))}\n\t\t}}\n" +
        $"\t\tPolygonVertexIndex: *12 {{\n\t\t\ta: {string.Join(",", Faces.Select(f => $"{f[0]},{f[1]},{-f[2] - 1}"))}\n\t\t}}\n" +
        "\t\tGeometryVersion: 124\n\t}\n\tModel: 2000, \"Model::tetra\", \"Mesh\" {\n\t\tVersion: 232\n\t}\n}\n" +
        "Connections:  {\n\tC: \"OO\",1000,2000\n\tC: \"OO\",2000,0\n}\n";

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = entry.Open();
                s.Write(Encoding.UTF8.GetBytes(text));
            }
        return ms.ToArray();
    }

    /// <summary>3D Manufacturing Format: the package's content types and relationship to its model, and the model's mesh.</summary>
    private static byte[] ThreeMf() => Zip(
        ("[Content_Types].xml",
         "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
         "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
         "<Default Extension=\"model\" ContentType=\"application/vnd.ms-package.3dmanufacturing-3dmodel+xml\"/></Types>\n"),
        ("_rels/.rels",
         "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
         "<Relationship Target=\"/3D/3dmodel.model\" Id=\"rel0\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/></Relationships>\n"),
        ("3D/3dmodel.model",
         "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<model unit=\"millimeter\" xml:lang=\"en-US\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\">\n" +
         " <resources>\n  <object id=\"1\" type=\"model\">\n   <mesh>\n    <vertices>\n" +
         string.Concat(Corners.Select(c => $"     <vertex x=\"{F(c[0])}\" y=\"{F(c[1])}\" z=\"{F(c[2])}\"/>\n")) +
         "    </vertices>\n    <triangles>\n" +
         string.Concat(Faces.Select(f => $"     <triangle v1=\"{f[0]}\" v2=\"{f[1]}\" v3=\"{f[2]}\"/>\n")) +
         "    </triangles>\n   </mesh>\n  </object>\n </resources>\n <build>\n  <item objectid=\"1\"/>\n </build>\n</model>\n"));

    /// <summary>A zipped Collada: the document, and the manifest naming it as the root.</summary>
    private static byte[] Zae() => Zip(
        ("manifest.xml", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<dae_root>./tetra.dae</dae_root>\n"),
        ("tetra.dae", Collada()));

    /// <summary>
    /// A binary glTF: the header, a JSON chunk describing one mesh of one triangle list, and a binary chunk holding its positions and
    /// indices. A VRM is the same container declaring the VRM extension and the humanoid it would name.
    /// </summary>
    private static byte[] Glb(bool vrm)
    {
        var bin = new byte[(12 * 4) + (12 * 2)];
        var at = 0;
        foreach (var c in Corners)
            foreach (var v in c)
            {
                BinaryPrimitives.WriteSingleLittleEndian(bin.AsSpan(at), v);
                at += 4;
            }
        foreach (var i in Faces.SelectMany(f => f))
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bin.AsSpan(at), (ushort)i);
            at += 2;
        }

        var extensions = vrm
            ? ",\"extensionsUsed\":[\"VRM\"],\"extensions\":{\"VRM\":{\"exporterVersion\":\"Nexaflow\",\"specVersion\":\"0.0\",\"meta\":{\"title\":\"Tetra\",\"version\":\"1.0\",\"author\":\"Nexaflow\"},\"humanoid\":{\"humanBones\":[]}}}"
            : "";
        var json = "{\"asset\":{\"version\":\"2.0\",\"generator\":\"Nexaflow\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0,\"name\":\"tetra\"}]," +
                   "\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1}]}]," +
                   "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":4,\"type\":\"VEC3\",\"min\":[0,0,0],\"max\":[1,1,1]}," +
                   "{\"bufferView\":1,\"componentType\":5123,\"count\":12,\"type\":\"SCALAR\"}]," +
                   "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":48,\"target\":34962},{\"buffer\":0,\"byteOffset\":48,\"byteLength\":24,\"target\":34963}]," +
                   $"\"buffers\":[{{\"byteLength\":{bin.Length}}}]{extensions}}}";
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var jsonPadded = jsonBytes.Concat(Enumerable.Repeat((byte)' ', (4 - (jsonBytes.Length % 4)) % 4)).ToArray();

        var glb = new byte[12 + 8 + jsonPadded.Length + 8 + bin.Length];
        "glTF"u8.CopyTo(glb);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(8), (uint)glb.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(12), (uint)jsonPadded.Length);
        "JSON"u8.CopyTo(glb.AsSpan(16));
        jsonPadded.CopyTo(glb, 20);
        var binAt = 20 + jsonPadded.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(binAt), (uint)bin.Length);
        glb[binAt + 4] = (byte)'B';
        glb[binAt + 5] = (byte)'I';
        glb[binAt + 6] = (byte)'N';
        glb[binAt + 7] = 0;
        bin.CopyTo(glb, binAt + 8);
        return glb;
    }
}
