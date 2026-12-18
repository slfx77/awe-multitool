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

    /// <summary>Parses revision 200 with complete indexed domains, finite values and unchanged authored frame order.</summary>
    /// <param name="text">The complete source text, limited to 64 Mi UTF-16 characters.</param>
    /// <param name="name">The display label used in diagnostics.</param>
    /// <param name="sourceFile">The source basename, independent of physical source ownership.</param>
    /// <param name="cancellationToken">Cancels token scans and source-domain validation.</param>
    /// <returns>The strict source scene, including original UVW and authored face/corner normals.</returns>
    /// <exception cref="InvalidDataException">Syntax, numbers, indexed domains or configured bounds are invalid.</exception>
    /// <exception cref="NotSupportedException">The revision or a sparse/out-of-order material domain is unsupported.</exception>
    /// <exception cref="OperationCanceledException">Parsing was canceled.</exception>
    public static AseScene ParseStrict(string text, string name = "scene", string? sourceFile = null,
        CancellationToken cancellationToken = default) => ParseCore(text, name, sourceFile, null, true, cancellationToken);

    /// <summary>Parses normalized text with the exact optional identity supplied by the file-reading boundary.</summary>
    private static AseScene ParseCore(string text, string name, string? sourceFile, string? sourceIdentity,
        bool strict = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        if (strict && text.Length > 64 * 1024 * 1024)
            throw new InvalidDataException("ASE strict parsing exceeds its source-text budget.");

        if (strict ? !text.AsSpan().TrimStart().StartsWith("*3DSMAX_ASCIIEXPORT", StringComparison.Ordinal) : !IsAse(text))
        {
            throw new InvalidDataException($"'{name}': missing the *3DSMAX_ASCIIEXPORT header.");
        }

        var reader = new AseTokenReader(text, name, strict, cancellationToken);
        var seen = strict ? new HashSet<string>(StringComparer.Ordinal) : null;
        int? revision = null;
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
                case "*3DSMAX_ASCIIEXPORT" when strict:
                    Unique(reader, seen, tag);
                    revision = reader.ReadInt();
                    if (revision != 200) throw new NotSupportedException($"ASE revision {revision} is not supported by strict parsing.");
                    break;
                case "*SCENE":
                    Unique(reader, seen, tag);
                    ReadScene(reader, ref firstFrame, ref lastFrame, ref frameSpeed, ref ticksPerFrame);
                    break;
                case "*MATERIAL_LIST":
                    Unique(reader, seen, tag);
                    materials.AddRange(ReadMaterialList(reader));
                    break;
                case "*GEOMOBJECT":
                    reader.ChargeElements(1);
                    objects.Add(ReadGeometryObject(reader));
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        if (strict)
        {
            reader.Require(revision == 200, "Missing revision 200 header.");
            ValidateObjectMaterials(reader, objects, materials);
        }

        return new AseScene
        {
            Name = name,
            Revision = revision,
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

    /// <summary>Reads declared scene timing with finite integer and strict singleton validation.</summary>
    private static void ReadScene(
        AseTokenReader reader, ref int firstFrame, ref int lastFrame, ref int frameSpeed, ref int ticksPerFrame)
    {
        var seen = reader.IsStrict ? new HashSet<string>(StringComparer.Ordinal) : null;
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag is "*SCENE_FIRSTFRAME" or "*SCENE_LASTFRAME" or "*SCENE_FRAMESPEED" or "*SCENE_TICKSPERFRAME")
                Unique(reader, seen, tag);
            switch (tag)
            {
                case "*SCENE_FIRSTFRAME": firstFrame = reader.ReadInt(); break;
                case "*SCENE_LASTFRAME": lastFrame = reader.ReadInt(); break;
                case "*SCENE_FRAMESPEED": frameSpeed = reader.ReadInt(); break;
                case "*SCENE_TICKSPERFRAME": ticksPerFrame = reader.ReadInt(); break;
                default: reader.SkipValue(); break;
            }
        }
        reader.Require(frameSpeed > 0 && ticksPerFrame > 0 && lastFrame >= firstFrame, "Invalid scene timing domain.");
    }

    /// <summary>Reads declared material slots, requiring dense authored index order in strict mode.</summary>
    private static List<AseMaterial> ReadMaterialList(AseTokenReader reader)
    {
        var materials = new List<AseMaterial>();
        int? count = null;
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag == "*MATERIAL")
            {
                var index = reader.ReadInt();
                RequireDenseSlot(reader, index, materials.Count, count, "material");
                materials.Add(ReadMaterial(reader));
            }
            else if (reader.IsStrict && tag == "*MATERIAL_COUNT")
            {
                reader.Require(count is null, "Repeated material count.");
                count = reader.ReadCount();
            }
            else
            {
                reader.SkipValue();
            }
        }

        reader.Require(count is not null && count == materials.Count, "The material count does not match its complete slot domain.");
        return materials;
    }

    /// <summary>Reads finite source material values and complete dense submaterial slots.</summary>
    private static AseMaterial ReadMaterial(AseTokenReader reader)
    {
        var name = "material";
        var diffuse = Vector3.One;
        var transparency = 0f;
        string? bitmap = null;
        var subMaterials = new List<AseMaterial>();
        int? subCount = null;
        var seen = reader.IsStrict ? new HashSet<string>(StringComparer.Ordinal) : null;

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag is "*MATERIAL_NAME" or "*MATERIAL_DIFFUSE" or "*MATERIAL_TRANSPARENCY" or "*MAP_DIFFUSE" or "*NUMSUBMTLS")
                Unique(reader, seen, tag);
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
                    var index = reader.ReadInt();
                    RequireDenseSlot(reader, index, subMaterials.Count, subCount, "submaterial");
                    subMaterials.Add(ReadMaterial(reader));
                    break;
                case "*NUMSUBMTLS" when reader.IsStrict:
                    subCount = reader.ReadCount();
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        reader.Require(subCount is null ? subMaterials.Count == 0 : subCount == subMaterials.Count,
            "The submaterial count does not match its complete slot domain.");

        return new AseMaterial
        {
            Name = name,
            Diffuse = diffuse,
            Transparency = transparency,
            DiffuseBitmap = bitmap,
            SubMaterials = subMaterials
        };
    }

    /// <summary>Reads the declared bitmap path without interpreting unknown map controls.</summary>
    private static string? ReadMapBitmap(AseTokenReader reader)
    {
        string? bitmap = null;
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag == "*BITMAP")
            {
                reader.Require(bitmap is null, "Repeated bitmap declaration.");
                bitmap = reader.ReadString();
            }
            else
            {
                reader.SkipValue();
            }
        }

        return bitmap;
    }

    /// <summary>Reads one object, retaining strict authored pose order and the legacy stable tick sorting.</summary>
    /// <param name="reader">The token reader positioned before the object's opening brace.</param>
    /// <returns>The object's transform, material reference and complete ordered mesh poses.</returns>
    /// <exception cref="InvalidDataException">Required structure or numeric mesh data is malformed.</exception>
    private static AseGeometryObject ReadGeometryObject(AseTokenReader reader)
    {
        var name = "object";
        var materialRef = -1;
        var transform = Matrix4x4.Identity;
        var frames = new List<AseMeshFrame>();
        var seen = reader.IsStrict ? new HashSet<string>(StringComparer.Ordinal) : null;

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag is "*NODE_NAME" or "*NODE_TM" or "*MATERIAL_REF" or "*MESH_ANIMATION")
                Unique(reader, seen, tag);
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
        if (!reader.IsStrict) frames = frames.OrderBy(static frame => frame.TimeValue).ToList();

        return new AseGeometryObject
        {
            Name = name,
            MaterialRef = materialRef,
            NodeTransform = transform,
            Frames = frames
        };
    }

    /// <summary>Retains every mesh snapshot in its original block order.</summary>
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

    /// <summary>Reads authored affine rows, rejecting incomplete or repeated strict row domains.</summary>
    private static Matrix4x4 ReadNodeTransform(AseTokenReader reader)
    {
        var rows = new Vector3[4];
        var seen = reader.IsStrict ? new HashSet<string>(StringComparer.Ordinal) : null;
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag is "*TM_ROW0" or "*TM_ROW1" or "*TM_ROW2" or "*TM_ROW3") Unique(reader, seen, tag);
            switch (tag)
            {
                case "*TM_ROW0": rows[0] = reader.ReadVector3(); break;
                case "*TM_ROW1": rows[1] = reader.ReadVector3(); break;
                case "*TM_ROW2": rows[2] = reader.ReadVector3(); break;
                case "*TM_ROW3": rows[3] = reader.ReadVector3(); break;
                default: reader.SkipValue(); break;
            }
        }

        reader.Require(seen is null || seen.Count == 4, "The node transform requires four complete source rows.");

        return new Matrix4x4(
            rows[0].X, rows[0].Y, rows[0].Z, 0f,
            rows[1].X, rows[1].Y, rows[1].Z, 0f,
            rows[2].X, rows[2].Y, rows[2].Z, 0f,
            rows[3].X, rows[3].Y, rows[3].Z, 1f);
    }

    /// <summary>Reads one exact mesh snapshot and validates strict count, topology and optional attribute domains.</summary>
    private static AseMeshFrame ReadMesh(AseTokenReader reader)
    {
        reader.ChargeElements(1);
        var timeValue = 0;
        Vector3[] vertices = [];
        AseFace[] faces = [];
        Vector2[] texCoords = [];
        AseTextureFace[] texFaces = [];
        Vector3[] cornerNormals = [];
        Vector3[] sourceTexCoords = [];
        Vector3[] faceNormals = [];
        int[] cornerNormalVertexIndices = [];
        var seen = reader.IsStrict ? new HashSet<string>(StringComparer.Ordinal) : null;

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag is "*TIMEVALUE" or "*MESH_NUMVERTEX" or "*MESH_NUMFACES" or "*MESH_NUMTVERTEX" or
                "*MESH_NUMTVFACES" or "*MESH_VERTEX_LIST" or "*MESH_FACE_LIST" or "*MESH_TVERTLIST" or
                "*MESH_TFACELIST" or "*MESH_NORMALS") Unique(reader, seen, tag);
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
                    if (reader.IsStrict) sourceTexCoords = new Vector3[texCoords.Length];
                    break;
                case "*MESH_NUMTVFACES":
                    texFaces = new AseTextureFace[reader.ReadCount()];
                    break;
                case "*MESH_VERTEX_LIST":
                    RequireDeclaration(reader, seen, "*MESH_NUMVERTEX");
                    ReadVertexList(reader, vertices);
                    break;
                case "*MESH_FACE_LIST":
                    RequireDeclaration(reader, seen, "*MESH_NUMFACES");
                    ReadFaceList(reader, faces);
                    break;
                case "*MESH_TVERTLIST":
                    RequireDeclaration(reader, seen, "*MESH_NUMTVERTEX");
                    ReadTexCoordList(reader, texCoords, sourceTexCoords);
                    break;
                case "*MESH_TFACELIST":
                    RequireDeclaration(reader, seen, "*MESH_NUMTVFACES");
                    ReadTexFaceList(reader, texFaces);
                    break;
                case "*MESH_NORMALS":
                    RequireDeclaration(reader, seen, "*MESH_FACE_LIST");
                    (cornerNormals, faceNormals, cornerNormalVertexIndices) = ReadNormals(reader, faces, vertices.Length);
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        if (reader.IsStrict)
        {
            RequireDeclaration(reader, seen, "*TIMEVALUE");
            RequireDeclaration(reader, seen, "*MESH_NUMVERTEX");
            RequireDeclaration(reader, seen, "*MESH_NUMFACES");
            if (vertices.Length > 0) RequireDeclaration(reader, seen, "*MESH_VERTEX_LIST");
            if (faces.Length > 0) RequireDeclaration(reader, seen, "*MESH_FACE_LIST");
            if (texCoords.Length > 0)
            {
                RequireDeclaration(reader, seen, "*MESH_TVERTLIST");
                RequireDeclaration(reader, seen, "*MESH_NUMTVFACES");
                if (faces.Length > 0) RequireDeclaration(reader, seen, "*MESH_TFACELIST");
                reader.Require(texFaces.Length == faces.Length, "Texture faces must cover the complete mesh face domain.");
            }
            else reader.Require(texFaces.Length == 0, "Texture faces have no source coordinate domain.");
            for (var index = 0; index < faces.Length; index++)
            {
                reader.CheckCancellation();
                var face = faces[index];
                RequireIndex(reader, face.A, vertices.Length, "face vertex");
                RequireIndex(reader, face.B, vertices.Length, "face vertex");
                RequireIndex(reader, face.C, vertices.Length, "face vertex");
                reader.Require(face.MaterialId >= 0, "A face material index is negative.");
            }
            foreach (var face in texFaces)
            {
                reader.CheckCancellation();
                RequireIndex(reader, face.A, texCoords.Length, "texture vertex");
                RequireIndex(reader, face.B, texCoords.Length, "texture vertex");
                RequireIndex(reader, face.C, texCoords.Length, "texture vertex");
            }
        }

        return new AseMeshFrame
        {
            TimeValue = timeValue,
            Vertices = vertices,
            Faces = faces,
            TexCoords = texCoords,
            SourceTexCoords = sourceTexCoords,
            TexFaces = texFaces,
            CornerNormals = cornerNormals,
            FaceNormals = faceNormals,
            CornerNormalVertexIndices = cornerNormalVertexIndices
        };
    }

    /// <summary>Reads all declared source vertices without welding, duplicate replacement or out-of-range omission in strict mode.</summary>
    private static void ReadVertexList(AseTokenReader reader, Vector3[] vertices)
    {
        var seen = reader.IsStrict ? new bool[vertices.Length] : null;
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
            ClaimIndex(reader, index, vertices.Length, seen, "vertex");
            if ((uint)index < (uint)vertices.Length)
            {
                vertices[index] = value;
            }
        }
        RequireComplete(reader, seen, "vertex");
    }

    /// <summary>Reads labelled triangular source faces and verifies strict index coverage.</summary>
    private static void ReadFaceList(AseTokenReader reader, AseFace[] faces)
    {
        var seen = reader.IsStrict ? new bool[faces.Length] : null;
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag != "*MESH_FACE")
            {
                reader.SkipValue();
                continue;
            }

            ParseFaceRecord(reader.ReadRestOfLine(), faces, reader, seen);
        }
        RequireComplete(reader, seen, "face");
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
    private static void ParseFaceRecord(ReadOnlySpan<char> line, AseFace[] faces, AseTokenReader reader, bool[]? seen)
    {
        var index = -1;
        var a = 0;
        var b = 0;
        var c = 0;
        var materialId = 0;
        string? pending = null;
        var assigned = reader.IsStrict ? new HashSet<string>(StringComparer.Ordinal) : null;
        var haveIndex = false;

        foreach (var range in line.SplitAny(reader.IsStrict ? " \t\r" : " "))
        {
            reader.CheckCancellation();
            var token = line[range].Trim();
            if (token.IsEmpty)
            {
                continue;
            }

            if (pending is not null)
            {
                if (reader.IsStrict && pending == "*MESH_SMOOTHING" && token.StartsWith("*", StringComparison.Ordinal))
                    pending = null;
                else if (reader.IsStrict && pending == "*MESH_SMOOTHING")
                {
                    // jimpickup.ASE and waterhydrant.ASE end a list with one separator ("32,"). The list is validated, never kept.
                    var groups = token.EndsWith(",", StringComparison.Ordinal) ? token[..^1] : token;
                    reader.Require(!groups.IsEmpty, "Invalid smoothing group integer.");
                    foreach (var group in groups.Split(','))
                        reader.Require(int.TryParse(groups[group], NumberStyles.Integer, CultureInfo.InvariantCulture, out var smoothing) && smoothing >= 0,
                            "Invalid smoothing group integer.");
                    pending = null;
                    continue;
                }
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
                    if (reader.IsStrict && pending is ("AB" or "BC" or "CA"))
                        reader.Require(value is 0 or 1, "An edge-visibility flag must be zero or one.");
                }
                else reader.Require(false, "Invalid or missing labelled face integer.");

                pending = null;
                continue;
            }

            if ((reader.IsStrict ? !haveIndex : index < 0) && token.EndsWith(":", StringComparison.Ordinal) &&
                int.TryParse(token[..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                index = parsed;
                haveIndex = true;
                continue;
            }

            if (token.EndsWith(":", StringComparison.Ordinal))
            {
                pending = token[..^1].ToString();
                if (reader.IsStrict)
                {
                    reader.Require(pending is "A" or "B" or "C" or "AB" or "BC" or "CA", "Unknown or repeated face index label.");
                    Unique(reader, assigned, pending);
                }
            }
            else if (token.SequenceEqual("*MESH_MTLID"))
            {
                pending = "*MESH_MTLID";
                Unique(reader, assigned, pending);
            }
            else if (reader.IsStrict && token.SequenceEqual("*MESH_SMOOTHING"))
            {
                pending = "*MESH_SMOOTHING";
                Unique(reader, assigned, pending);
            }
            else reader.Require(false, "Unexpected face-record token.");
        }

        reader.Require(haveIndex && (pending is null or "*MESH_SMOOTHING") &&
            (assigned is null || assigned.Contains("A") && assigned.Contains("B") && assigned.Contains("C")),
            "A face requires its index and complete A, B and C integer fields.");
        ClaimIndex(reader, index, faces.Length, seen, "face");
        if ((uint)index < (uint)faces.Length)
        {
            faces[index] = new AseFace(a, b, c, materialId);
        }
    }

    /// <summary>Retains authored UVW alongside the existing portable flipped UV coordinates.</summary>
    private static void ReadTexCoordList(AseTokenReader reader, Vector2[] texCoords, Vector3[] sourceTexCoords)
    {
        var seen = reader.IsStrict ? new bool[texCoords.Length] : null;
        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            if (tag != "*MESH_TVERT")
            {
                reader.SkipValue();
                continue;
            }

            var index = reader.ReadInt();
            var value = reader.ReadVector3();
            ClaimIndex(reader, index, texCoords.Length, seen, "texture vertex");
            if ((uint)index < (uint)texCoords.Length)
            {
                // Max's V axis runs bottom-up, glTF's runs top-down.
                texCoords[index] = new Vector2(value.X, 1f - value.Y);
                if (reader.IsStrict) sourceTexCoords[index] = value;
            }
        }
        RequireComplete(reader, seen, "texture vertex");
    }

    /// <summary>Reads complete per-face texture indices without silently dropping invalid declarations in strict mode.</summary>
    private static void ReadTexFaceList(AseTokenReader reader, AseTextureFace[] texFaces)
    {
        var seen = reader.IsStrict ? new bool[texFaces.Length] : null;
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
            ClaimIndex(reader, index, texFaces.Length, seen, "texture face");
            if ((uint)index < (uint)texFaces.Length)
            {
                texFaces[index] = new AseTextureFace(a, b, c);
            }
        }
        RequireComplete(reader, seen, "texture face");
    }

    /// <summary>
    ///     Reads the normals block, which lists one face normal followed by that face's three corner
    ///     normals. Strict parsing retains face normals and vertex identities in each face's authored corner order.
    /// </summary>
    private static (Vector3[] Corners, Vector3[] Faces, int[] VertexIndices) ReadNormals(
        AseTokenReader reader, AseFace[] faces, int vertexCount)
    {
        var faceCount = faces.Length;
        reader.ChargeElements(checked(faceCount * 4));
        var normals = new Vector3[faceCount * 3];
        var faceNormals = reader.IsStrict ? new Vector3[faceCount] : [];
        var indices = reader.IsStrict ? new int[normals.Length] : [];
        var seen = reader.IsStrict ? new bool[faceCount] : null;
        var written = 0;
        var corner = 0;
        var faceIndex = -1;
        var matchedCorners = 0;

        reader.ExpectBlockOpen();
        while (reader.TryReadTagInBlock(out var tag))
        {
            switch (tag)
            {
                case "*MESH_FACENORMAL":
                    var nextFace = reader.ReadInt();
                    var faceNormal = reader.ReadVector3();
                    reader.Require(faceIndex < 0 || corner == 3, "An authored face normal is missing corner normals.");
                    ClaimIndex(reader, nextFace, faceCount, seen, "face normal");
                    if (reader.IsStrict) faceNormals[nextFace] = faceNormal;
                    faceIndex = nextFace;
                    corner = 0;
                    matchedCorners = 0;
                    break;
                case "*MESH_VERTEXNORMAL":
                    var vertexIndex = reader.ReadInt();
                    var value = reader.ReadVector3();
                    if (reader.IsStrict)
                    {
                        reader.Require(faceIndex >= 0 && corner < 3, "A corner normal lacks a face or exceeds its three-corner domain.");
                        RequireIndex(reader, vertexIndex, vertexCount, "normal vertex");
                        var face = faces[faceIndex];
                        var found = -1;
                        for (var slot = 0; slot < 3; slot++)
                        {
                            var point = slot switch
                            {
                                0 => face.A,
                                1 => face.B,
                                _ => face.C
                            };
                            if ((matchedCorners & (1 << slot)) == 0 && point == vertexIndex) { found = slot; break; }
                        }
                        reader.Require(found >= 0, "Corner normal vertex identities must cover their face's vertices exactly.");
                        matchedCorners |= 1 << found;
                        var target = faceIndex * 3 + corner;
                        normals[target] = value;
                        indices[target] = vertexIndex;
                        written++;
                        corner++;
                        break;
                    }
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

        RequireComplete(reader, seen, "face normal");
        reader.Require(written == normals.Length && (faceCount == 0 || corner == 3),
            "The authored normal block does not cover every face and corner.");
        return (written == normals.Length ? normals : [], faceNormals, indices);
    }

    /// <summary>Rejects repeated strict singleton tags while leaving legacy last-value behavior intact.</summary>
    private static void Unique(AseTokenReader reader, HashSet<string>? seen, string tag)
    {
        if (seen is not null && !seen.Add(tag)) throw reader.Error("Repeated declaration " + tag);
    }

    /// <summary>Requires strict counts and prerequisite source lists before a dependent indexed block.</summary>
    private static void RequireDeclaration(AseTokenReader reader, HashSet<string>? seen, string tag) =>
        reader.Require(seen is null || seen.Contains(tag), "Missing prerequisite declaration " + tag);

    /// <summary>Checks one strict index against its original source domain.</summary>
    private static void RequireIndex(AseTokenReader reader, int index, int count, string domain) =>
        reader.Require((uint)index < (uint)count, "Out-of-range " + domain + " index " + index.ToString(CultureInfo.InvariantCulture));

    /// <summary>Claims a strict array slot once, before any assignment can hide a duplicate or out-of-range entry.</summary>
    private static void ClaimIndex(AseTokenReader reader, int index, int count, bool[]? seen, string domain)
    {
        if (seen is null) return;
        RequireIndex(reader, index, count, domain);
        reader.Require(!seen[index], "Duplicate " + domain + " index " + index.ToString(CultureInfo.InvariantCulture));
        seen[index] = true;
    }

    /// <summary>Checks all declared strict array slots, including otherwise unused source vertices.</summary>
    private static void RequireComplete(AseTokenReader reader, bool[]? seen, string domain)
    {
        if (seen is null) return;
        for (var index = 0; index < seen.Length; index++)
        {
            if ((index & 1023) == 0) reader.CheckCancellation();
            if (!seen[index]) throw reader.Error("Missing " + domain + " index " + index.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Admits dense source material order and rejects sparse or reordered slots without relabeling them.</summary>
    private static void RequireDenseSlot(AseTokenReader reader, int index, int next, int? declaredCount, string domain)
    {
        if (!reader.IsStrict) return;
        reader.Require(declaredCount is not null, "Missing declared " + domain + " count.");
        RequireIndex(reader, index, declaredCount!.Value, domain);
        reader.Require(index >= next, "Duplicate or repeated " + domain + " index.");
        if (index != next) throw new NotSupportedException("Strict ASE parsing requires dense authored " + domain + " index order.");
    }

    /// <summary>Validates retained object material references and every selected submaterial domain after all source declarations.</summary>
    /// <remarks>A face id selects a slot only in a multi-material. A plain material is worn by every face whatever its id, as
    /// <see cref="AseMaterial.Resolve" /> and the conversion builder read it, and the face keeps its id. 205 of the 549 ASE
    /// files of the two Jimmy Neutron PC games give a plain material face ids above 0 (bennystop.ASE: 0 to 5).</remarks>
    private static void ValidateObjectMaterials(AseTokenReader reader, List<AseGeometryObject> objects, List<AseMaterial> materials)
    {
        foreach (var item in objects)
        {
            reader.CheckCancellation();
            reader.Require(item.MaterialRef >= -1, "An object material reference is below the unbound sentinel.");
            if (item.MaterialRef < 0) continue;
            RequireIndex(reader, item.MaterialRef, materials.Count, "object material");
            var material = materials[item.MaterialRef];
            if (material.SubMaterials.Count == 0) continue;
            foreach (var frame in item.Frames)
            {
                foreach (var face in frame.Faces)
                {
                    reader.CheckCancellation();
                    RequireIndex(reader, face.MaterialId, material.SubMaterials.Count, "face submaterial");
                }
            }
        }
    }
}
