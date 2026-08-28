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
        var (skin, rootBone, restTrs, restParent) = BuildSkeleton(document, bones);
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
                AttachAnimation(document, restParent, restTrs, animFile, clipName);
            }
        }

        document.RecomputeTriangleCount();
        return document;
    }

    private static readonly Matrix4x4 YUpMatrix = Matrix4x4.CreateRotationX(-MathF.PI / 2);

    private static readonly ModelTrs YUpTrs = new(
        Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Vector3.One);

    private static (ModelSkin Skin, int RootBone, ModelTrs[] Trs, int[] Parent) BuildSkeleton(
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
        return (skin, rootBone < 0 ? 0 : rootBone, trs, parent);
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
    /// skeleton one bone per track, but that skeleton is a different export — a different bone count and
    /// order, with 3ds Max <c>Dummy</c>/<c>Footsteps</c> helper bones the model lacks — so bones are
    /// matched by <see cref="MatchSkeletons"/>, the largest common subtree the two rigs share. Bones
    /// with no match keep their bind pose, exactly as Granny's own name-based binding drops them.
    /// </summary>
    private static void AttachAnimation(
        ModelDocument document, int[] modelParent, ModelTrs[] modelRest, GrannyFile animFile, string clipName)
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

        var (_, _, animParent, animTrs) = ReadBones(animBones);
        var map = MatchSkeletons(modelRest, modelParent, animTrs, animParent);
        if (map.Count(track => track >= 0) < (modelRest.Length + 3) / 4)
        {
            return;   // too little of the rig matched — this clip is for a different character
        }

        // Rotation only, and as a delta from the clip's own bind pose: model rotation at time t is the
        // model's bind rotation composed with the change the clip makes from its bind. So at t=0 the
        // model sits at its own upright bind, and only the motion — not the clip skeleton's slightly
        // different rest pose — transfers. Translation and scale stay at the model's bind.
        var animation = new ModelSkeletalAnimation { Name = clipName, Duration = clip.Duration };
        for (var bone = 0; bone < modelRest.Length; bone++)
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

    // A bone's local offset from its parent is fixed by the rig and does not change with pose, so two
    // exports of one character agree on it to the float; two bones are the same anatomical bone when
    // their offsets and their whole parent chain agree. This tolerance (in the model's own units) is
    // wide enough to absorb export round-off yet far tighter than the gap between adjacent joints.
    private const float MatchTolerance = 0.5f;

    /// <summary>
    /// Maps each model bone to the clip bone that is the same joint, or <c>-1</c>. The two skeletons are
    /// different exports of one character — different bone counts and order, with helper bones one has
    /// and the other does not — so the correspondence is the largest subtree they share: rooted at the
    /// one joint pair whose offsets agree, matched child-for-child down the tree by local offset, and
    /// seeing through an unmatched helper bone to the real joint beyond it.
    /// </summary>
    private static int[] MatchSkeletons(ModelTrs[] model, int[] modelParent, ModelTrs[] anim, int[] animParent)
    {
        var modelChildren = BuildChildren(modelParent);
        var animChildren = BuildChildren(animParent);

        var best = new int[model.Length];
        Array.Fill(best, -1);
        var bestCount = 0;
        for (var ri = 0; ri < model.Length; ri++)
        {
            for (var rj = 0; rj < anim.Length; rj++)
            {
                if (Vector3.DistanceSquared(model[ri].Translation, anim[rj].Translation) > MatchTolerance * MatchTolerance)
                {
                    continue;
                }

                var map = MatchRooted(ri, rj, model, modelChildren, anim, animChildren);
                var count = map.Count(track => track >= 0);
                if (count > bestCount)
                {
                    bestCount = count;
                    best = map;
                }
            }
        }

        return best;
    }

    /// <summary>Grows one bone correspondence down both trees from a matched root pair.</summary>
    private static int[] MatchRooted(
        int rootModel, int rootAnim,
        ModelTrs[] model, List<int>[] modelChildren, ModelTrs[] anim, List<int>[] animChildren)
    {
        var map = new int[model.Length];
        Array.Fill(map, -1);
        map[rootModel] = rootAnim;
        var used = new bool[anim.Length];
        used[rootAnim] = true;

        var queue = new Queue<int>();
        queue.Enqueue(rootModel);
        var candidates = new List<(Vector3 Offset, int Bone)>();
        var pairs = new List<(float Distance, int ModelChild, int AnimBone)>();
        while (queue.Count > 0)
        {
            var i = queue.Dequeue();
            var j = map[i];

            // The clip joints i's children can bind to: j's own children, and — through a helper bone
            // the model lacks — a grandchild, whose offset in j's frame folds in the helper's transform.
            candidates.Clear();
            foreach (var child in animChildren[j])
            {
                if (used[child])
                {
                    continue;
                }

                candidates.Add((anim[child].Translation, child));
                foreach (var grand in animChildren[child])
                {
                    if (!used[grand])
                    {
                        candidates.Add((anim[child].Translation + Vector3.Transform(anim[grand].Translation, anim[child].Rotation), grand));
                    }
                }
            }

            pairs.Clear();
            foreach (var child in modelChildren[i])
            {
                foreach (var (offset, bone) in candidates)
                {
                    pairs.Add((Vector3.DistanceSquared(model[child].Translation, offset), child, bone));
                }
            }

            pairs.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            var takenModel = new HashSet<int>();
            foreach (var (distance, child, bone) in pairs)
            {
                if (distance > MatchTolerance * MatchTolerance || used[bone] || takenModel.Contains(child))
                {
                    continue;   // closest wins; each child and each clip bone is claimed once
                }

                takenModel.Add(child);
                map[child] = bone;
                used[bone] = true;
                queue.Enqueue(child);
            }
        }

        return map;
    }

    /// <summary>The child index lists of a parent array, roots (self- or out-of-range parent) excluded.</summary>
    private static List<int>[] BuildChildren(int[] parent)
    {
        var children = new List<int>[parent.Length];
        for (var i = 0; i < parent.Length; i++)
        {
            children[i] = [];
        }

        for (var i = 0; i < parent.Length; i++)
        {
            if (parent[i] >= 0 && parent[i] < parent.Length && parent[i] != i)
            {
                children[parent[i]].Add(i);
            }
        }

        return children;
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
