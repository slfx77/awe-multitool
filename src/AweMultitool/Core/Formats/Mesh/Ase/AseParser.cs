using System.Globalization;
using System.Numerics;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     Reader for 3ds Max ASCII scene exports (<c>.ASE</c>), which is how this game ships its 254
///     character and prop meshes.
/// </summary>
/// <remarks>
///     <para>
///         The grammar is uniform: a line is <c>*TAG</c> followed by values, and a value may be a brace
///         block. Rather than special-casing each tag's arity, the reader tokenises the whole file and lets
///         each handler pull the fields it knows about, which keeps unknown tags harmless.
///     </para>
///     <para>
///         Numbers are parsed with the invariant culture. The files were written by an English-locale Max,
///         and a comma-decimal locale would otherwise silently read <c>0.5</c> as <c>5</c>.
///     </para>
/// </remarks>
public static class AseParser
{
    /// <summary>Max's fixed tick rate. Every scene in this game satisfies frameSpeed × ticks = 4800.</summary>
    public const int TicksPerSecond = 4800;

    public static bool IsAse(string text)
    {
        return text.StartsWith("*3DSMAX_ASCIIEXPORT", StringComparison.Ordinal);
    }

    /// <summary>Reads a scene from disc, remembering the file name the class table keys on.</summary>
    /// <param name="path">The source file retaining its physical basename and absolute identity.</param>
    /// <param name="content">Optional same-read fingerprint, borrowed only during decoding.</param>
    /// <returns>The original parsed scene and source identity.</returns>
    public static AseScene ParseFile(string path, SourceReadFingerprint? content = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var absolutePath = Path.GetFullPath(path);
        return ParseCore(SourceFileRead.ReadAllText(absolutePath, content), Path.GetFileNameWithoutExtension(absolutePath),
            Path.GetFileName(absolutePath), new Uri(absolutePath).AbsoluteUri);
    }

    /// <summary>Parses supplied text, retaining the native source basename without inventing a file identity.</summary>
    public static AseScene Parse(string text, string name = "scene", string? sourceFile = null) =>
        ParseCore(text, name, sourceFile, null);

    /// <summary>Parses normalized text with the exact optional identity supplied by the file-reading boundary.</summary>
    private static AseScene ParseCore(string text, string name, string? sourceFile, string? sourceIdentity)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!IsAse(text))
        {
            throw new InvalidDataException($"'{name}': missing the *3DSMAX_ASCIIEXPORT header.");
        }

        var reader = new AseTokenReader(text, name);
        var materials = new List<AseMaterial>();
        var objects = new List<AseGeometryObject>();
        var firstFrame = 0;
        var lastFrame = 0;
        var frameSpeed = 30;
        var ticksPerFrame = 160;

        while (reader.TryReadTag(out var tag))
        {
            switch (tag)
            {
                case "*SCENE":
                    ReadScene(reader, ref firstFrame, ref lastFrame, ref frameSpeed, ref ticksPerFrame);
                    break;
                case "*MATERIAL_LIST":
                    materials.AddRange(ReadMaterialList(reader));
                    break;
                case "*GEOMOBJECT":
                    objects.Add(ReadGeometryObject(reader));
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        return new AseScene
        {
            Name = name,
            SourceFile = sourceFile ?? name + ".ASE",
            SourceIdentity = sourceIdentity,
            Materials = materials,
            Objects = objects,
            FirstFrame = firstFrame,
            LastFrame = lastFrame,
            FrameSpeed = frameSpeed,
            TicksPerFrame = ticksPerFrame
        };
    }

    private static void ReadScene(
        AseTokenReader reader, ref int firstFrame, ref int lastFrame, ref int frameSpeed, ref int ticksPerFrame)
    {
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            switch (tag)
            {
                case "*SCENE_FIRSTFRAME": firstFrame = reader.ReadInt(); break;
                case "*SCENE_LASTFRAME": lastFrame = reader.ReadInt(); break;
                case "*SCENE_FRAMESPEED": frameSpeed = reader.ReadInt(); break;
                case "*SCENE_TICKSPERFRAME": ticksPerFrame = reader.ReadInt(); break;
                default: reader.SkipValue(); break;
            }
        }
    }

    private static List<AseMaterial> ReadMaterialList(AseTokenReader reader)
    {
        var materials = new List<AseMaterial>();
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag == "*MATERIAL")
            {
                reader.ReadInt(); // slot index, which matches list order in every file here
                materials.Add(ReadMaterial(reader));
            }
            else
            {
                reader.SkipValue();
            }
        }

        return materials;
    }

    private static AseMaterial ReadMaterial(AseTokenReader reader)
    {
        var name = "material";
        var diffuse = Vector3.One;
        var transparency = 0f;
        string? bitmap = null;
        var subMaterials = new List<AseMaterial>();

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            switch (tag)
            {
                case "*MATERIAL_NAME":
                    name = reader.ReadString();
                    break;
                case "*MATERIAL_DIFFUSE":
                    diffuse = reader.ReadVector3();
                    break;
                case "*MATERIAL_TRANSPARENCY":
                    transparency = reader.ReadFloat();
                    break;
                case "*MAP_DIFFUSE":
                    bitmap = ReadMapBitmap(reader) ?? bitmap;
                    break;
                case "*SUBMATERIAL":
                    reader.ReadInt();
                    subMaterials.Add(ReadMaterial(reader));
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        return new AseMaterial
        {
            Name = name,
            Diffuse = diffuse,
            Transparency = transparency,
            DiffuseBitmap = bitmap,
            SubMaterials = subMaterials
        };
    }

    private static string? ReadMapBitmap(AseTokenReader reader)
    {
        string? bitmap = null;
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag == "*BITMAP")
            {
                bitmap = reader.ReadString();
            }
            else
            {
                reader.SkipValue();
            }
        }

        return bitmap;
    }

    /// <summary>Reads one object and orders its poses by tick time while retaining authored order at equal times.</summary>
    /// <param name="reader">The token reader positioned before the object's opening brace.</param>
    /// <returns>The object's transform, material reference and complete ordered mesh poses.</returns>
    /// <exception cref="InvalidDataException">Required structure or numeric mesh data is malformed.</exception>
    private static AseGeometryObject ReadGeometryObject(AseTokenReader reader)
    {
        var name = "object";
        var materialRef = -1;
        var transform = Matrix4x4.Identity;
        var frames = new List<AseMeshFrame>();

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            switch (tag)
            {
                case "*NODE_NAME":
                    name = reader.ReadString();
                    break;
                case "*NODE_TM":
                    transform = ReadNodeTransform(reader);
                    break;
                case "*MATERIAL_REF":
                    materialRef = reader.ReadInt();
                    break;
                case "*MESH":
                    frames.Add(ReadMesh(reader));
                    break;
                case "*MESH_ANIMATION":
                    // An animated object keeps every pose here instead of holding one *MESH
                    // directly, so a reader that only looks for *MESH finds no geometry at all.
                    ReadMeshAnimation(reader, frames);
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        // Keep authored order among equal times: the writer and normalized adapter select the
        // last authored pose at a coincident key. Unequal times remain ascending.
        frames = frames.OrderBy(static frame => frame.TimeValue).ToList();

        return new AseGeometryObject
        {
            Name = name,
            MaterialRef = materialRef,
            NodeTransform = transform,
            Frames = frames
        };
    }

    private static void ReadMeshAnimation(AseTokenReader reader, List<AseMeshFrame> frames)
    {
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag == "*MESH")
            {
                frames.Add(ReadMesh(reader));
            }
            else
            {
                reader.SkipValue();
            }
        }
    }

    private static Matrix4x4 ReadNodeTransform(AseTokenReader reader)
    {
        var rows = new Vector3[4];
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            switch (tag)
            {
                case "*TM_ROW0": rows[0] = reader.ReadVector3(); break;
                case "*TM_ROW1": rows[1] = reader.ReadVector3(); break;
                case "*TM_ROW2": rows[2] = reader.ReadVector3(); break;
                case "*TM_ROW3": rows[3] = reader.ReadVector3(); break;
                default: reader.SkipValue(); break;
            }
        }

        return new Matrix4x4(
            rows[0].X, rows[0].Y, rows[0].Z, 0f,
            rows[1].X, rows[1].Y, rows[1].Z, 0f,
            rows[2].X, rows[2].Y, rows[2].Z, 0f,
            rows[3].X, rows[3].Y, rows[3].Z, 1f);
    }

    private static AseMeshFrame ReadMesh(AseTokenReader reader)
    {
        var timeValue = 0;
        Vector3[] vertices = [];
        AseFace[] faces = [];
        Vector2[] texCoords = [];
        AseTextureFace[] texFaces = [];
        Vector3[] cornerNormals = [];

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            switch (tag)
            {
                case "*TIMEVALUE":
                    timeValue = reader.ReadInt();
                    break;
                case "*MESH_NUMVERTEX":
                    vertices = new Vector3[reader.ReadCount()];
                    break;
                case "*MESH_NUMFACES":
                    faces = new AseFace[reader.ReadCount()];
                    break;
                case "*MESH_NUMTVERTEX":
                    texCoords = new Vector2[reader.ReadCount()];
                    break;
                case "*MESH_NUMTVFACES":
                    texFaces = new AseTextureFace[reader.ReadCount()];
                    break;
                case "*MESH_VERTEX_LIST":
                    ReadVertexList(reader, vertices);
                    break;
                case "*MESH_FACE_LIST":
                    ReadFaceList(reader, faces);
                    break;
                case "*MESH_TVERTLIST":
                    ReadTexCoordList(reader, texCoords);
                    break;
                case "*MESH_TFACELIST":
                    ReadTexFaceList(reader, texFaces);
                    break;
                case "*MESH_NORMALS":
                    cornerNormals = ReadNormals(reader, faces.Length);
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        return new AseMeshFrame
        {
            TimeValue = timeValue,
            Vertices = vertices,
            Faces = faces,
            TexCoords = texCoords,
            TexFaces = texFaces,
            CornerNormals = cornerNormals
        };
    }

    private static void ReadVertexList(AseTokenReader reader, Vector3[] vertices)
    {
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag != "*MESH_VERTEX")
            {
                reader.SkipValue();
                continue;
            }

            var index = reader.ReadInt();
            var value = reader.ReadVector3();
            if ((uint)index < (uint)vertices.Length)
            {
                vertices[index] = value;
            }
        }
    }

    private static void ReadFaceList(AseTokenReader reader, AseFace[] faces)
    {
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag != "*MESH_FACE")
            {
                reader.SkipValue();
                continue;
            }

            ParseFaceRecord(reader.ReadRestOfLine(), faces);
        }
    }

    /// <summary>
    ///     Parses one <c>*MESH_FACE</c> record, which is a single line of labelled fields:
    ///     <c>0: A: 1 B: 2 C: 3 AB: 1 BC: 1 CA: 1 *MESH_SMOOTHING 1 *MESH_MTLID 0</c>.
    /// </summary>
    /// <remarks>
    ///     Read by label rather than by position: the edge-visibility flags, the smoothing group and the
    ///     material id are all optional, and <c>*MESH_SMOOTHING</c> may carry a comma-separated list or
    ///     nothing at all.
    /// </remarks>
    private static void ParseFaceRecord(ReadOnlySpan<char> line, AseFace[] faces)
    {
        var index = -1;
        var a = 0;
        var b = 0;
        var c = 0;
        var materialId = 0;
        string? pending = null;

        foreach (var range in line.Split(' '))
        {
            var token = line[range].Trim();
            if (token.IsEmpty)
            {
                continue;
            }

            if (pending is not null)
            {
                if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                {
                    switch (pending)
                    {
                        case "A": a = value; break;
                        case "B": b = value; break;
                        case "C": c = value; break;
                        case "*MESH_MTLID": materialId = value; break;
                    }
                }

                pending = null;
                continue;
            }

            if (index < 0 && token.EndsWith(":", StringComparison.Ordinal) &&
                int.TryParse(token[..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                index = parsed;
                continue;
            }

            if (token.EndsWith(":", StringComparison.Ordinal))
            {
                pending = token[..^1].ToString();
            }
            else if (token.SequenceEqual("*MESH_MTLID"))
            {
                pending = "*MESH_MTLID";
            }
        }

        if ((uint)index < (uint)faces.Length)
        {
            faces[index] = new AseFace(a, b, c, materialId);
        }
    }

    private static void ReadTexCoordList(AseTokenReader reader, Vector2[] texCoords)
    {
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag != "*MESH_TVERT")
            {
                reader.SkipValue();
                continue;
            }

            var index = reader.ReadInt();
            var value = reader.ReadVector3(); // u, v, w — w is unused
            if ((uint)index < (uint)texCoords.Length)
            {
                // Max's V axis runs bottom-up, glTF's runs top-down.
                texCoords[index] = new Vector2(value.X, 1f - value.Y);
            }
        }
    }

    private static void ReadTexFaceList(AseTokenReader reader, AseTextureFace[] texFaces)
    {
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag != "*MESH_TFACE")
            {
                reader.SkipValue();
                continue;
            }

            var index = reader.ReadInt();
            var a = reader.ReadInt();
            var b = reader.ReadInt();
            var c = reader.ReadInt();
            if ((uint)index < (uint)texFaces.Length)
            {
                texFaces[index] = new AseTextureFace(a, b, c);
            }
        }
    }

    /// <summary>
    ///     Reads the normals block, which lists one face normal followed by that face's three corner
    ///     normals. Only the corner normals are kept, in face-corner order.
    /// </summary>
    private static Vector3[] ReadNormals(AseTokenReader reader, int faceCount)
    {
        var normals = new Vector3[faceCount * 3];
        var written = 0;
        var corner = 0;

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            switch (tag)
            {
                case "*MESH_FACENORMAL":
                    reader.ReadInt();
                    reader.ReadVector3();
                    corner = 0;
                    break;
                case "*MESH_VERTEXNORMAL":
                    reader.ReadInt();
                    var value = reader.ReadVector3();
                    if (corner < 3 && written < normals.Length)
                    {
                        normals[written++] = value;
                        corner++;
                    }

                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        return written == normals.Length ? normals : [];
    }
}
