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
    private const int SkinBoneGroup = 0x0c03;
    private const int SkinBone = 0x0c0a;
    private const int UvIndices = 0x0e06;

    private static readonly string[] ImageExtensions = [".bmp", ".tga", ".jpg", ".jpeg", ".png", ".dds"];

    private const int Vec3Stride = 12;
    private const int UvHeader = 4;      // a u32 dimension word before the f32[3] coordinates
    private const int UvStride = 12;
    private const int UvEntryStride = 16; // one 0e06 entry: u32 seq + u32[3] uv indices
    private const double MissingFingerprintCost = 1d;
    private const double InvalidMatchCost = 1e12d;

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

        var skinRecord = body.FirstOfCode(Skin);
        var skinBones = ReadSkinBonePalette(body, meshId: 1, boneCount: bones.Length);
        if (skinRecord is not null &&
            (skinBones.Length == 0 || skinBones.Any(static bone => bone < 0)))
        {
            return null;   // 0702 values are palette slots; guessing direct bone indices is unsafe
        }

        var mesh = BuildMesh(name, positions, body.FirstOfCode(Normals),
            body.FirstOfCode(TexCoords), topology, uvIndices, skinRecord, bones.Length, skinBones);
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
        var (scaleShear, world, parent, trs) = ReadBones(bones);

        // A Granny local transform is scale/shear * rotation * translation. glTF cannot animate a
        // matrix node, so split each bone into an animated rotation/translation node and a static
        // scale/shear child. In row-vector order the child's world transform is exactly
        // scale/shear * rotation * translation, preserving the authored bind matrix without trying
        // to approximate a shear as three scale values.
        for (var b = 0; b < bones.Length; b++)
        {
            var animated = Matrix4x4.CreateFromQuaternion(trs[b].Rotation) *
                Matrix4x4.CreateTranslation(trs[b].Translation);
            document.Nodes.Add(new ModelNode { Name = $"bone{b}", Transform = animated, LocalTrs = trs[b] });
        }

        var scaleShearNode = new int[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            scaleShearNode[b] = document.Nodes.Count;
            document.Nodes.Add(new ModelNode { Name = $"bone{b}_scaleShear", Transform = scaleShear[b] });
            document.Nodes[b].ChildNodeIndices.Add(scaleShearNode[b]);
        }

        for (var b = 0; b < bones.Length; b++)
        {
            if (parent[b] >= 0 && parent[b] < bones.Length)
            {
                document.Nodes[scaleShearNode[parent[b]]].ChildNodeIndices.Add(b);
            }
        }

        var inverseBind = new Matrix4x4[bones.Length];
        var joints = new int[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            joints[b] = scaleShearNode[b];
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
    private static (Matrix4x4[] ScaleShear, Matrix4x4[] World, int[] Parent, ModelTrs[] Trs) ReadBones(
        GrannyRecord[] bones)
    {
        var scaleShear = new Matrix4x4[bones.Length];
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
            var orientation = NormalizeOrIdentity(new Quaternion(
                LittleEndian.F32(span, 16), LittleEndian.F32(span, 20),
                LittleEndian.F32(span, 24), LittleEndian.F32(span, 28)));
            scaleShear[b] = new Matrix4x4(
                LittleEndian.F32(span, 32), LittleEndian.F32(span, 36), LittleEndian.F32(span, 40), 0,
                LittleEndian.F32(span, 44), LittleEndian.F32(span, 48), LittleEndian.F32(span, 52), 0,
                LittleEndian.F32(span, 56), LittleEndian.F32(span, 60), LittleEndian.F32(span, 64), 0,
                0, 0, 0, 1);

            // Compose scale-shear, then orientation, then position (row-vector convention).
            local[b] = scaleShear[b] * Matrix4x4.CreateFromQuaternion(orientation) *
                Matrix4x4.CreateTranslation(position);
            trs[b] = new ModelTrs(position, orientation, Vector3.One);
        }

        // Parent records are usually before their children, but the indices define the hierarchy;
        // do not make file order an undocumented correctness requirement.
        var state = new byte[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            ResolveWorld(b);
        }

        return (scaleShear, world, parent, trs);

        Matrix4x4 ResolveWorld(int bone)
        {
            if (state[bone] == 2)
            {
                return world[bone];
            }

            if (state[bone] == 1)
            {
                return local[bone];   // malformed cycle: stop it at the repeated node
            }

            state[bone] = 1;
            var p = parent[bone];
            world[bone] = (uint)p < (uint)bones.Length
                ? local[bone] * ResolveWorld(p)
                : local[bone];
            state[bone] = 2;
            return world[bone];
        }
    }

    /// <summary>
    /// Plays a self-contained file's own animation: such a file carries one <c>0x1204</c> track per bone
    /// beside the mesh. The tracks are <em>not</em> in bone order, though — track <c>k</c> does not drive
    /// bone <c>k</c>. Each track's first transform is its bone's bind fingerprint (usually exact, with a
    /// few small authored gaps), so every bone is matched to the closest track start. Rotation alone is
    /// often ambiguous (many helper bones use the identity quaternion), so the first translation
    /// participates and the complete one-to-one assignment is solved globally. The curves are applied
    /// relative to their first key so a clip that starts just off bind remains continuous with the
    /// mesh's authored pose.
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
            if (curves.Orientations.Count > 0)
            {
                var rotations = new Quaternion[curves.Orientations.Count];
                for (var k = 0; k < rotations.Length; k++)
                {
                    rotations[k] = BindRelativeRotation(
                        rest[bone].Rotation, curves.Orientations[0], curves.Orientations[k]);
                }

                animation.Tracks.Add(new ModelBoneTrack(
                    bone, curves.OrientationTimes, Translations: null, rotations, Scales: null));
            }

            if (curves.Positions.Count > 0 && HasVectorMotion(curves.Positions))
            {
                var translations = new Vector3[curves.Positions.Count];
                for (var k = 0; k < translations.Length; k++)
                {
                    translations[k] = rest[bone].Translation + (curves.Positions[k] - curves.Positions[0]);
                }

                animation.Tracks.Add(new ModelBoneTrack(
                    bone, curves.PositionTimes, translations, Rotations: null, Scales: null));
            }

            // Scale keys are full 3x3 scale/shear matrices, not independent XYZ scale. None of the
            // self-contained corpus tracks carries them; do not flatten a future shearing curve into
            // a glTF scale channel until its matrix order and representation are established.
        }

        if (animation.Tracks.Count > 0)
        {
            document.SkeletalAnimations.Add(animation);
        }
    }

    /// <summary>
    /// Matches each bone to the track that animates it — the one whose first orientation is the bone's
    /// bind. Quaternion magnitude is not rotation, so both sides are normalized; first translation
    /// disambiguates the many identity-rotation helper bones. A global minimum-cost assignment avoids a
    /// locally cheap pair consuming the only correct track for another bone.
    /// </summary>
    internal static int[] MatchTracksToBones(ModelTrs[] rest, IReadOnlyList<GrnBoneCurves> tracks)
    {
        if (rest.Length == 0 || tracks.Count != rest.Length)
        {
            return Enumerable.Repeat(-1, rest.Length).ToArray();
        }

        var lengths = rest.Select(static transform => transform.Translation.Length())
            .Where(static length => float.IsFinite(length) && length > 1e-5f)
            .Order()
            .ToArray();
        var positionScale = lengths.Length == 0 ? 1f : MathF.Max(1e-5f, lengths[lengths.Length / 2]);
        var inversePositionScaleSquared = 1d / ((double)positionScale * positionScale);

        var costs = new double[rest.Length, tracks.Count];
        for (var bone = 0; bone < rest.Length; bone++)
        {
            for (var track = 0; track < tracks.Count; track++)
            {
                var curves = tracks[track];
                var rotationCost = curves.Orientations.Count > 0
                    ? OrientationDistance(rest[bone].Rotation, curves.Orientations[0])
                    : MissingFingerprintCost;
                var positionCost = MissingFingerprintCost;
                if (curves.Positions.Count > 0)
                {
                    var firstPosition = curves.Positions[0];
                    var distance = IsFinite(rest[bone].Translation) && IsFinite(firstPosition)
                        ? Vector3.DistanceSquared(rest[bone].Translation, firstPosition)
                        : float.PositiveInfinity;
                    positionCost = float.IsFinite(distance)
                        ? Math.Min(InvalidMatchCost, distance * inversePositionScaleSquared)
                        : InvalidMatchCost;
                }

                costs[bone, track] = Math.Min(InvalidMatchCost, rotationCost + positionCost);
            }
        }

        return MinimumCostAssignment(costs);
    }

    private static int[] MinimumCostAssignment(double[,] costs)
    {
        var count = costs.GetLength(0);
        var rowPotential = new double[count + 1];
        var columnPotential = new double[count + 1];
        var rowOfColumn = new int[count + 1];
        var previousColumn = new int[count + 1];

        for (var row = 1; row <= count; row++)
        {
            rowOfColumn[0] = row;
            var column0 = 0;
            var minimum = Enumerable.Repeat(double.PositiveInfinity, count + 1).ToArray();
            var used = new bool[count + 1];
            do
            {
                used[column0] = true;
                var row0 = rowOfColumn[column0];
                var delta = double.PositiveInfinity;
                var column1 = 0;
                for (var column = 1; column <= count; column++)
                {
                    if (used[column])
                    {
                        continue;
                    }

                    var current = costs[row0 - 1, column - 1] - rowPotential[row0] - columnPotential[column];
                    if (current < minimum[column])
                    {
                        minimum[column] = current;
                        previousColumn[column] = column0;
                    }

                    if (minimum[column] < delta)
                    {
                        delta = minimum[column];
                        column1 = column;
                    }
                }

                for (var column = 0; column <= count; column++)
                {
                    if (used[column])
                    {
                        rowPotential[rowOfColumn[column]] += delta;
                        columnPotential[column] -= delta;
                    }
                    else
                    {
                        minimum[column] -= delta;
                    }
                }

                column0 = column1;
            }
            while (rowOfColumn[column0] != 0);

            do
            {
                var column1 = previousColumn[column0];
                rowOfColumn[column0] = rowOfColumn[column1];
                column0 = column1;
            }
            while (column0 != 0);
        }

        var result = new int[count];
        for (var column = 1; column <= count; column++)
        {
            result[rowOfColumn[column] - 1] = column - 1;
        }

        return result;
    }

    private static double OrientationDistance(Quaternion a, Quaternion b)
    {
        if (!IsFinite(a) || !IsFinite(b))
        {
            return 1d;
        }

        var length = Math.Sqrt(a.LengthSquared() * b.LengthSquared());
        if (!double.IsFinite(length) || length <= 1e-12d)
        {
            return 1d;
        }

        var dot = Math.Min(1d, Math.Abs(Quaternion.Dot(a, b)) / length);
        return 1d - dot;
    }

    /// <summary>
    /// Applies a track's motion relative to its first key while preserving the bone's authored bind.
    /// <see cref="Quaternion"/> multiplication reverses <see cref="Matrix4x4"/> row-vector order, so
    /// the operands here correspond to matrix <c>bind * inverse(start) * current</c>.
    /// </summary>
    internal static Quaternion BindRelativeRotation(Quaternion bind, Quaternion start, Quaternion current) =>
        NormalizeOrIdentity(
            NormalizeOrIdentity(current) * Quaternion.Inverse(NormalizeOrIdentity(start)) *
            NormalizeOrIdentity(bind));

    private static Quaternion NormalizeOrIdentity(Quaternion value) =>
        IsFinite(value) && value.LengthSquared() > 1e-12f ? Quaternion.Normalize(value) : Quaternion.Identity;

    private static bool IsFinite(Quaternion value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) &&
        float.IsFinite(value.Z) && float.IsFinite(value.W);

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool HasVectorMotion(IReadOnlyList<Vector3> values)
    {
        for (var i = 1; i < values.Count; i++)
        {
            if (Vector3.DistanceSquared(values[0], values[i]) > 1e-10f)
            {
                return true;
            }
        }

        return false;
    }

    private static ModelMesh? BuildMesh(
        string name, GrannyRecord positions, GrannyRecord? normals,
        GrannyRecord? texCoords, GrannyRecord topology, GrannyRecord uvIndices, GrannyRecord? skin,
        int boneCount, IReadOnlyList<int> skinBones)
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

        var bindings = ParseSkin(skin, positionCount, boneCount, skinBones);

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
    /// The <c>0c0a</c> array is the skin's bone palette. Its first word names a <c>0506</c> bone;
    /// <c>0702</c> influences address slots in this array rather than bones directly.
    /// </summary>
    internal static int[] ReadSkinBonePalette(GrannySection body, int meshId, int boneCount)
    {
        for (var index = 0; index < body.Records.Count; index++)
        {
            var record = body.Records[index];
            if (record.Code == SkinBoneGroup && record.Payload.Length >= 4 &&
                LittleEndian.U32(record.Payload.Span, 0) == (uint)meshId)
            {
                return DecodeSkinBonePalette(body.Subtree(index).Where(static child => child.Code == SkinBone), boneCount);
            }
        }

        return [];
    }

    internal static int[] DecodeSkinBonePalette(IEnumerable<GrannyRecord> records, int boneCount)
    {
        return records.Select(record =>
        {
            if (record.Payload.Length < 4)
            {
                return -1;
            }

            var bone = (int)LittleEndian.U32(record.Payload.Span, 0);
            return (uint)bone < (uint)boneCount ? bone : -1;
        }).ToArray();
    }

    /// <summary>
    /// Parses the per-position skin bindings — <c>0702</c> is <c>{count, maxPaletteSlot,
    /// maxInfluences}</c>, then an influence count and that many <c>{paletteSlot, weight}</c> pairs
    /// per position. glTF permits four influences, so the strongest four are retained and normalized;
    /// an explicitly unweighted vertex is attached to the identity root instead of emitting an invalid
    /// zero-sum binding.
    /// </summary>
    internal static ModelVertexSkin[] ParseSkin(
        GrannyRecord? skin, int positionCount, int boneCount, IReadOnlyList<int>? bonePalette = null)
    {
        var bindings = new ModelVertexSkin[positionCount];
        var fallbackBone = skin is not null && skin.Payload.Length >= 12 &&
            LittleEndian.U32(skin.Payload.Span, 0) == 0
                ? MapSkinBone(0, boneCount, bonePalette)
                : 0;
        Array.Fill(bindings, new ModelVertexSkin(
            new Vector4(fallbackBone, 0, 0, 0), new Vector4(1, 0, 0, 0)));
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

            var influences = LittleEndian.U32(span, offset);
            offset += 4;
            if (influences > (uint)((span.Length - offset) / 8))
            {
                break;
            }

            var decoded = new List<(int Bone, float Weight)>((int)Math.Min(influences, 8u));
            for (var k = 0u; k < influences; k++)
            {
                var paletteSlot = (int)LittleEndian.U32(span, offset);
                var weight = LittleEndian.F32(span, offset + 4);
                offset += 8;
                if (float.IsFinite(weight) && weight > 0f)
                {
                    var bone = MapSkinBone(paletteSlot, boneCount, bonePalette);
                    decoded.Add((bone, weight));
                }
            }

            var strongest = decoded
                .GroupBy(static influence => influence.Bone)
                .Select(static group => (Bone: group.Key, Weight: group.Sum(static influence => influence.Weight)))
                .Where(static influence => float.IsFinite(influence.Weight) && influence.Weight > 0f)
                .OrderByDescending(static influence => influence.Weight)
                .Take(4)
                .ToArray();
            var total = strongest.Sum(static influence => influence.Weight);
            if (!float.IsFinite(total) || total <= 1e-8f)
            {
                continue;
            }

            joints.Clear();
            weights.Clear();
            for (var k = 0; k < strongest.Length; k++)
            {
                joints[k] = strongest[k].Bone;
                weights[k] = strongest[k].Weight / total;
            }

            bindings[v] = new ModelVertexSkin(
                new Vector4(joints[0], joints[1], joints[2], joints[3]),
                new Vector4(weights[0], weights[1], weights[2], weights[3]));
        }

        return bindings;
    }

    private static int MapSkinBone(int paletteSlot, int boneCount, IReadOnlyList<int>? bonePalette)
    {
        if (bonePalette is { Count: > 0 })
        {
            return (uint)paletteSlot < (uint)bonePalette.Count &&
                (uint)bonePalette[paletteSlot] < (uint)boneCount
                    ? bonePalette[paletteSlot]
                    : 0;
        }

        return (uint)paletteSlot < (uint)boneCount ? paletteSlot : 0;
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
