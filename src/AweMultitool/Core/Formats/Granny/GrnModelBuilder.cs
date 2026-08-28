using System.Numerics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
/// Turns a Granny 1 file into a skinned <see cref="ModelDocument"/>: the skeleton becomes a node tree
/// and a skin, the mesh becomes deformable geometry.
/// </summary>
/// <remarks>
/// The triangle list (<c>0901</c>) interleaves two views of each real face. Real triangle <c>i</c> is
/// six words: <c>6i, 6i+1, 6i+2</c> index the deformable <em>positions</em> (<c>0801</c>), and
/// <c>6i+3, 6i+4, 6i+5</c> index the <em>render vertices</em>. There are more render vertices than
/// positions — a hard edge or UV seam splits one position into several — and normals (<c>0802</c>) are
/// one per render vertex, so a corner takes its position and skin from the even index and its normal
/// from the odd one. Per-corner texture coordinates come from <c>0e06</c>, entry <c>i</c> aligned to
/// real triangle <c>i</c>.
/// </remarks>
public static class GrnModelBuilder
{
    private const int Bone = 0x0506;
    private const int Strings = 0x0200;
    private const int Positions = 0x0801;
    private const int Normals = 0x0802;
    private const int TexCoords = 0x0803;
    private const int Topology = 0x0901;
    private const int Skin = 0x0702;
    private const int UvIndices = 0x0e06;

    private static readonly string[] ImageExtensions = [".bmp", ".tga", ".jpg", ".jpeg", ".png", ".dds"];

    private const int Vec3Stride = 12;
    private const int UvHeader = 4;      // a u32 dimension word before the f32[3] coordinates
    private const int UvStride = 12;
    private const int UvEntryStride = 16; // one 0e06 entry: u32 seq + u32[3] uv indices

    /// <summary>
    /// Builds a skinned document, or returns null when the file carries no mesh.
    /// </summary>
    /// <param name="resolveTexture">
    /// Given the texture name the model records, returns a decoded texture, or null. Left null the
    /// model is untextured — the internal texture is RAD Bink and cannot be decoded here.
    /// </param>
    /// <param name="animate">
    /// When set and the file is self-contained — it carries its own animation tracks, one per bone
    /// alongside the mesh — the model plays that animation. A model whose animations live in separate
    /// sibling files stays at its bind pose: retargeting one skeleton's clip onto another cannot be done
    /// correctly without the bone names this format does not record, so it is not attempted.
    /// </param>
    public static ModelDocument? Build(
        GrannyFile grn,
        string name,
        Func<string, ModelTexture?>? resolveTexture = null,
        bool animate = false)
    {
        ArgumentNullException.ThrowIfNull(grn);
        var body = grn.Body;
        if (body is null)
        {
            return null;
        }

        var bones = body.OfCode(Bone).ToArray();
        var positions = body.FirstOfCode(Positions);
        var topology = body.FirstOfCode(Topology);
        var uvIndices = body.FirstOfCode(UvIndices);
        if (bones.Length == 0 || positions is null || topology is null || uvIndices is null)
        {
            return null;
        }

        var document = new ModelDocument { Name = name };
        var (skin, rootBone, restTrs) = BuildSkeleton(document, bones);
        document.Skins.Add(skin);

        var mesh = BuildMesh(name, positions, body.FirstOfCode(Normals),
            body.FirstOfCode(TexCoords), topology, uvIndices, body.FirstOfCode(Skin), bones.Length);
        if (mesh is null)
        {
            return null;
        }

        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });
        var meshNode = document.Nodes.Count - 1;

        // The skeleton is authored Z-up (3ds Max). Rather than bake the Z-up→Y-up turn into the
        // vertices — which is only right at the bind pose — parent the whole rig under a rotation
        // node, so the correction rides through every animated frame.
        var yup = new ModelNode { Name = "yup", Transform = YUpMatrix, LocalTrs = YUpTrs };
        yup.ChildNodeIndices.Add(rootBone);
        document.Nodes.Add(yup);
        var yupNode = document.Nodes.Count - 1;

        var scene = new ModelScene { Name = name };
        scene.RootNodeIndices.Add(yupNode);
        scene.RootNodeIndices.Add(meshNode);
        document.Scenes.Add(scene);

        var material = new RenderMaterial
        {
            Name = "granny",
            DoubleSided = true,     // the two representations disagree on winding; sidestep it
            Unlit = true,
        };

        if (resolveTexture is not null &&
            TextureName(body) is { } textureName &&
            resolveTexture(textureName) is { } texture)
        {
            document.Textures.Add(texture);
            material.TextureIndex = 0;
            material.AlphaMode = texture.HasTransparency ? ModelAlphaMode.Mask : ModelAlphaMode.Opaque;
        }

        document.Materials.Add(material);

        if (animate)
        {
            AttachSelfAnimation(document, restTrs, grn, name);
        }

        document.RecomputeTriangleCount();
        return document;
    }

    private static readonly Matrix4x4 YUpMatrix = Matrix4x4.CreateRotationX(-MathF.PI / 2);

    private static readonly ModelTrs YUpTrs = new(
        Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Vector3.One);

    private static (ModelSkin Skin, int RootBone, ModelTrs[] Trs) BuildSkeleton(
        ModelDocument document, GrannyRecord[] bones)
    {
        var (local, world, parent, trs) = ReadBones(bones);

        for (var b = 0; b < bones.Length; b++)
        {
            document.Nodes.Add(new ModelNode { Name = $"bone{b}", Transform = local[b], LocalTrs = trs[b] });
        }

        for (var b = 0; b < bones.Length; b++)
        {
            if (parent[b] >= 0 && parent[b] < bones.Length)
            {
                document.Nodes[parent[b]].ChildNodeIndices.Add(b);
            }
        }

        var inverseBind = new Matrix4x4[bones.Length];
        var joints = new int[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            joints[b] = b;
            inverseBind[b] = Matrix4x4.Invert(world[b], out var inverse) ? inverse : Matrix4x4.Identity;
        }

        var rootBone = Array.FindIndex(parent, p => p < 0);
        var skin = new ModelSkin
        {
            Name = "skeleton",
            JointNodeIndices = joints,
            InverseBindMatrices = inverseBind,
            SkeletonRootNodeIndex = rootBone < 0 ? 0 : rootBone,
        };
        return (skin, rootBone < 0 ? 0 : rootBone, trs);
    }

    /// <summary>Reads the bind pose: each bone's local matrix, its world matrix, its parent, and its TRS.</summary>
    private static (Matrix4x4[] Local, Matrix4x4[] World, int[] Parent, ModelTrs[] Trs) ReadBones(GrannyRecord[] bones)
    {
        var local = new Matrix4x4[bones.Length];
        var world = new Matrix4x4[bones.Length];
        var parent = new int[bones.Length];
        var trs = new ModelTrs[bones.Length];

        for (var b = 0; b < bones.Length; b++)
        {
            var span = bones[b].Payload.Span;
            var parentIndex = (int)LittleEndian.U32(span, 0);
            parent[b] = parentIndex == b ? -1 : parentIndex;   // a bone whose parent is itself is a root

            var position = new Vector3(LittleEndian.F32(span, 4), LittleEndian.F32(span, 8), LittleEndian.F32(span, 12));
            var orientation = new Quaternion(
                LittleEndian.F32(span, 16), LittleEndian.F32(span, 20),
                LittleEndian.F32(span, 24), LittleEndian.F32(span, 28));
            var scaleShear = new Matrix4x4(
                LittleEndian.F32(span, 32), LittleEndian.F32(span, 36), LittleEndian.F32(span, 40), 0,
                LittleEndian.F32(span, 44), LittleEndian.F32(span, 48), LittleEndian.F32(span, 52), 0,
                LittleEndian.F32(span, 56), LittleEndian.F32(span, 60), LittleEndian.F32(span, 64), 0,
                0, 0, 0, 1);
            var scale = new Vector3(
                new Vector3(scaleShear.M11, scaleShear.M12, scaleShear.M13).Length(),
                new Vector3(scaleShear.M21, scaleShear.M22, scaleShear.M23).Length(),
                new Vector3(scaleShear.M31, scaleShear.M32, scaleShear.M33).Length());

            // Compose scale-shear, then orientation, then position (row-vector convention).
            local[b] = scaleShear * Matrix4x4.CreateFromQuaternion(orientation) * Matrix4x4.CreateTranslation(position);
            world[b] = parent[b] >= 0 && parent[b] < b ? local[b] * world[parent[b]] : local[b];
            trs[b] = new ModelTrs(position, orientation, scale);
        }

        return (local, world, parent, trs);
    }

    /// <summary>
    /// Plays a self-contained file's own animation: such a file carries one <c>0x1204</c> track per bone
    /// beside the mesh. The tracks are <em>not</em> in bone order, though — track <c>k</c> does not drive
    /// bone <c>k</c>. Each track's first keyframe is its bone's bind orientation, identical to that bone's
    /// <c>0506</c> transform, so every bone is matched to the track whose first orientation is its own
    /// bind. That fingerprint is exact, and being the bind it also means the track's orientations are the
    /// bone's local rotations directly — no retargeting.
    /// </summary>
    private static void AttachSelfAnimation(ModelDocument document, ModelTrs[] rest, GrannyFile grn, string name)
    {
        var clip = GrnAnimation.Decode(grn, name);
        if (clip is null || clip.Tracks.Count != rest.Length)
        {
            return;   // not self-contained — the tracks do not line up one per bone with this skeleton
        }

        var trackOfBone = MatchTracksToBones(rest, clip.Tracks);
        var animation = new ModelSkeletalAnimation { Name = name, Duration = clip.Duration };
        for (var bone = 0; bone < rest.Length; bone++)
        {
            if (trackOfBone[bone] < 0)
            {
                continue;
            }

            var curves = clip.Tracks[trackOfBone[bone]];
            if (curves.Orientations.Count == 0)
            {
                continue;
            }

            // The first keyframe is the bind, so play the track's orientations as-is: at time zero the
            // bone sits at its bind and the mesh is undeformed.
            var rotations = new Quaternion[curves.Orientations.Count];
            for (var k = 0; k < rotations.Length; k++)
            {
                rotations[k] = Quaternion.Normalize(curves.Orientations[k]);
            }

            animation.Tracks.Add(new ModelBoneTrack(
                bone, curves.OrientationTimes, Translations: null, rotations, Scales: null));
        }

        if (animation.Tracks.Count > 0)
        {
            document.SkeletalAnimations.Add(animation);
        }
    }

    /// <summary>
    /// Matches each bone to the track that animates it — the one whose first orientation is the bone's
    /// bind. Cheapest-first, each claimed once; the fingerprint is near-exact so the assignment is the
    /// track-to-bone permutation the file omits.
    /// </summary>
    private static int[] MatchTracksToBones(ModelTrs[] rest, IReadOnlyList<GrnBoneCurves> tracks)
    {
        var pairs = new List<(float Cost, int Bone, int Track)>();
        for (var bone = 0; bone < rest.Length; bone++)
        {
            for (var track = 0; track < tracks.Count; track++)
            {
                if (tracks[track].Orientations.Count > 0)
                {
                    pairs.Add((OrientationDegrees(rest[bone].Rotation, tracks[track].Orientations[0]), bone, track));
                }
            }
        }

        pairs.Sort((a, b) => a.Cost.CompareTo(b.Cost));

        var trackOfBone = new int[rest.Length];
        Array.Fill(trackOfBone, -1);
        var usedTrack = new bool[tracks.Count];
        foreach (var (_, bone, track) in pairs)
        {
            if (trackOfBone[bone] < 0 && !usedTrack[track])
            {
                trackOfBone[bone] = track;
                usedTrack[track] = true;
            }
        }

        return trackOfBone;
    }

    /// <summary>The angle in degrees between two orientations, sign-agnostic (q and -q are one rotation).</summary>
    private static float OrientationDegrees(Quaternion a, Quaternion b)
    {
        var dot = MathF.Min(1f, MathF.Abs((a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W)));
        return MathF.Acos(dot) * 2f * (180f / MathF.PI);
    }

    private static ModelMesh? BuildMesh(
        string name, GrannyRecord positions, GrannyRecord? normals,
        GrannyRecord? texCoords, GrannyRecord topology, GrannyRecord uvIndices, GrannyRecord? skin, int boneCount)
    {
        var pos = positions.Payload.Span;
        ReadOnlySpan<byte> nrm = normals is not null ? normals.Payload.Span : default;
        ReadOnlySpan<byte> uv = texCoords is not null ? texCoords.Payload.Span : default;
        var idx = topology.Payload.Span;
        var e06 = uvIndices.Payload.Span;

        var positionCount = pos.Length / Vec3Stride;
        var normalCount = nrm.Length / Vec3Stride;
        var uvCount = uv.Length >= UvHeader ? (uv.Length - UvHeader) / UvStride : 0;
        var realTriangles = e06.Length >= UvHeader ? (e06.Length - UvHeader) / UvEntryStride : 0;
        if (positionCount == 0 || realTriangles == 0 || idx.Length < realTriangles * 24)
        {
            return null;
        }

        var bindings = ParseSkin(skin, positionCount, boneCount);

        var map = new Dictionary<(int RenderVertex, int Uv), int>();
        var vertices = new List<ModelVertex>();
        var vertexSkins = new List<ModelVertexSkin>();
        var indices = new List<int>();

        for (var i = 0; i < realTriangles; i++)
        {
            var triangle = new int[3];
            var ok = true;
            for (var j = 0; j < 3; j++)
            {
                // Each real-triangle corner names both a deformable position (the even index) and a render
                // vertex (the odd, partner index). Position drives the skin; the render vertex carries the
                // normal, one per render vertex in 0802 — there are more render vertices than positions
                // (hard edges and UV seams split a position into several), so a normal read by position
                // index is the wrong one, which shades the model as a mass of black facets.
                var position = (int)LittleEndian.U32(idx, (i * 24) + (j * 4));
                var renderVertex = (int)LittleEndian.U32(idx, (i * 24) + 12 + (j * 4));
                var texel = (int)LittleEndian.U32(e06, UvHeader + (i * UvEntryStride) + 4 + (j * 4));
                if ((uint)position >= (uint)positionCount)
                {
                    ok = false;
                    break;
                }

                if (!map.TryGetValue((renderVertex, texel), out var vertex))
                {
                    vertex = vertices.Count;
                    map[(renderVertex, texel)] = vertex;
                    vertices.Add(new ModelVertex(
                        Vec3(pos, position * Vec3Stride),
                        renderVertex < normalCount ? Vec3(nrm, renderVertex * Vec3Stride) : Vector3.UnitZ,
                        Vector4.One,
                        texel < uvCount ? Vec2(uv, UvHeader + (texel * UvStride)) : Vector2.Zero));
                    vertexSkins.Add(bindings[position]);
                }

                triangle[j] = vertex;
            }

            if (ok)
            {
                indices.Add(triangle[0]);
                indices.Add(triangle[1]);
                indices.Add(triangle[2]);
            }
        }

        if (indices.Count == 0)
        {
            return null;
        }

        var mesh = new ModelMesh { Name = name };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = name,
            MaterialIndex = 0,
            Vertices = [.. vertices],
            Indices = [.. indices],
            VertexSkin = vertexSkins,
        });
        return mesh;
    }

    /// <summary>
    /// Parses the per-position skin bindings — <c>0702</c> is <c>{count, bones, maxInfluences}</c>
    /// then, per position, an influence count and that many <c>{bone, weight}</c> pairs.
    /// </summary>
    private static ModelVertexSkin[] ParseSkin(GrannyRecord? skin, int positionCount, int boneCount)
    {
        var bindings = new ModelVertexSkin[positionCount];
        Array.Fill(bindings, new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0)));
        if (skin is null || skin.Payload.Length < 12)
        {
            return bindings;
        }

        var span = skin.Payload.Span;
        var offset = 12;
        Span<float> joints = stackalloc float[4];
        Span<float> weights = stackalloc float[4];
        for (var v = 0; v < positionCount; v++)
        {
            if (offset + 4 > span.Length)
            {
                break;
            }

            var influences = (int)LittleEndian.U32(span, offset);
            offset += 4;

            joints.Clear();
            weights.Clear();
            for (var k = 0; k < influences; k++)
            {
                if (offset + 8 > span.Length)
                {
                    break;
                }

                var bone = (int)LittleEndian.U32(span, offset);
                var weight = LittleEndian.F32(span, offset + 4);
                offset += 8;
                if (k < 4)
                {
                    joints[k] = bone < boneCount ? bone : 0;
                    weights[k] = weight;
                }
            }

            bindings[v] = new ModelVertexSkin(
                new Vector4(joints[0], joints[1], joints[2], joints[3]),
                new Vector4(weights[0], weights[1], weights[2], weights[3]));
        }

        return bindings;
    }

    private static Vector3 Vec3(ReadOnlySpan<byte> span, int offset) =>
        new(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4), LittleEndian.F32(span, offset + 8));


    private static Vector2 Vec2(ReadOnlySpan<byte> span, int offset) =>
        new(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4));

    /// <summary>
    /// The first image path in the body's string pool — the source art the model was textured with,
    /// e.g. <c>D:\SpongeBob 2\Characters\SpongeBob\sponge.bmp</c>.
    /// </summary>
    private static string? TextureName(GrannySection body)
    {
        var strings = body.FirstOfCode(Strings);
        if (strings is null || strings.Payload.Length <= 8)
        {
            return null;
        }

        // The pool is {u32 count, u32 byteLength, NUL-separated blob}; the paths follow the header.
        var blob = strings.Payload.Span[8..];
        var start = 0;
        for (var i = 0; i <= blob.Length; i++)
        {
            if (i < blob.Length && blob[i] != 0)
            {
                continue;
            }

            if (i > start)
            {
                var text = Windows1252.GetString(blob[start..i]);
                if (ImageExtensions.Any(ext => text.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                {
                    return text;
                }
            }

            start = i + 1;
        }

        return null;
    }
}
