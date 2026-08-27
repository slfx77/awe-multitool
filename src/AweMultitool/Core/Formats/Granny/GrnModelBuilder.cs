using System.Numerics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
/// Turns a Granny 1 file into a skinned <see cref="ModelDocument"/>: the skeleton becomes a node tree
/// and a skin, the mesh becomes deformable geometry.
/// </summary>
/// <remarks>
/// The geometry needs no vertex-deduplication map, which was the format's one puzzle. The render
/// vertices are the positions one-to-one, and the triangle list (<c>0901</c>) interleaves the real
/// faces with a secondary split representation: real triangle <c>i</c> is words <c>6i, 6i+1, 6i+2</c>,
/// and those three values already index the positions. Per-corner texture coordinates come from
/// <c>0e06</c>, whose entry <c>i</c> is aligned to real triangle <c>i</c>; normals are per position.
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
    public static ModelDocument? Build(
        GrannyFile grn,
        string name,
        Func<string, ModelTexture?>? resolveTexture = null,
        IReadOnlyList<(string Name, GrannyFile File)>? animations = null)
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
        var (skin, world, rootBone, restTrs) = BuildSkeleton(document, bones);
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

        if (animations is not null)
        {
            foreach (var (clipName, animFile) in animations)
            {
                AttachAnimation(document, world, restTrs, animFile, clipName);
            }
        }

        document.RecomputeTriangleCount();
        return document;
    }

    private static readonly Matrix4x4 YUpMatrix = Matrix4x4.CreateRotationX(-MathF.PI / 2);

    private static readonly ModelTrs YUpTrs = new(
        Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Vector3.One);

    private static (ModelSkin Skin, Matrix4x4[] World, int RootBone, ModelTrs[] Trs) BuildSkeleton(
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
        return (skin, world, rootBone < 0 ? 0 : rootBone, trs);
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
    /// Retargets a clip onto the model's skeleton and adds it as an animation. The clip drives its own
    /// skeleton one bone per track, so the model's bones are matched to the clip's by nearest bind-pose
    /// world position — which works because a model and its animations are the same character.
    /// </summary>
    private static void AttachAnimation(
        ModelDocument document, Matrix4x4[] modelWorld, ModelTrs[] modelRest, GrannyFile animFile, string clipName)
    {
        var clip = GrnAnimation.Decode(animFile, clipName);
        var animBody = animFile.Body;
        if (clip is null || animBody is null)
        {
            return;
        }

        var animBones = animBody.OfCode(Bone).ToArray();
        if (animBones.Length != clip.Tracks.Count)
        {
            return;   // track and bone must line up one to one
        }

        var (_, animWorld, _, _) = ReadBones(animBones);
        var map = Retarget(modelWorld, animWorld);
        if (map.Count(track => track >= 0) < (modelWorld.Length + 2) / 3)
        {
            return;   // too few bones matched — this clip is for a different character
        }

        // Rotation only, and as a delta from the clip's own bind pose: model rotation at time t is the
        // model's bind rotation composed with the change the clip makes from its bind. So at t=0 the
        // model sits at its own upright bind, and only the motion — not the clip skeleton's slightly
        // different rest pose — transfers. Translation and scale stay at the model's bind.
        var animation = new ModelSkeletalAnimation { Name = clipName, Duration = clip.Duration };
        for (var bone = 0; bone < modelWorld.Length; bone++)
        {
            var track = map[bone];
            if (track < 0)
            {
                continue;
            }

            var curves = clip.Tracks[track];
            if (curves.Orientations.Count == 0)
            {
                continue;
            }

            var modelBind = modelRest[bone].Rotation;
            var fromAnimBind = Quaternion.Inverse(curves.Orientations[0]);
            var rotations = new Quaternion[curves.Orientations.Count];
            for (var k = 0; k < rotations.Length; k++)
            {
                rotations[k] = Quaternion.Normalize(modelBind * fromAnimBind * curves.Orientations[k]);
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
    /// Matches each model bone to the clip bone whose bind-pose world position is nearest, within a
    /// generous tolerance — a model and its own clips are the same character, so a match short of the
    /// tolerance still belongs; only wrong-character clips fall away.
    /// </summary>
    private static int[] Retarget(Matrix4x4[] modelWorld, Matrix4x4[] animWorld)
    {
        var origins = modelWorld.Select(world => world.Translation).ToArray();
        var min = origins.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = origins.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        var threshold = (max - min).Length() * 0.15f;
        var thresholdSquared = threshold * threshold;

        var map = new int[modelWorld.Length];
        for (var i = 0; i < modelWorld.Length; i++)
        {
            map[i] = -1;
            var best = thresholdSquared;
            for (var j = 0; j < animWorld.Length; j++)
            {
                var distance = Vector3.DistanceSquared(modelWorld[i].Translation, animWorld[j].Translation);
                if (distance < best)
                {
                    best = distance;
                    map[i] = j;
                }
            }
        }

        return map;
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

        var map = new Dictionary<(int Position, int Uv), int>();
        var vertices = new List<ModelVertex>();
        var vertexSkins = new List<ModelVertexSkin>();
        var indices = new List<int>();

        for (var i = 0; i < realTriangles; i++)
        {
            var triangle = new int[3];
            var ok = true;
            for (var j = 0; j < 3; j++)
            {
                var position = (int)LittleEndian.U32(idx, (i * 24) + (j * 4));
                var texel = (int)LittleEndian.U32(e06, UvHeader + (i * UvEntryStride) + 4 + (j * 4));
                if ((uint)position >= (uint)positionCount)
                {
                    ok = false;
                    break;
                }

                if (!map.TryGetValue((position, texel), out var vertex))
                {
                    vertex = vertices.Count;
                    map[(position, texel)] = vertex;
                    vertices.Add(new ModelVertex(
                        Vec3(pos, position * Vec3Stride),
                        position < normalCount ? Vec3(nrm, position * Vec3Stride) : Vector3.UnitZ,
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
