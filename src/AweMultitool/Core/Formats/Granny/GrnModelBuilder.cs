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

        var (_, _, _, animTrs) = ReadBones(animBones);
        var map = MatchSkeletons(modelRest, animTrs);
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

        // The match is deliberately incomplete, and whether its gaps tear the mesh depends on the clip:
        // a skinned joint left at bind while its neighbour moves pulls the seam between them into a spike.
        // Rather than ship that, drop a clip whose retarget stretches an edge past breaking — the model
        // then simply holds its bind pose for that clip, which is honest where a torn mesh is not.
        if (animation.Tracks.Count > 0 && !Tears(document, animation, modelRest, modelParent))
        {
            document.SkeletalAnimations.Add(animation);
        }
    }

    private const float TearThreshold = 3f;   // an edge stretched past 3x its bind length reads as torn
    private const int TearSamples = 4;

    /// <summary>
    /// Whether playing <paramref name="animation"/> stretches any mesh edge past <see cref="TearThreshold"/>
    /// — the signature of a mis-corresponded joint dragging its skinned vertices away from their neighbours.
    /// Skins the mesh at a handful of times and compares every triangle edge to its bind length.
    /// </summary>
    private static bool Tears(ModelDocument document, ModelSkeletalAnimation animation, ModelTrs[] rest, int[] parent)
    {
        var primitive = document.Meshes[0].Primitives[0];
        if (primitive.VertexSkin is not { } skins)
        {
            return false;
        }

        var vertices = primitive.Vertices;
        var (bindPos, bindRot) = ForwardKinematics(rest, parent, null, 0f);

        var edges = UniqueEdges(primitive.Indices);
        var bindLength = new float[edges.Length];
        for (var e = 0; e < edges.Length; e++)
        {
            bindLength[e] = Vector3.Distance(vertices[edges[e].A].Position, vertices[edges[e].B].Position) + 1e-6f;
        }

        var tracks = new ModelBoneTrack?[rest.Length];
        foreach (var track in animation.Tracks)
        {
            tracks[track.NodeIndex] = track;
        }

        var skinned = new Vector3[vertices.Length];
        for (var s = 1; s <= TearSamples; s++)
        {
            var time = animation.Duration * s / TearSamples;
            var (worldPos, worldRot) = ForwardKinematics(rest, parent, tracks, time);

            for (var v = 0; v < vertices.Length; v++)
            {
                skinned[v] = SkinVertex(vertices[v].Position, skins[v], bindPos, bindRot, worldPos, worldRot, rest.Length);
            }

            for (var e = 0; e < edges.Length; e++)
            {
                if (Vector3.Distance(skinned[edges[e].A], skinned[edges[e].B]) / bindLength[e] > TearThreshold)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The world position and rotation of every bone, either at the bind pose (<paramref name="tracks"/>
    /// null) or with each bone's tracked rotation sampled at <paramref name="time"/>. Translation and
    /// scale stay at the bind, so only local rotation varies.
    /// </summary>
    private static (Vector3[] Pos, Quaternion[] Rot) ForwardKinematics(
        ModelTrs[] rest, int[] parent, ModelBoneTrack?[]? tracks, float time)
    {
        var pos = new Vector3[rest.Length];
        var rot = new Quaternion[rest.Length];
        for (var b = 0; b < rest.Length; b++)
        {
            var local = tracks?[b] is { Rotations: { } keys } track ? SampleRotation(track.Times, keys, time) : rest[b].Rotation;
            if (parent[b] < 0 || parent[b] >= b)
            {
                pos[b] = rest[b].Translation;
                rot[b] = local;
            }
            else
            {
                pos[b] = pos[parent[b]] + Vector3.Transform(rest[b].Translation, rot[parent[b]]);
                rot[b] = rot[parent[b]] * local;
            }
        }

        return (pos, rot);
    }

    private static Vector3 SkinVertex(
        Vector3 position, ModelVertexSkin skin,
        Vector3[] bindPos, Quaternion[] bindRot, Vector3[] worldPos, Quaternion[] worldRot, int boneCount)
    {
        var joints = skin.Joints;
        var weights = skin.Weights;
        var result = Vector3.Zero;
        var total = 0f;
        for (var k = 0; k < 4; k++)
        {
            var weight = k switch { 0 => weights.X, 1 => weights.Y, 2 => weights.Z, _ => weights.W };
            if (weight <= 0f)
            {
                continue;
            }

            var bone = (int)(k switch { 0 => joints.X, 1 => joints.Y, 2 => joints.Z, _ => joints.W });
            if ((uint)bone >= (uint)boneCount)
            {
                continue;
            }

            var local = Vector3.Transform(position - bindPos[bone], Quaternion.Conjugate(bindRot[bone]));
            result += weight * (worldPos[bone] + Vector3.Transform(local, worldRot[bone]));
            total += weight;
        }

        return total > 1e-6f ? result / total : position;
    }

    private static Quaternion SampleRotation(IReadOnlyList<float> times, IReadOnlyList<Quaternion> values, float time)
    {
        if (times.Count == 0)
        {
            return Quaternion.Identity;
        }

        if (time <= times[0])
        {
            return values[0];
        }

        if (time >= times[^1])
        {
            return values[^1];
        }

        var i = 1;
        while (i < times.Count && times[i] < time)
        {
            i++;
        }

        var span = times[i] - times[i - 1];
        var t = span > 1e-6f ? (time - times[i - 1]) / span : 0f;
        return Quaternion.Normalize(Quaternion.Slerp(values[i - 1], values[i], t));
    }

    private static (int A, int B)[] UniqueEdges(int[] indices)
    {
        var set = new HashSet<(int, int)>();
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            int a = indices[t], b = indices[t + 1], c = indices[t + 2];
            set.Add((Math.Min(a, b), Math.Max(a, b)));
            set.Add((Math.Min(b, c), Math.Max(b, c)));
            set.Add((Math.Min(a, c), Math.Max(a, c)));
        }

        return [.. set];
    }

    // A bone's local bind transform — its offset from its parent and its orientation — is fixed by the
    // rig and does not change with pose, so two exports of one character agree on it to the float. That
    // makes (offset, orientation) a near-unique fingerprint for a joint. Offset alone is ambiguous: the
    // left and right of a symmetric pair sit the same distance from their shared parent, and matching one
    // to the other is parent-consistent yet wrong — and one wrong skinned bone tears the mesh. The
    // orientation distinguishes them (a mirrored joint faces the other way), so both must agree, tightly.
    private const float MatchTolerance = 0.6f;
    private const float OrientationToleranceDegrees = 12f;

    /// <summary>
    /// Maps each model bone to the clip bone that is the same joint, or <c>-1</c>. The two skeletons are
    /// different exports of one character — different bone counts and order, helper bones one has and the
    /// other lacks — so a joint is identified by its pose-invariant bind fingerprint: bones pair only when
    /// both their local offset and their local orientation agree. Assignment is global and cheapest-first,
    /// each side claimed once, which keeps a symmetric pair from cross-matching. Deliberately incomplete:
    /// a joint whose fingerprint is ambiguous stays unmatched rather than matched wrong, and the caller
    /// drops a clip whose gaps would tear the mesh (see <see cref="AttachAnimation"/>).
    /// </summary>
    private static int[] MatchSkeletons(ModelTrs[] model, ModelTrs[] anim)
    {
        var pairs = new List<(float Cost, int Model, int Anim)>();
        for (var i = 0; i < model.Length; i++)
        {
            for (var j = 0; j < anim.Length; j++)
            {
                if (Vector3.DistanceSquared(model[i].Translation, anim[j].Translation) > MatchTolerance * MatchTolerance)
                {
                    continue;
                }

                var angle = OrientationDegrees(model[i].Rotation, anim[j].Rotation);
                if (angle <= OrientationToleranceDegrees)
                {
                    pairs.Add((Vector3.Distance(model[i].Translation, anim[j].Translation) + (0.02f * angle), i, j));
                }
            }
        }

        pairs.Sort((a, b) => a.Cost.CompareTo(b.Cost));

        var map = new int[model.Length];
        Array.Fill(map, -1);
        var used = new bool[anim.Length];
        foreach (var (_, i, j) in pairs)
        {
            if (map[i] < 0 && !used[j])
            {
                map[i] = j;
                used[j] = true;
            }
        }

        return map;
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
