using System.Globalization;
using System.Numerics;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>One triangle: corner vertex indices and the sub-material it uses.</summary>
public readonly record struct AseFace(int A, int B, int C, int MaterialId);

/// <summary>Texture-coordinate indices for one triangle's corners.</summary>
public readonly record struct AseTextureFace(int A, int B, int C);

/// <summary>
/// One mesh snapshot. A geometry object with several of these is animated: the frames share a
/// topology and differ only in vertex positions.
/// </summary>
public sealed class AseMeshFrame
{
    /// <summary>Max tick count. There are 4,800 ticks to the second in every file in this game.</summary>
    public int TimeValue { get; init; }

    public required Vector3[] Vertices { get; init; }

    public required AseFace[] Faces { get; init; }

    /// <summary>Texture coordinates, empty when the object is untextured.</summary>
    public required Vector2[] TexCoords { get; init; }

    /// <summary>Per-face texture-coordinate indices, empty when the object is untextured.</summary>
    public required AseTextureFace[] TexFaces { get; init; }

    /// <summary>
    /// Per-corner normals, three to a face, in face order. Empty when the mesh carries none.
    /// </summary>
    public required Vector3[] CornerNormals { get; init; }
}

/// <summary>A node in the scene: a named object with a transform and one frame per keyframe.</summary>
public sealed class AseGeometryObject
{
    public required string Name { get; init; }

    /// <summary>Index into <see cref="AseScene.Materials"/>, or -1.</summary>
    public int MaterialRef { get; init; } = -1;

    /// <summary>
    /// The node transform, for reference only.
    /// </summary>
    /// <remarks>
    /// 3ds Max writes <c>*MESH_VERTEX</c> in world coordinates, so applying this would place the
    /// object twice.
    /// </remarks>
    public Matrix4x4 NodeTransform { get; init; } = Matrix4x4.Identity;

    public required IReadOnlyList<AseMeshFrame> Frames { get; init; }

    public bool IsAnimated => Frames.Count > 1;
}

/// <summary>A material, possibly a multi-material with sub-materials selected per face.</summary>
public sealed class AseMaterial
{
    public required string Name { get; init; }

    public Vector3 Diffuse { get; init; } = Vector3.One;

    /// <summary>0 is opaque, 1 fully transparent — Max's convention, the inverse of glTF alpha.</summary>
    public float Transparency { get; init; }

    /// <summary>The artist's absolute path to the diffuse bitmap, or <see langword="null"/>.</summary>
    public string? DiffuseBitmap { get; init; }

    public IReadOnlyList<AseMaterial> SubMaterials { get; init; } = [];

    /// <summary>Picks the sub-material a face's <c>MTLID</c> selects, falling back to this one.</summary>
    public AseMaterial Resolve(int materialId) =>
        SubMaterials.Count == 0 || (uint)materialId >= (uint)SubMaterials.Count
            ? this
            : SubMaterials[materialId];
}

/// <summary>A parsed <c>.ASE</c> file.</summary>
public sealed class AseScene
{
    public required string Name { get; init; }

    /// <summary>
    /// The file this was read from, which is the key the engine's class table is indexed by.
    /// </summary>
    public string? SourceFile { get; init; }

    public required IReadOnlyList<AseMaterial> Materials { get; init; }

    public required IReadOnlyList<AseGeometryObject> Objects { get; init; }

    public int FirstFrame { get; init; }

    public int LastFrame { get; init; }

    /// <summary>Frames per second the scene was authored at.</summary>
    public int FrameSpeed { get; init; } = 30;

    /// <summary>Ticks per frame. Always <c>4800 / FrameSpeed</c> in this game's exports.</summary>
    public int TicksPerFrame { get; init; } = 160;
}

/// <summary>
/// Reader for 3ds Max ASCII scene exports (<c>.ASE</c>), which is how this game ships its 254
/// character and prop meshes.
/// </summary>
/// <remarks>
/// <para>
/// The grammar is uniform: a line is <c>*TAG</c> followed by values, and a value may be a brace
/// block. Rather than special-casing each tag's arity, the reader tokenises the whole file and lets
/// each handler pull the fields it knows about, which keeps unknown tags harmless.
/// </para>
/// <para>
/// Numbers are parsed with the invariant culture. The files were written by an English-locale Max,
/// and a comma-decimal locale would otherwise silently read <c>0.5</c> as <c>5</c>.
/// </para>
/// </remarks>
public static class AseParser
{
    /// <summary>Max's fixed tick rate. Every scene in this game satisfies frameSpeed × ticks = 4800.</summary>
    public const int TicksPerSecond = 4800;

    public static bool IsAse(string text) =>
        text.StartsWith("*3DSMAX_ASCIIEXPORT", StringComparison.Ordinal);

    /// <summary>Reads a scene from disc, remembering the file name the class table keys on.</summary>
    public static AseScene ParseFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Parse(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path), Path.GetFileName(path));
    }

    public static AseScene Parse(string text, string name = "scene", string? sourceFile = null)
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
            Materials = materials,
            Objects = objects,
            FirstFrame = firstFrame,
            LastFrame = lastFrame,
            FrameSpeed = frameSpeed,
            TicksPerFrame = ticksPerFrame,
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
            SubMaterials = subMaterials,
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

        // Frames arrive in file order, which is already ascending time in every shipped file, but
        // sorting makes the animation independent of that.
        frames.Sort(static (a, b) => a.TimeValue.CompareTo(b.TimeValue));

        return new AseGeometryObject
        {
            Name = name,
            MaterialRef = materialRef,
            NodeTransform = transform,
            Frames = frames,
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
            CornerNormals = cornerNormals,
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
    /// Parses one <c>*MESH_FACE</c> record, which is a single line of labelled fields:
    /// <c>0: A: 1 B: 2 C: 3 AB: 1 BC: 1 CA: 1 *MESH_SMOOTHING 1 *MESH_MTLID 0</c>.
    /// </summary>
    /// <remarks>
    /// Read by label rather than by position: the edge-visibility flags, the smoothing group and the
    /// material id are all optional, and <c>*MESH_SMOOTHING</c> may carry a comma-separated list or
    /// nothing at all.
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
                        default: break;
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
    /// Reads the normals block, which lists one face normal followed by that face's three corner
    /// normals. Only the corner normals are kept, in face-corner order.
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

/// <summary>
/// Whitespace-delimited tokeniser over ASE text, with brace nesting tracked so a handler can stop at
/// the end of its own block and unknown constructs can be skipped whole.
/// </summary>
internal sealed class AseTokenReader(string text, string name)
{
    private int _position;
    private int _depth;

    /// <summary>Reads the next tag at the top level.</summary>
    public bool TryReadTag(out string tag)
    {
        while (TryReadToken(out var token))
        {
            if (token.StartsWith('*'))
            {
                tag = token;
                return true;
            }
        }

        tag = "";
        return false;
    }

    /// <summary>
    /// Reads the next tag inside the block that is currently open, returning false at its closing
    /// brace. Call after <see cref="ExpectBlockOpen"/>.
    /// </summary>
    public bool TryReadTagInBlock(out string tag)
    {
        var target = _depth;
        while (TryReadToken(out var token))
        {
            if (token == "}")
            {
                _depth--;
                if (_depth < target)
                {
                    tag = "";
                    return false;
                }

                continue;
            }

            if (token == "{")
            {
                _depth++;
                continue;
            }

            if (token.StartsWith('*') && _depth == target)
            {
                tag = token;
                return true;
            }
        }

        tag = "";
        return false;
    }

    /// <summary>Consumes the opening brace of a block, skipping any values that precede it.</summary>
    public void ExpectBlockOpen()
    {
        while (TryReadToken(out var token))
        {
            if (token == "{")
            {
                _depth++;
                return;
            }
        }

        throw new InvalidDataException($"'{name}': expected '{{' at offset {_position}.");
    }

    /// <summary>
    /// Skips a tag's value: a whole brace block if one follows, otherwise the rest of the line.
    /// </summary>
    public void SkipValue()
    {
        var lineEnd = text.IndexOf('\n', _position);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }

        var save = _position;
        if (TryReadToken(out var token) && token == "{" && _position <= lineEnd + 1)
        {
            var target = _depth;
            _depth++;
            while (_depth > target && TryReadToken(out var inner))
            {
                if (inner == "{")
                {
                    _depth++;
                }
                else if (inner == "}")
                {
                    _depth--;
                }
            }

            return;
        }

        // Not a block: rewind and drop the remainder of the line.
        _position = Math.Max(save, Math.Min(lineEnd, text.Length));
    }

    public int ReadInt() =>
        TryReadToken(out var token) && int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    /// <summary>Reads a count, rejecting values that cannot describe a real mesh.</summary>
    public int ReadCount()
    {
        var value = ReadInt();
        if (value < 0 || value > 4_000_000)
        {
            throw new InvalidDataException($"'{name}': implausible element count {value} at offset {_position}.");
        }

        return value;
    }

    public float ReadFloat() =>
        TryReadToken(out var token) && float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0f;

    public Vector3 ReadVector3() => new(ReadFloat(), ReadFloat(), ReadFloat());

    /// <summary>Reads a quoted string, or a bare token when the value is unquoted.</summary>
    public string ReadString()
    {
        SkipWhitespace();
        if (_position >= text.Length)
        {
            return "";
        }

        if (text[_position] != '"')
        {
            return TryReadToken(out var token) ? token : "";
        }

        var start = ++_position;
        var end = text.IndexOf('"', start);
        if (end < 0)
        {
            _position = text.Length;
            return text[start..];
        }

        _position = end + 1;
        return text[start..end];
    }

    /// <summary>Consumes and returns the remainder of the current line.</summary>
    public ReadOnlySpan<char> ReadRestOfLine()
    {
        var end = text.IndexOf('\n', _position);
        if (end < 0)
        {
            end = text.Length;
        }

        var line = text.AsSpan(_position, end - _position);
        _position = end;
        return line;
    }

    private bool TryReadToken(out string token)
    {
        SkipWhitespace();
        if (_position >= text.Length)
        {
            token = "";
            return false;
        }

        var c = text[_position];
        if (c is '{' or '}')
        {
            _position++;
            token = c.ToString();
            return true;
        }

        var start = _position;
        while (_position < text.Length && !char.IsWhiteSpace(text[_position]) &&
               text[_position] != '{' && text[_position] != '}')
        {
            _position++;
        }

        token = text[start.._position];
        return token.Length > 0;
    }

    private void SkipWhitespace()
    {
        while (_position < text.Length && char.IsWhiteSpace(text[_position]))
        {
            _position++;
        }
    }

}
