using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Documents;
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Maps reflected Granny 2 objects into the renderer-neutral model document.</summary>
public static class Gr2ModelBuilder
{
    private static readonly Matrix4x4 YUpMatrix = Matrix4x4.CreateRotationX(-MathF.PI / 2);

    private static readonly ModelTrs YUpTrs = new(
        Vector3.Zero,
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2),
        Vector3.One);

    /// <summary>Builds the canonical model instances carried by a Granny 2 file.</summary>
    /// <param name="tree">The parsed model type tree.</param>
    /// <param name="name">The document's display name.</param>
    /// <param name="resolveTexture">Optional application texture lookup.</param>
    /// <param name="decodeProprietaryTexture">Optional game-specific embedded texture decoder.</param>
    /// <param name="sourceIdentity">Optional exact identity supplied by the source owner.</param>
    /// <param name="cancellationToken">Cancellation between models and throughout embedded texture decoding.</param>
    /// <returns>The converted model, or null when no renderable meshes exist.</returns>
    public static LegacyModelDocument? Build(
        Gr2TypeTree tree,
        string name,
        Func<string, ModelTexture?>? resolveTexture = null,
        Func<Gr2Object, string, ModelTexture?>? decodeProprietaryTexture = null,
        string? sourceIdentity = null, CancellationToken cancellationToken = default)
    {
        return BuildCore(tree, name, resolveTexture, decodeProprietaryTexture, null, sourceIdentity,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    ///     Builds the canonical model instances and binds animations from an explicitly supplied
    ///     Granny 2 file by exact track-group/skeleton and transform-track/bone names.
    /// </summary>
    /// <param name="modelTree">The parsed model type tree.</param>
    /// <param name="animationTree">The explicitly selected animation type tree.</param>
    /// <param name="name">The document's display name.</param>
    /// <param name="resolveTexture">Optional application texture lookup.</param>
    /// <param name="decodeProprietaryTexture">Optional game-specific embedded texture decoder.</param>
    /// <param name="sourceIdentity">Optional exact model identity.</param>
    /// <param name="animationSourceIdentity">Optional exact identity of the selected animation source.</param>
    /// <param name="cancellationToken">Cancellation between models and throughout embedded texture decoding.</param>
    /// <returns>The converted model and matched channels, or null when no renderable meshes exist.</returns>
    public static LegacyModelDocument? Build(
        Gr2TypeTree modelTree,
        Gr2TypeTree animationTree,
        string name,
        Func<string, ModelTexture?>? resolveTexture = null,
        Func<Gr2Object, string, ModelTexture?>? decodeProprietaryTexture = null,
        string? sourceIdentity = null,
        string? animationSourceIdentity = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(animationTree);
        cancellationToken.ThrowIfCancellationRequested();
        return BuildCore(
            modelTree,
            name,
            resolveTexture,
            decodeProprietaryTexture,
            Gr2AnimationReader.Read(animationTree), sourceIdentity, animationSourceIdentity, cancellationToken);
    }

    /// <summary>Test seam for already validated semantic animation records.</summary>
    internal static LegacyModelDocument? Build(
        Gr2TypeTree modelTree,
        IReadOnlyList<Gr2AnimationClip> sourceAnimations,
        string name)
    {
        return BuildCore(modelTree, name, null, null, sourceAnimations);
    }

    /// <summary>Builds canonical instances while retaining explicit producer and supplied source identities.</summary>
    /// <param name="tree">Parsed model objects.</param>
    /// <param name="name">Document label.</param>
    /// <param name="resolveTexture">Optional external texture lookup.</param>
    /// <param name="decodeProprietaryTexture">Optional embedded texture decoder.</param>
    /// <param name="sourceAnimations">Optional explicitly selected semantic clips.</param>
    /// <param name="sourceIdentity">Exact model identity, when supplied by the owner.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity, when available.</param>
    /// <param name="cancellationToken">Cancellation between models and throughout embedded texture decoding.</param>
    /// <returns>The normalized model or null without renderable geometry.</returns>
    private static LegacyModelDocument? BuildCore(
        Gr2TypeTree tree,
        string name,
        Func<string, ModelTexture?>? resolveTexture,
        Func<Gr2Object, string, ModelTexture?>? decodeProprietaryTexture,
        IReadOnlyList<Gr2AnimationClip>? sourceAnimations,
        string? sourceIdentity = null,
        string? animationSourceIdentity = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(name);

        var modelsMember = FindMember(tree.RootObject, "Models");
        if (modelsMember is null)
        {
            return null;
        }

        var models = modelsMember.ReadObjects();
        if (models.Count == 0)
        {
            return null;
        }

        var document = new LegacyModelDocument
        {
            Name = name, SourceKind = ModelSourceKind.Granny2, SourceIdentity = sourceIdentity,
            AnimationSourceIdentity = animationSourceIdentity
        };
        var context = new BuildContext(
            tree, document, resolveTexture, decodeProprietaryTexture, sourceAnimations, cancellationToken);
        var placements = new List<int>();
        for (var modelIndex = 0; modelIndex < models.Count; modelIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (models[modelIndex] is not { } model)
            {
                continue;
            }

            var placement = BuildModel(context, model, modelIndex, name);
            if (placement is { } nodeIndex)
            {
                placements.Add(nodeIndex);
            }
        }

        if (document.Meshes.Count == 0)
        {
            return null;
        }

        var yup = new ModelNode
        {
            Name = context.NodeName("yup"),
            Transform = YUpMatrix,
            LocalTrs = YUpTrs
        };
        yup.ChildNodeIndices.AddRange(placements);
        document.Nodes.Add(yup);
        var scene = new ModelScene { Name = name };
        scene.RootNodeIndices.Add(document.Nodes.Count - 1);
        document.Scenes.Add(scene);
        document.ApplyTextureWrapFromUvBounds();
        document.RecomputeTriangleCount();
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }

    private static int? BuildModel(
        BuildContext context, Gr2Object model, int modelIndex, string documentName)
    {
        var modelName = ReadString(model, "Name");
        if (string.IsNullOrWhiteSpace(modelName))
        {
            modelName = modelIndex == 0 ? documentName : $"{documentName}_model{modelIndex}";
        }

        var skeleton = ReadObject(model, "Skeleton") is { } skeletonObject
            ? ReadSkeleton(skeletonObject)
            : null;
        var bindingsMember = FindMember(model, "MeshBindings");
        if (bindingsMember is null)
        {
            return null;
        }

        var bindings = bindingsMember.ReadObjects();
        var meshes = new List<BuiltMesh>();
        for (var bindingIndex = 0; bindingIndex < bindings.Count; bindingIndex++)
        {
            if (bindings[bindingIndex] is not { } binding ||
                ReadObject(binding, "Mesh") is not { } mesh)
            {
                continue;
            }

            var built = BuildMesh(context, mesh, skeleton, bindingIndex);
            if (built is not null)
            {
                meshes.Add(built);
            }
        }

        if (meshes.Count == 0)
        {
            return null;
        }

        var sourcePlacement = FindMember(model, "InitialPlacement") is { } member
            ? ReadTransform(member, respectFlags: true)
            : null;
        var placementTransform = sourcePlacement?.Matrix ?? Matrix4x4.Identity;
        var legacyPlacement = sourcePlacement is { } placementData
            ? GrannyBindCompatibility.ScaleShear(placementData.ScaleShear) *
              Matrix4x4.CreateFromQuaternion(placementData.Rotation) *
              Matrix4x4.CreateTranslation(placementData.Translation)
            : Matrix4x4.Identity;

        SkeletonNodes? skeletonNodes = null;
        if (skeleton is not null && meshes.Any(static mesh =>
                mesh.RequiresSkin || mesh.RigidBone is not null))
        {
            skeletonNodes = AppendSkeleton(context, skeleton, modelName);
            AttachAnimations(context, skeleton, skeletonNodes, placementTransform, legacyPlacement);
        }

        var meshNodes = new List<int>(meshes.Count);
        foreach (var built in meshes)
        {
            var meshIndex = context.Document.Meshes.Count;
            context.Document.Meshes.Add(built.Mesh);
            context.Document.Nodes.Add(new ModelNode
            {
                Name = context.NodeName(built.Mesh.Name),
                MeshIndex = meshIndex,
                SkinIndex = built.RequiresSkin ? skeletonNodes?.SkinIndex : null,
                // Rigid vertices are authored in model bind space. Parenting under a bone preserves
                // motion, while this inverse-bind local cancels that bone at the rest pose.
                Transform = built.RigidBone is { } rigidBone
                    ? skeleton!.Inverse[rigidBone]
                    : Matrix4x4.Identity,
                LegacyExportTransform = built.RigidBone is { } legacyBone &&
                    skeleton!.LegacyInverse[legacyBone] != skeleton.Inverse[legacyBone]
                    ? skeleton.LegacyInverse[legacyBone] : null
            });
            var meshNode = context.Document.Nodes.Count - 1;
            if (built.RigidBone is { } bone)
            {
                if (skeletonNodes is null ||
                    (uint)bone >= (uint)skeletonNodes.SkinJointNodeIndices.Length)
                {
                    throw Invalid(context.Tree,
                        $"mesh '{built.Mesh.Name}' has no node for rigid bone {bone}");
                }

                context.Document.Nodes[skeletonNodes.SkinJointNodeIndices[bone]]
                    .ChildNodeIndices.Add(meshNode);
            }
            else
            {
                meshNodes.Add(meshNode);
            }
        }

        var placement = new ModelNode
        {
            Name = context.NodeName(modelName),
            Transform = placementTransform,
            LegacyExportTransform = legacyPlacement != placementTransform ? legacyPlacement : null
        };
        if (skeletonNodes is not null)
        {
            placement.ChildNodeIndices.AddRange(skeletonNodes.RootNodes);
        }

        placement.ChildNodeIndices.AddRange(meshNodes);
        context.Document.Nodes.Add(placement);
        var placementIndex = context.Document.Nodes.Count - 1;
        if (placementTransform != legacyPlacement)
        {
            GrannyBindCompatibility.RecordPlacement(context.Document, placementIndex, placementTransform, legacyPlacement);
        }
        return placementIndex;
    }

    private static BuiltMesh? BuildMesh(
        BuildContext context,
        Gr2Object mesh,
        SkeletonData? skeleton,
        int bindingIndex)
    {
        var materialBindings = FindMember(mesh, "MaterialBindings")?.ReadObjects();
        if (materialBindings is null || materialBindings.Count == 0)
        {
            return null;
        }

        var vertexData = ReadObject(mesh, "PrimaryVertexData");
        var topology = ReadObject(mesh, "PrimaryTopology");
        if (vertexData is null || topology is null)
        {
            return null;
        }

        var groups = RequiredMember(topology, "Groups").ReadObjects();
        if (groups.Count == 0)
        {
            return null;
        }

        var verticesSource = RequiredMember(vertexData, "Vertices").ReadObjects();
        if (verticesSource.Count == 0 || verticesSource.ElementType is null)
        {
            return null;
        }

        var meshName = ReadString(mesh, "Name");
        if (string.IsNullOrWhiteSpace(meshName))
        {
            meshName = $"mesh{bindingIndex}";
        }

        var boneBindings = FindMember(mesh, "BoneBindings")?.ReadObjects();
        if (!TryReadVertices(
                meshName,
                verticesSource,
                boneBindings,
                skeleton,
                out var vertices,
                out var vertexSkin,
                out var requiresSkin,
                out var rigidBone))
        {
            return null;
        }

        var indices = ReadIndices(topology, vertices.Length, meshName);
        var result = new ModelMesh { Name = meshName };
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            var group = groups[groupIndex] ??
                        throw Invalid(context.Tree, $"mesh '{meshName}' has a null topology group");
            var materialSlot = RequiredMember(group, "MaterialIndex").ReadInt32();
            var firstTriangle = RequiredMember(group, "TriFirst").ReadInt32();
            var triangleCount = RequiredMember(group, "TriCount").ReadInt32();
            if (materialSlot < 0 || materialSlot >= materialBindings.Count)
            {
                throw Invalid(context.Tree,
                    $"mesh '{meshName}' group {groupIndex} uses material {materialSlot} of " +
                    $"{materialBindings.Count}");
            }

            if (firstTriangle < 0 || triangleCount < 0)
            {
                throw Invalid(context.Tree,
                    $"mesh '{meshName}' group {groupIndex} has a negative triangle range");
            }

            var firstIndex = checked(firstTriangle * 3);
            var indexCount = checked(triangleCount * 3);
            if (firstIndex > indices.Length || indexCount > indices.Length - firstIndex)
            {
                throw Invalid(context.Tree,
                    $"mesh '{meshName}' group {groupIndex} exceeds its index buffer");
            }

            var materialBinding = materialBindings[materialSlot];
            var material = materialBinding is null ? null : ReadObject(materialBinding, "Material");
            if (material is null)
            {
                continue;
            }

            var materialIndex = context.MaterialIndex(material);
            var groupIndices = indices.AsSpan(firstIndex, indexCount).ToArray();
            result.Primitives.Add(new ModelPrimitive
            {
                Name = $"{meshName}_group{groupIndex}",
                MaterialIndex = materialIndex,
                Vertices = vertices,
                Indices = groupIndices,
                VertexSkin = vertexSkin
            });
        }

        return result.Primitives.Count == 0
            ? null
            : new BuiltMesh(result, requiresSkin, rigidBone);
    }

    private static bool TryReadVertices(
        string meshName,
        Gr2ObjectList source,
        Gr2ObjectList? boneBindings,
        SkeletonData? skeleton,
        out ModelVertex[] vertices,
        out IReadOnlyList<ModelVertexSkin>? vertexSkin,
        out bool requiresSkin,
        out int? rigidBone)
    {
        var type = source.ElementType!;
        var stride = type.Size;
        var position = RequireVertexMember(type, "Position", Gr2MemberType.Real32, 3);
        var normal = RequireVertexMember(type, "Normal", Gr2MemberType.Real32, 3);
        var uv = RequireVertexMember(type, "TextureCoordinates0", Gr2MemberType.Real32, 2);
        var weights = FindTypeMember(type, "BoneWeights");
        var boneIndices = FindTypeMember(type, "BoneIndices");
        var skinnedLayout = weights is not null || boneIndices is not null;
        if (skinnedLayout)
        {
            RequireVertexMember(type, "BoneWeights", Gr2MemberType.NormalUInt8, 4);
            RequireVertexMember(type, "BoneIndices", Gr2MemberType.UInt8, 4);
        }

        if ((skinnedLayout && stride != 40) || (!skinnedLayout && stride != 32))
        {
            throw new InvalidDataException(
                $"Mesh '{meshName}' has unsupported vertex stride {stride}.");
        }

        var bytes = source.ReadRaw().Span;
        vertices = new ModelVertex[source.Count];
        ModelVertexSkin[]? skin = null;
        var palette = BonePalette(boneBindings, skeleton);
        requiresSkin = skinnedLayout;
        rigidBone = null;
        if (!skinnedLayout && boneBindings?.Count == 1)
        {
            if (palette is null || palette[0] < 0)
            {
                vertexSkin = null;
                return false;
            }

            rigidBone = palette[0];
        }

        if (requiresSkin)
        {
            if (skeleton is null || palette is null)
            {
                vertexSkin = null;
                return false;
            }

            skin = new ModelVertexSkin[source.Count];
        }

        for (var vertex = 0; vertex < vertices.Length; vertex++)
        {
            var row = bytes.Slice(vertex * stride, stride);
            var p = ReadVector3(row, position);
            var n = ReadVector3(row, normal);
            var t = ReadVector2(row, uv);
            if (!IsFinite(p) || !IsFinite(n) || !IsFinite(t))
            {
                throw new InvalidDataException(
                    $"Mesh '{meshName}' contains a non-finite vertex at row {vertex}: " +
                    $"position={p}, normal={n}, uv={t}.");
            }

            vertices[vertex] = new ModelVertex(p, n, Vector4.One, t);
            if (skin is null)
            {
                continue;
            }

            if (!TryReadSkin(row, weights!, boneIndices!, palette!, out skin[vertex]))
            {
                vertexSkin = null;
                return false;
            }
        }

        vertexSkin = skin;
        return true;
    }

    private static int[]? BonePalette(Gr2ObjectList? bindings, SkeletonData? skeleton)
    {
        if (bindings is null || bindings.Count == 0)
        {
            return [];
        }

        if (skeleton is null)
        {
            return null;
        }

        var result = new int[bindings.Count];
        for (var index = 0; index < bindings.Count; index++)
        {
            var binding = bindings[index];
            var name = binding is null ? null : ReadString(binding, "BoneName");
            result[index] = name is not null && skeleton.UniqueNames.TryGetValue(name, out var bone)
                ? bone
                : -1;
        }

        return result;
    }

    private static bool TryReadSkin(
        ReadOnlySpan<byte> row,
        Gr2TypeMember weights,
        Gr2TypeMember indices,
        int[] palette,
        out ModelVertexSkin skin)
    {
        Span<(int Joint, float Weight)> influences = stackalloc (int, float)[4];
        var count = 0;
        for (var lane = 0; lane < 4; lane++)
        {
            var weight = row[weights.ObjectOffset + lane] / 255f;
            if (weight <= 0)
            {
                continue;
            }

            var paletteIndex = row[indices.ObjectOffset + lane];
            if (paletteIndex >= (uint)palette.Length || palette[paletteIndex] < 0)
            {
                skin = default;
                return false;
            }

            var joint = palette[paletteIndex];
            var existing = -1;
            for (var index = 0; index < count; index++)
            {
                if (influences[index].Joint == joint)
                {
                    existing = index;
                    break;
                }
            }

            if (existing >= 0)
            {
                influences[existing].Weight += weight;
            }
            else
            {
                influences[count++] = (joint, weight);
            }
        }

        if (count == 0)
        {
            skin = default;
            return false;
        }

        influences[..count].Sort(static (left, right) => right.Weight.CompareTo(left.Weight));
        var total = 0f;
        for (var index = 0; index < count; index++)
        {
            total += influences[index].Weight;
        }

        if (!float.IsFinite(total) || total <= 1e-8f)
        {
            skin = default;
            return false;
        }

        var joints = Vector4.Zero;
        var normalized = Vector4.Zero;
        for (var index = 0; index < count; index++)
        {
            SetComponent(ref joints, index, influences[index].Joint);
            SetComponent(ref normalized, index, influences[index].Weight / total);
        }

        skin = new ModelVertexSkin(joints, normalized);
        return true;
    }

    private static int[] ReadIndices(Gr2Object topology, int vertexCount, string meshName)
    {
        var shortIndices = RequiredMember(topology, "Indices16").ReadObjects();
        var source = shortIndices.Count > 0
            ? shortIndices
            : RequiredMember(topology, "Indices").ReadObjects();
        if (source.ElementType is null)
        {
            throw new InvalidDataException($"Mesh '{meshName}' has an untyped index buffer.");
        }

        var member = AssertSingleScalar(source.ElementType, meshName, "index");
        var bytes = source.ReadRaw().Span;
        var result = new int[source.Count];
        for (var index = 0; index < result.Length; index++)
        {
            var row = bytes.Slice(index * source.ElementType.Size, source.ElementType.Size);
            result[index] = member.Type switch
            {
                Gr2MemberType.Int16 => BinaryPrimitives.ReadInt16LittleEndian(row),
                Gr2MemberType.UInt16 => BinaryPrimitives.ReadUInt16LittleEndian(row),
                Gr2MemberType.Int32 => BinaryPrimitives.ReadInt32LittleEndian(row),
                Gr2MemberType.UInt32 => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(row)),
                _ => throw new InvalidDataException(
                    $"Mesh '{meshName}' has unsupported {member.Type} indices.")
            };

            if (result[index] < 0 || result[index] >= vertexCount)
            {
                throw new InvalidDataException(
                    $"Mesh '{meshName}' index {index} addresses vertex {result[index]} of {vertexCount}.");
            }
        }

        return result;
    }

    private static SkeletonData ReadSkeleton(Gr2Object skeleton)
    {
        var bonesSource = RequiredMember(skeleton, "Bones").ReadObjects();
        var bones = new BoneData[bonesSource.Count];
        var unique = new Dictionary<string, int>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < bones.Length; index++)
        {
            var bone = bonesSource[index] ??
                       throw Invalid(skeleton.Tree, "skeleton has a null bone");
            var boneName = ReadString(bone, "Name") ?? $"bone{index}";
            if (!unique.TryAdd(boneName, index))
            {
                ambiguous.Add(boneName);
            }

            var parent = RequiredMember(bone, "ParentIndex").ReadInt32();
            if (parent == index)
            {
                parent = -1;
            }

            if (parent < -1 || parent >= bones.Length)
            {
                throw Invalid(skeleton.Tree,
                    $"bone '{boneName}' has parent {parent} of {bones.Length}");
            }

            var transform = ReadTransform(RequiredMember(bone, "Transform"));
            var storedInverse = ReadMatrix(RequiredMember(bone, "InverseWorldTransform"));
            bones[index] = new BoneData(boneName, parent, transform, storedInverse);
        }

        foreach (var name in ambiguous)
        {
            unique.Remove(name);
        }

        var world = new Matrix4x4[bones.Length];
        var legacyWorld = new Matrix4x4[bones.Length];
        var state = new byte[bones.Length];
        for (var index = 0; index < bones.Length; index++)
        {
            ComputeWorld(index);
        }

        var inverse = new Matrix4x4[bones.Length];
        var legacyInverse = new Matrix4x4[bones.Length];
        var unresolvedInverse = new bool[bones.Length];
        for (var index = 0; index < bones.Length; index++)
        {
            if (!TryResolveInverseBind(legacyWorld[index], bones[index].StoredInverse, out legacyInverse[index]))
            {
                throw Invalid(skeleton.Tree, $"bone '{bones[index].Name}' has a singular or non-affine legacy export bind matrix");
            }
            if (!TryResolveInverseBind(world[index], bones[index].StoredInverse, out inverse[index]))
            {
                if (!SceneAffineTransform.IsFiniteAffine(world[index]))
                    throw Invalid(skeleton.Tree, $"bone '{bones[index].Name}' has a non-affine bind matrix");
                // Historical diagonal export may remain usable when the original bind has no inverse.
                // AppendSkeleton records this substitution and disables native admission before publication.
                inverse[index] = legacyInverse[index];
                unresolvedInverse[index] = true;
            }
        }

        return new SkeletonData(
            ReadString(skeleton, "Name") ?? "skeleton", bones, world, inverse, legacyWorld, legacyInverse, unresolvedInverse, unique);

        Matrix4x4 ComputeWorld(int index)
        {
            if (state[index] == 2)
            {
                return world[index];
            }

            if (state[index] == 1)
            {
                throw Invalid(skeleton.Tree, "skeleton parent indices form a cycle");
            }

            var transform = bones[index].Transform;
            var legacyLocal = GrannyBindCompatibility.ScaleShear(transform.ScaleShear) *
                Matrix4x4.CreateFromQuaternion(transform.Rotation) * Matrix4x4.CreateTranslation(transform.Translation);
            if (bones[index].Parent >= 0)
            {
                // Only parent traversal can re-enter this bone; roots transition directly to complete.
                state[index] = 1;
                world[index] = transform.Matrix * ComputeWorld(bones[index].Parent);
                legacyWorld[index] = legacyLocal * legacyWorld[bones[index].Parent];
            }
            else
            {
                world[index] = transform.Matrix;
                legacyWorld[index] = legacyLocal;
            }
            state[index] = 2;
            return world[index];
        }
    }

    /// <summary>Retains a valid authored inverse or rebuilds it from the actual affine bone world transform.</summary>
    /// <param name="world">Composed bind transform from the bone's explicit local transforms.</param>
    /// <param name="stored">Authored inverse candidate, retained only when exactly affine and consistent with the bind.</param>
    /// <param name="inverse">The accepted or structurally computed affine inverse.</param>
    /// <returns>False when the actual bind is invalid, singular or cannot produce a finite inverse.</returns>
    /// <remarks>The existing inverse-consistency tolerance is unchanged. It never authorizes erasing
    /// projective terms: an invalid stored candidate takes the existing rebuild path from the valid world.</remarks>
    internal static bool TryResolveInverseBind(Matrix4x4 world, Matrix4x4 stored, out Matrix4x4 inverse)
    {
        inverse = default;
        if (!SceneAffineTransform.IsFiniteAffine(world)) return false;
        if (SceneAffineTransform.IsFiniteAffine(stored) && ApproximatelyIdentity(world * stored))
        {
            inverse = stored;
            return true;
        }
        return SceneAffineTransform.TryInvert(world, out inverse);
    }

    private static SkeletonNodes AppendSkeleton(
        BuildContext context, SkeletonData skeleton, string modelName)
    {
        var document = context.Document;
        var animated = new int[skeleton.Bones.Length];
        var joints = new int[skeleton.Bones.Length];
        for (var index = 0; index < skeleton.Bones.Length; index++)
        {
            var bone = skeleton.Bones[index];
            animated[index] = document.Nodes.Count;
            var animatedMatrix = Matrix4x4.CreateFromQuaternion(bone.Transform.Rotation) *
                                 Matrix4x4.CreateTranslation(bone.Transform.Translation);
            document.Nodes.Add(new ModelNode
            {
                Name = context.NodeName(bone.Name),
                Transform = animatedMatrix,
                LocalTrs = new ModelTrs(
                    bone.Transform.Translation, bone.Transform.Rotation, Vector3.One)
            });
        }

        for (var index = 0; index < skeleton.Bones.Length; index++)
        {
            joints[index] = document.Nodes.Count;
            var scaleShear = skeleton.Bones[index].Transform.ScaleShear;
            var legacyScaleShear = GrannyBindCompatibility.ScaleShear(scaleShear);
            document.Nodes.Add(new ModelNode
            {
                Name = context.NodeName($"{skeleton.Bones[index].Name}_scaleShear"),
                Transform = scaleShear,
                LegacyExportTransform = legacyScaleShear != scaleShear ? legacyScaleShear : null
            });
            document.Nodes[animated[index]].ChildNodeIndices.Add(joints[index]);
            if (skeleton.UnresolvedInverse[index])
                GrannyBindCompatibility.RecordUnresolvedBind(document, joints[index], index, skeleton.Bones[index].Name,
                    skeleton.World[index], skeleton.LegacyWorld[index], skeleton.LegacyInverse[index]);
        }

        var roots = new List<int>();
        for (var index = 0; index < skeleton.Bones.Length; index++)
        {
            var parent = skeleton.Bones[index].Parent;
            if (parent >= 0)
            {
                document.Nodes[joints[parent]].ChildNodeIndices.Add(animated[index]);
            }
            else
            {
                roots.Add(animated[index]);
            }
        }

        var skinIndex = document.Skins.Count;
        document.Skins.Add(new ModelSkin
        {
            Name = string.IsNullOrWhiteSpace(skeleton.Name) ? $"{modelName}_skeleton" : skeleton.Name,
            JointNodeIndices = joints,
            InverseBindMatrices = skeleton.Inverse,
            LegacyExportInverseBindMatrices = skeleton.LegacyInverse.SequenceEqual(skeleton.Inverse)
                ? null : skeleton.LegacyInverse,
            SkeletonRootNodeIndex = roots.Count == 1 ? roots[0] : null
        });
        return new SkeletonNodes(
            skinIndex,
            roots,
            animated,
            joints,
            skeleton.UniqueNames);
    }

    /// <summary>
    ///     Maps one explicitly supplied animation tree by the identities Granny records: a track-group
    ///     name selects the skeleton, and each transform-track name selects one exact, unique bone.
    ///     Translation and rotation target the animated parent node; full scale/shear matrices target
    ///     its skin-joint child. Sparse and unmatched tracks are valid and no ordinal fallback is
    ///     attempted.
    /// </summary>
    /// <param name="context">The owned model construction and source animation context.</param>
    /// <param name="skeleton">Exact bind components and source bone identities.</param>
    /// <param name="skeletonNodes">Stable animated and scale/shear node indices.</param>
    /// <param name="modelInitialPlacement">The exact outer placement retained for native playback.</param>
    /// <param name="legacyModelPlacement">The historical outer placement used only by compatibility export.</param>
    private static void AttachAnimations(
        BuildContext context,
        SkeletonData skeleton,
        SkeletonNodes skeletonNodes,
        Matrix4x4 modelInitialPlacement,
        Matrix4x4 legacyModelPlacement)
    {
        foreach (var sourceClip in context.SourceAnimations)
        {
            var trackNames = new HashSet<string>(StringComparer.Ordinal);
            var splitNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var matchingGroup in sourceClip.TrackGroups.Where(group =>
                string.Equals(group.Name, skeleton.Name, StringComparison.Ordinal)))
                foreach (var track in matchingGroup.TransformTracks)
                    if (track.Name is { } name && !trackNames.Add(name)) splitNames.Add(name);
            foreach (var group in sourceClip.TrackGroups)
            {
                if (!string.Equals(group.Name, skeleton.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var sourceTrack in group.TransformTracks)
                {
                    if (sourceTrack.Name is not { } boneName ||
                        !skeletonNodes.BoneIndicesByExactName.TryGetValue(boneName, out var bone) ||
                        (uint)bone >= (uint)skeletonNodes.AnimatedBoneNodeIndices.Length)
                    {
                        continue;
                    }

                    var node = skeletonNodes.AnimatedBoneNodeIndices[bone];
                    var matrixNode = skeletonNodes.SkinJointNodeIndices[bone];
                    var hasTranslation = !sourceTrack.PositionCurve.IsEmpty;
                    var hasRotation = !sourceTrack.OrientationCurve.IsEmpty;
                    var hasScaleShear = !sourceTrack.ScaleShearCurve.IsEmpty;
                    var isRoot = skeleton.Bones[bone].Parent < 0;
                    if (!hasTranslation && !hasRotation && !hasScaleShear && !isRoot)
                    {
                        continue;
                    }

                    var times = hasTranslation || hasRotation || isRoot
                        ? context.SampleTimes(sourceClip)
                        : null;
                    var translations = hasTranslation
                        ? SampleTranslations(
                            sourceTrack.PositionCurve, times!, sourceClip.Duration)
                        : null;
                    var rotations = hasRotation
                        ? SampleRotations(
                            sourceTrack.OrientationCurve, times!, sourceClip.Duration)
                        : null;

                    ModelBoneTrack? legacyTrack = null;
                    SceneTransformBasis? basis = null;
                    string? legacyError = null;
                    var separateLegacy = false;
                    if (isRoot)
                    {
                        var rootTimes = times!;
                        var rootTranslations = translations ?? Repeat(
                            skeleton.Bones[bone].Transform.Translation, rootTimes.Length);
                        var rootRotations = rotations ?? Repeat(
                            skeleton.Bones[bone].Transform.Rotation, rootTimes.Length);
                        var projectedTranslations = (Vector3[])rootTranslations.Clone();
                        var projectedRotations = (Quaternion[])rootRotations.Clone();
                        try
                        {
                            RebaseRootTrack(context.Tree, sourceClip, group.InitialPlacement,
                                legacyModelPlacement, projectedTranslations, projectedRotations);
                        }
                        catch (InvalidDataException exception)
                        {
                            // Preserve the old export error without preventing a representable native scene.
                            legacyError = exception.Message;
                        }
                        var legacyHasTranslation = hasTranslation || projectedTranslations.Any(value =>
                            !Approximately(value, skeleton.Bones[bone].Transform.Translation));
                        var legacyHasRotation = hasRotation || projectedRotations.Any(value =>
                            !Approximately(value, skeleton.Bones[bone].Transform.Rotation));
                        if (legacyError is null && (legacyHasTranslation || legacyHasRotation))
                            legacyTrack = new ModelBoneTrack(node, rootTimes,
                                legacyHasTranslation ? projectedTranslations : null,
                                legacyHasRotation ? projectedRotations : null, null);

                        var splitRoot = splitNames.Contains(boneName);
                        var hasCorrection = TryRootPlacementCorrection(group.InitialPlacement, modelInitialPlacement, out var correction);
                        separateLegacy = legacyError is not null || modelInitialPlacement != legacyModelPlacement || splitRoot ||
                            !hasCorrection || !IsRigidCorrection(correction);
                        if (separateLegacy)
                        {
                            if (!hasCorrection)
                            {
                                if (legacyError is not null) throw Invalid(sourceClip, legacyError);
                                context.Document.RequiresLegacyBindExport = true;
                                const string limitation = "A Granny root placement has no usable affine correction; only its historical projected animation can be exported.";
                                if (!context.Document.NativePreviewLimitations.Contains(limitation))
                                    context.Document.NativePreviewLimitations.Add(limitation);
                                correction = Matrix4x4.Identity;
                                translations = legacyTrack?.Translations?.ToArray();
                                rotations = legacyTrack?.Rotations?.ToArray();
                                hasTranslation = translations is not null;
                                hasRotation = rotations is not null;
                            }
                            // Apply once after all root components have been sampled, retaining quaternion interpolation.
                            basis = new SceneTransformBasis(node, correction);
                        }
                        else
                        {
                            hasTranslation = legacyHasTranslation;
                            hasRotation = legacyHasRotation;
                            translations = legacyTrack?.Translations?.ToArray();
                            rotations = legacyTrack?.Rotations?.ToArray();
                        }
                    }

                    if (!hasTranslation && !hasRotation && !hasScaleShear && basis is null)
                    {
                        continue;
                    }

                    var animation = context.GetAnimation(sourceClip);
                    if (basis is not null)
                    {
                        var existing = animation.TransformBases.Find(value => value.NodeIndex == node);
                        if (existing is not null && existing.PostTransform != basis.PostTransform)
                            throw Invalid(sourceClip, $"animation '{animation.Name}' has conflicting placement bases for node {node}");
                        if (existing is null) animation.TransformBases.Add(basis);
                    }
                    if (hasTranslation)
                    {
                        EnsureChannelIsUnique(
                            sourceTrack.PositionCurve, animation, node, true);
                    }

                    if (hasRotation)
                    {
                        EnsureChannelIsUnique(
                            sourceTrack.OrientationCurve, animation, node, false);
                    }

                    ModelBoneTrack? nativeTrack = null;
                    if (hasTranslation || hasRotation)
                        nativeTrack = new ModelBoneTrack(
                            node,
                            times!,
                            hasTranslation ? translations : null,
                            hasRotation ? rotations : null,
                            null);
                    AppendAnimationTrack(animation, nativeTrack, separateLegacy ? legacyTrack : nativeTrack,
                        separateLegacy, legacyError);

                    if (hasScaleShear)
                    {
                        EnsureMatrixChannelIsUnique(
                            sourceTrack.ScaleShearCurve, animation, matrixNode);
                        animation.MatrixTracks.Add(BuildMatrixTrack(
                            sourceClip,
                            sourceTrack.ScaleShearCurve,
                            matrixNode));
                    }
                }
            }
        }
    }

    /// <summary>Solves a root's group-to-model affine correction, including equal singular placements.</summary>
    /// <param name="group">The authored animation group placement.</param>
    /// <param name="model">The exact model placement already present as an outer node.</param>
    /// <param name="correction">The finite post-transform on success; ignored when no usable inverse exists.</param>
    /// <returns>Whether exact affine rebasing is representable.</returns>
    private static bool TryRootPlacementCorrection(Matrix4x4 group, Matrix4x4 model, out Matrix4x4 correction)
    {
        correction = Matrix4x4.Identity;
        if (group == model) return true;
        if (!SceneAffineTransform.TryInvert(model, out var inverse)) return false;
        correction = group * inverse;
        return SceneAffineTransform.IsFiniteAffine(correction);
    }

    /// <summary>Keeps the existing per-property blend path only for proper rigid placement corrections.</summary>
    /// <param name="matrix">The finite affine post-transform.</param>
    /// <returns>Whether orthonormality holds within Float32 rotation roundoff, without the legacy scale tolerance.</returns>
    private static bool IsRigidCorrection(Matrix4x4 matrix)
    {
        const float tolerance = 1e-6f;
        var x = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var y = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        var z = new Vector3(matrix.M31, matrix.M32, matrix.M33);
        return MathF.Abs(x.LengthSquared() - 1) <= tolerance &&
            MathF.Abs(y.LengthSquared() - 1) <= tolerance && MathF.Abs(z.LengthSquared() - 1) <= tolerance &&
            MathF.Abs(Vector3.Dot(x, y)) <= tolerance && MathF.Abs(Vector3.Dot(x, z)) <= tolerance &&
            MathF.Abs(Vector3.Dot(y, z)) <= tolerance && Vector3.Dot(Vector3.Cross(x, y), z) > 0;
    }

    /// <summary>Appends canonical channels and lazily retains the historical export channel list.</summary>
    /// <param name="animation">The owned destination clip.</param>
    /// <param name="native">The exact channels, or no animated components for a basis-only track.</param>
    /// <param name="legacy">The historical projected channels, or no channels.</param>
    /// <param name="separateLegacy">Whether native sampling and historical export require separate representations.</param>
    /// <param name="legacyError">An existing projection failure deferred to compatibility export.</param>
    private static void AppendAnimationTrack(ModelSkeletalAnimation animation, ModelBoneTrack? native,
        ModelBoneTrack? legacy, bool separateLegacy, string? legacyError)
    {
        if (separateLegacy) animation.LegacyExportTracks ??= [.. animation.Tracks];
        animation.LegacyExportError ??= legacyError;
        if (native is not null) animation.Tracks.Add(native);
        if (animation.LegacyExportTracks is not { } tracks || legacy is null) return;
        if (tracks.Any(track => track.NodeIndex == legacy.NodeIndex &&
            (track.Translations is not null && legacy.Translations is not null ||
             track.Rotations is not null && legacy.Rotations is not null)))
            animation.LegacyExportError ??= $"Animation '{animation.Name}' has duplicate historical root channels for node {legacy.NodeIndex}.";
        tracks.Add(legacy);
    }

    private static Vector3[] SampleTranslations(
        Gr2AnimationCurve curve, float[] times, float duration)
    {
        var values = new Vector3[times.Length];
        Span<float> sample = stackalloc float[3];
        for (var index = 0; index < values.Length; index++)
        {
            if (!curve.TryEvaluate(times[index], sample, duration: duration))
            {
                throw Invalid(curve, "non-empty position curve did not evaluate");
            }

            values[index] = new Vector3(sample[0], sample[1], sample[2]);
        }

        return values;
    }

    private static Quaternion[] SampleRotations(
        Gr2AnimationCurve curve, float[] times, float duration)
    {
        var values = new Quaternion[times.Length];
        Span<float> sample = stackalloc float[4];
        for (var index = 0; index < values.Length; index++)
        {
            if (!curve.TryEvaluate(times[index], sample, duration: duration))
            {
                throw Invalid(curve, "non-empty orientation curve did not evaluate");
            }

            var rotation = new Quaternion(sample[0], sample[1], sample[2], sample[3]);
            var lengthSquared = rotation.LengthSquared();
            if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-12f)
            {
                throw Invalid(
                    curve, "orientation curve evaluated to a zero or non-finite quaternion");
            }

            rotation = Quaternion.Normalize(rotation);
            if (index > 0 && Quaternion.Dot(values[index - 1], rotation) < 0)
            {
                rotation = new Quaternion(-rotation.X, -rotation.Y, -rotation.Z, -rotation.W);
            }

            values[index] = rotation;
        }

        return values;
    }

    /// <summary>Retains original scale/shear controls and the degree-specific endpoint policy without resampling or decomposition.</summary>
    /// <param name="clip">The original animation carrying the quadratic terminal-knot interval.</param>
    /// <param name="curve">The parsed nonempty nine-component scale/shear curve.</param>
    /// <param name="node">The exact raw-matrix child used by the model hierarchy.</param>
    /// <returns>The authored matrix controls, knots and interpolation state.</returns>
    /// <exception cref="InvalidDataException">The curve has an unsupported degree, is empty or has the wrong dimension.</exception>
    internal static ModelMatrixTrack BuildMatrixTrack(
        Gr2AnimationClip clip,
        Gr2AnimationCurve curve,
        int node)
    {
        var interpolation = curve.Degree switch
        {
            0 => ModelKeyframeInterpolation.StepNext,
            1 => ModelKeyframeInterpolation.Linear,
            2 => ModelKeyframeInterpolation.QuadraticGranny2,
            _ => throw Invalid(
                curve,
                $"animation '{clip.Name}' has a non-empty degree-{curve.Degree} " +
                "scale/shear curve that cannot be preserved as matrix keyframes")
        };

        if (curve.Dimension != 9 || curve.IsEmpty)
        {
            throw Invalid(
                curve,
                $"animation '{clip.Name}' has an invalid scale/shear matrix curve");
        }

        var times = curve.Knots.ToArray();
        var controls = curve.Controls;
        var matrices = new Matrix4x4[times.Length];
        for (var index = 0; index < matrices.Length; index++)
        {
            var control = controls.Slice(index * 9, 9);
            matrices[index] = new Matrix4x4(
                control[0], control[1], control[2], 0,
                control[3], control[4], control[5], 0,
                control[6], control[7], control[8], 0,
                0, 0, 0, 1);
        }

        return new ModelMatrixTrack(node, times, matrices, interpolation,
            interpolation == ModelKeyframeInterpolation.QuadraticGranny2 ? clip.Duration : 0);
    }

    private static T[] Repeat<T>(T value, int count)
    {
        var values = new T[count];
        Array.Fill(values, value);
        return values;
    }

    private static bool Approximately(Vector3 left, Vector3 right)
    {
        return Vector3.DistanceSquared(left, right) <= 1e-10f;
    }

    private static bool Approximately(Quaternion left, Quaternion right)
    {
        return 1f - MathF.Abs(Quaternion.Dot(left, right)) <= 1e-6f;
    }

    private static void RebaseRootTrack(
        Gr2TypeTree tree,
        Gr2AnimationClip clip,
        Matrix4x4 trackGroupInitialPlacement,
        Matrix4x4 modelInitialPlacement,
        Vector3[] translations,
        Quaternion[] rotations)
    {
        if (!Matrix4x4.Invert(modelInitialPlacement, out var inverseModelPlacement))
        {
            throw Invalid(
                tree,
                $"model placement is not invertible for animation '{clip.Name}'");
        }

        const float unitScaleTolerance = 5e-3f;
        for (var index = 0; index < translations.Length; index++)
        {
            var raw = Matrix4x4.CreateFromQuaternion(rotations[index]) *
                      Matrix4x4.CreateTranslation(translations[index]);
            var corrected = raw * trackGroupInitialPlacement * inverseModelPlacement;
            if (!IsFinite(corrected) ||
                !Matrix4x4.Decompose(corrected, out var scale, out var rotation, out var translation) ||
                !IsFinite(scale) || !IsFinite(rotation) || !IsFinite(translation) ||
                MathF.Abs(scale.X - 1) > unitScaleTolerance ||
                MathF.Abs(scale.Y - 1) > unitScaleTolerance ||
                MathF.Abs(scale.Z - 1) > unitScaleTolerance)
            {
                throw Invalid(
                    clip,
                    $"animation '{clip.Name}' root placement is not a finite rigid transform");
            }

            var lengthSquared = rotation.LengthSquared();
            if (lengthSquared <= 1e-12f)
            {
                throw Invalid(clip, $"animation '{clip.Name}' root rotation is zero length");
            }

            rotation = Quaternion.Normalize(rotation);
            if (index > 0 && Quaternion.Dot(rotations[index - 1], rotation) < 0)
            {
                rotation = new Quaternion(-rotation.X, -rotation.Y, -rotation.Z, -rotation.W);
            }

            translations[index] = translation;
            rotations[index] = rotation;
        }
    }

    private static void EnsureChannelIsUnique(
        Gr2AnimationCurve source,
        ModelSkeletalAnimation animation,
        int node,
        bool translation)
    {
        var duplicate = animation.Tracks.Any(track =>
            track.NodeIndex == node &&
            (translation ? track.Translations is not null : track.Rotations is not null));
        if (duplicate)
        {
            throw Invalid(
                source,
                $"animation '{animation.Name}' has more than one " +
                $"{(translation ? "translation" : "rotation")} channel for node {node}");
        }
    }

    private static void EnsureMatrixChannelIsUnique(
        Gr2AnimationCurve source, ModelSkeletalAnimation animation, int node)
    {
        if (animation.MatrixTracks.Any(track => track.NodeIndex == node))
        {
            throw Invalid(
                source,
                $"animation '{animation.Name}' has more than one matrix channel for node {node}");
        }
    }

    /// <summary>Reads finite raw transform components, optionally honoring placement presence flags.</summary>
    /// <param name="member">The reflected sixty-eight-byte transform.</param>
    /// <param name="respectFlags">Whether inactive components use their identity defaults.</param>
    /// <returns>The exact composed matrix and its original component representation.</returns>
    /// <exception cref="InvalidDataException">The layout or an active component is invalid.</exception>
    private static TransformData ReadTransform(Gr2ObjectMember member, bool respectFlags = false)
    {
        if (member.Definition.Type != Gr2MemberType.Transform || member.Definition.Size != 68)
        {
            throw Invalid(member.Owner.Tree,
                $"member '{member.Definition.Name}' is not a 68-byte transform");
        }

        var bytes = member.ReadRaw().Span;
        var flags = respectFlags ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : 7;
        var translation = (flags & 1) != 0 ? new Vector3(F32(bytes, 4), F32(bytes, 8), F32(bytes, 12)) : Vector3.Zero;
        var rawRotation = (flags & 2) != 0 ? new Quaternion(
            F32(bytes, 16), F32(bytes, 20), F32(bytes, 24), F32(bytes, 28)) : Quaternion.Identity;
        var scaleShear = (flags & 4) != 0 ? new Matrix4x4(
            F32(bytes, 32), F32(bytes, 36), F32(bytes, 40), 0,
            F32(bytes, 44), F32(bytes, 48), F32(bytes, 52), 0,
            F32(bytes, 56), F32(bytes, 60), F32(bytes, 64), 0,
            0, 0, 0, 1) : Matrix4x4.Identity;
        if (!IsFinite(translation) || !IsFinite(rawRotation) || !IsFinite(scaleShear))
        {
            throw Invalid(member.Owner.Tree, $"transform '{member.Definition.Name}' is non-finite");
        }

        var rotation = NormalizeOrIdentity(rawRotation);
        var matrix = scaleShear * Matrix4x4.CreateFromQuaternion(rotation) *
                     Matrix4x4.CreateTranslation(translation);
        return new TransformData(translation, rotation, scaleShear, matrix);
    }

    private static Matrix4x4 ReadMatrix(Gr2ObjectMember member)
    {
        if (member.Definition.Type != Gr2MemberType.Real32 ||
            member.Definition.ElementCount != 16)
        {
            throw Invalid(member.Owner.Tree,
                $"member '{member.Definition.Name}' is not a 16-float matrix");
        }

        var value = new float[16];
        for (var index = 0; index < value.Length; index++)
        {
            value[index] = member.ReadSingle(index);
        }

        return new Matrix4x4(
            value[0], value[1], value[2], value[3],
            value[4], value[5], value[6], value[7],
            value[8], value[9], value[10], value[11],
            value[12], value[13], value[14], value[15]);
    }

    private static Gr2TypeMember RequireVertexMember(
        Gr2TypeDefinition type, string name, Gr2MemberType memberType, int count)
    {
        var member = FindTypeMember(type, name);
        if (member is null || member.Type != memberType || member.ElementCount != count ||
            member.ObjectOffset < 0 || member.Size > type.Size - member.ObjectOffset)
        {
            throw new InvalidDataException(
                $"Vertex type {type.Address} has invalid {name} layout.");
        }

        return member;
    }

    private static Gr2TypeMember AssertSingleScalar(
        Gr2TypeDefinition type, string meshName, string description)
    {
        if (type.Members.Count != 1 || type.Members[0].ObjectOffset != 0 ||
            type.Members[0].ElementCount != 1 || type.Members[0].Size != type.Size)
        {
            throw new InvalidDataException(
                $"Mesh '{meshName}' has a non-scalar {description} element type.");
        }

        return type.Members[0];
    }

    private static Vector3 ReadVector3(ReadOnlySpan<byte> row, Gr2TypeMember member)
    {
        return new Vector3(
            ReadScalar(row, member, 0), ReadScalar(row, member, 1), ReadScalar(row, member, 2));
    }

    private static Vector2 ReadVector2(ReadOnlySpan<byte> row, Gr2TypeMember member)
    {
        return new Vector2(
            ReadScalar(row, member, 0), ReadScalar(row, member, 1));
    }

    internal static float ReadScalar(
        ReadOnlySpan<byte> row, Gr2TypeMember member, int elementIndex)
    {
        if ((uint)elementIndex >= (uint)member.ElementCount)
        {
            throw new ArgumentOutOfRangeException(nameof(elementIndex));
        }

        var offset = checked(member.ObjectOffset + elementIndex * member.UnitSize);
        if (offset < 0 || member.UnitSize > row.Length - offset)
        {
            throw new InvalidDataException("A scalar lies outside its containing row.");
        }

        return member.Type switch
        {
            Gr2MemberType.Real32 => F32(row, offset),
            Gr2MemberType.Real16 => (float)BitConverter.UInt16BitsToHalf(
                BinaryPrimitives.ReadUInt16LittleEndian(row[offset..])),
            Gr2MemberType.Int8 => (sbyte)row[offset],
            Gr2MemberType.UInt8 => row[offset],
            Gr2MemberType.BinormalInt8 => MathF.Max(-1, (sbyte)row[offset] / 127f),
            Gr2MemberType.NormalUInt8 => row[offset] / 255f,
            Gr2MemberType.Int16 => BinaryPrimitives.ReadInt16LittleEndian(row[offset..]),
            Gr2MemberType.UInt16 => BinaryPrimitives.ReadUInt16LittleEndian(row[offset..]),
            Gr2MemberType.BinormalInt16 => MathF.Max(
                -1, BinaryPrimitives.ReadInt16LittleEndian(row[offset..]) / 32767f),
            Gr2MemberType.NormalUInt16 =>
                BinaryPrimitives.ReadUInt16LittleEndian(row[offset..]) / 65535f,
            Gr2MemberType.Int32 => BinaryPrimitives.ReadInt32LittleEndian(row[offset..]),
            Gr2MemberType.UInt32 => BinaryPrimitives.ReadUInt32LittleEndian(row[offset..]),
            _ => throw new InvalidDataException($"{member.Type} is not a numeric scalar.")
        };
    }

    private static Gr2ObjectMember RequiredMember(Gr2Object value, string name)
    {
        return FindMember(value, name) ?? throw Invalid(value.Tree,
            $"type {value.Type.Address} has no '{name}' member");
    }

    private static Gr2ObjectMember? FindMember(Gr2Object value, string name)
    {
        for (var index = 0; index < value.Type.Members.Count; index++)
        {
            if (string.Equals(value.Type.Members[index].Name, name, StringComparison.Ordinal))
            {
                return value.Members[index];
            }
        }

        return null;
    }

    private static Gr2TypeMember? FindTypeMember(Gr2TypeDefinition type, string name)
    {
        return type.Members.FirstOrDefault(member =>
            string.Equals(member.Name, name, StringComparison.Ordinal));
    }

    private static Gr2Object? ReadObject(Gr2Object value, string name)
    {
        return FindMember(value, name)?.ReadObject();
    }

    private static string? ReadString(Gr2Object value, string name)
    {
        return FindMember(value, name)?.ReadString();
    }

    private static Quaternion NormalizeOrIdentity(Quaternion value)
    {
        return IsFinite(value) && value.LengthSquared() > 1e-12f
            ? Quaternion.Normalize(value)
            : Quaternion.Identity;
    }

    private static bool ApproximatelyIdentity(Matrix4x4 matrix)
    {
        const float tolerance = 2e-3f;
        var expected = Matrix4x4.Identity;
        return MathF.Abs(matrix.M11 - expected.M11) <= tolerance &&
               MathF.Abs(matrix.M12) <= tolerance && MathF.Abs(matrix.M13) <= tolerance &&
               MathF.Abs(matrix.M14) <= tolerance && MathF.Abs(matrix.M21) <= tolerance &&
               MathF.Abs(matrix.M22 - expected.M22) <= tolerance &&
               MathF.Abs(matrix.M23) <= tolerance && MathF.Abs(matrix.M24) <= tolerance &&
               MathF.Abs(matrix.M31) <= tolerance && MathF.Abs(matrix.M32) <= tolerance &&
               MathF.Abs(matrix.M33 - expected.M33) <= tolerance &&
               MathF.Abs(matrix.M34) <= tolerance && MathF.Abs(matrix.M41) <= tolerance &&
               MathF.Abs(matrix.M42) <= tolerance && MathF.Abs(matrix.M43) <= tolerance &&
               MathF.Abs(matrix.M44 - expected.M44) <= tolerance;
    }

    private static bool IsFinite(Vector2 value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y);
    }

    private static bool IsFinite(Vector3 value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }

    private static bool IsFinite(Quaternion value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) &&
               float.IsFinite(value.Z) && float.IsFinite(value.W);
    }

    private static bool IsFinite(Matrix4x4 value)
    {
        return float.IsFinite(value.M11) && float.IsFinite(value.M12) &&
               float.IsFinite(value.M13) && float.IsFinite(value.M14) &&
               float.IsFinite(value.M21) && float.IsFinite(value.M22) &&
               float.IsFinite(value.M23) && float.IsFinite(value.M24) &&
               float.IsFinite(value.M31) && float.IsFinite(value.M32) &&
               float.IsFinite(value.M33) && float.IsFinite(value.M34) &&
               float.IsFinite(value.M41) && float.IsFinite(value.M42) &&
               float.IsFinite(value.M43) && float.IsFinite(value.M44);
    }

    private static float F32(ReadOnlySpan<byte> bytes, int offset)
    {
        return BinaryPrimitives.ReadSingleLittleEndian(bytes[offset..]);
    }

    private static void SetComponent(ref Vector4 vector, int index, float value)
    {
        switch (index)
        {
            case 0: vector.X = value; break;
            case 1: vector.Y = value; break;
            case 2: vector.Z = value; break;
            case 3: vector.W = value; break;
        }
    }

    private static InvalidDataException Invalid(Gr2TypeTree tree, string detail)
    {
        return new InvalidDataException($"{tree.File.Container.Name}: {detail}.");
    }

    private static InvalidDataException Invalid(Gr2AnimationClip source, string detail)
    {
        return new InvalidDataException($"{source.Source}: {detail}.");
    }

    private static InvalidDataException Invalid(Gr2AnimationCurve source, string detail)
    {
        return new InvalidDataException($"{source.Source}: {detail}.");
    }

    private sealed class BuildContext(
        Gr2TypeTree tree,
        LegacyModelDocument document,
        Func<string, ModelTexture?>? externalTexture,
        Func<Gr2Object, string, ModelTexture?>? proprietaryTexture,
        IReadOnlyList<Gr2AnimationClip>? sourceAnimations, CancellationToken cancellationToken)
    {
        private const int MaximumAnimationIntervals = 1_000_000;
        private readonly HashSet<string> animationNames = new(StringComparer.Ordinal);

        private readonly Dictionary<Gr2AnimationClip, ModelSkeletalAnimation> animations = [];
        private readonly Dictionary<Gr2AnimationClip, float[]> animationTimes = [];
        private readonly Dictionary<Gr2Address, int> materials = [];
        private readonly Dictionary<Gr2Address, Gr2Object?> materialTextures = [];
        private readonly HashSet<string> nodeNames = new(StringComparer.Ordinal);
        private readonly Dictionary<Gr2Address, int?> textures = [];

        public Gr2TypeTree Tree { get; } = tree;

        public LegacyModelDocument Document { get; } = document;

        public IReadOnlyList<Gr2AnimationClip> SourceAnimations { get; } =
            sourceAnimations ?? [];

        public ModelSkeletalAnimation GetAnimation(Gr2AnimationClip source)
        {
            if (animations.TryGetValue(source, out var cached))
            {
                return cached;
            }

            var animation = new ModelSkeletalAnimation
            {
                Name = AnimationName(source.Name),
                Duration = source.Duration
            };
            animations.Add(source, animation);
            Document.SkeletalAnimations.Add(animation);
            return animation;
        }

        public float[] SampleTimes(Gr2AnimationClip source)
        {
            if (animationTimes.TryGetValue(source, out var cached))
            {
                return cached;
            }

            if (source.Duration == 0)
            {
                cached = [0f];
            }
            else
            {
                var intervalsDouble = Math.Ceiling((double)source.Duration / source.TimeStep);
                if (intervalsDouble > MaximumAnimationIntervals)
                {
                    throw Invalid(
                        source,
                        $"animation '{source.Name}' requires {intervalsDouble:N0} samples");
                }

                var intervals = checked((int)intervalsDouble);
                var times = new List<float>(intervals + 1) { 0f };
                for (var index = 1; index < intervals; index++)
                {
                    var time = (float)(index * (double)source.TimeStep);
                    if (time > times[^1] && time < source.Duration)
                    {
                        times.Add(time);
                    }
                }

                if (source.Duration > times[^1])
                {
                    times.Add(source.Duration);
                }

                cached = [.. times];
            }

            animationTimes.Add(source, cached);
            return cached;
        }

        private string AnimationName(string? requested)
        {
            var stem = string.IsNullOrWhiteSpace(requested)
                ? "animation"
                : GrannyTextureLibrary.SourceStem(requested);
            if (string.IsNullOrWhiteSpace(stem))
            {
                stem = "animation";
            }

            if (animationNames.Add(stem))
            {
                return stem;
            }

            for (var suffix = 2; suffix < int.MaxValue; suffix++)
            {
                var candidate = $"{stem}_{suffix}";
                if (animationNames.Add(candidate))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException(
                $"Could not allocate a unique animation name for {stem}.");
        }

        public string NodeName(string requested)
        {
            var stem = string.IsNullOrWhiteSpace(requested) ? "node" : requested;
            if (nodeNames.Add(stem))
            {
                return stem;
            }

            for (var suffix = 2; suffix < int.MaxValue; suffix++)
            {
                var candidate = $"{stem}_{suffix}";
                if (nodeNames.Add(candidate))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException($"Could not allocate a unique node name for {stem}.");
        }

        public int MaterialIndex(Gr2Object material)
        {
            if (materials.TryGetValue(material.Address, out var cached))
            {
                return cached;
            }

            var textureObject = ResolveTextureObject(material, []);
            var textureIndex = textureObject is null ? null : TextureIndex(textureObject);
            var materialName = ReadString(material, "Name");
            if (string.IsNullOrWhiteSpace(materialName))
            {
                materialName = $"material{materials.Count}";
            }

            var render = new RenderMaterial
            {
                Name = materialName,
                TextureIndex = textureIndex,
                DoubleSided = true,
                Unlit = true
            };
            if (textureIndex is { } index)
            {
                var texture = Document.Textures[index];
                if (texture.HasSoftAlpha)
                {
                    render.AlphaMode = ModelAlphaMode.Blend;
                }
                else if (texture.HasTransparency)
                {
                    render.AlphaMode = ModelAlphaMode.Mask;
                }
                else
                {
                    render.AlphaMode = ModelAlphaMode.Opaque;
                }
            }

            var result = Document.Materials.Count;
            Document.Materials.Add(render);
            materials.Add(material.Address, result);
            return result;
        }

        /// <summary>Resolves a texture once by its exact reflected address and records unsupported source encodings.</summary>
        /// <param name="textureObject">The material's embedded texture, including its original source name.</param>
        /// <returns>The decoded texture index, or null with a diagnostic when no decoder or companion is available.</returns>
        /// <exception cref="InvalidDataException">A supported encoding contains malformed data.</exception>
        private int? TextureIndex(Gr2Object textureObject)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (textures.TryGetValue(textureObject.Address, out var cached))
            {
                return cached;
            }

            var ordinal = textures.Count;
            var fallback = $"texture{ordinal}";
            var sourceName = ReadString(textureObject, "FromFileName");
            var decoded = !string.IsNullOrWhiteSpace(sourceName)
                ? externalTexture?.Invoke(sourceName)
                : null;
            decoded ??= proprietaryTexture?.Invoke(textureObject, fallback);
            decoded ??= Gr2TextureDecoder.Decode(textureObject, fallback, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            int? result = null;
            if (decoded is not null)
            {
                result = Document.Textures.Count;
                Document.Textures.Add(decoded);
            }
            else
            {
                object subformat = DocumentText.Resource("SceneDiagnostics.Unknown");
                if (FindMember(textureObject, "SubFormat") is { } member) subformat = member.ReadInt32();
                Document.Diagnostics.Add(new SceneDiagnostic("granny.texture.unsupported-encoding",
                    DocumentText.Resource("SceneDiagnostics.TextureUnavailable",
                        DocumentText.Raw(string.IsNullOrWhiteSpace(sourceName) ? fallback : sourceName),
                        DocumentText.Resource("SceneDiagnostics.Encoding", DocumentText.Raw("Granny 2"),
                            textureObject["Encoding"].ReadInt32(), subformat))));
            }

            textures.Add(textureObject.Address, result);
            return result;
        }

        private Gr2Object? ResolveTextureObject(
            Gr2Object material, HashSet<Gr2Address> active)
        {
            if (materialTextures.TryGetValue(material.Address, out var cached))
            {
                return cached;
            }

            if (!active.Add(material.Address))
            {
                return null;
            }

            try
            {
                var direct = ReadObject(material, "Texture");
                if (direct is not null)
                {
                    materialTextures[material.Address] = direct;
                    return direct;
                }

                var mapsMember = FindMember(material, "Maps");
                if (mapsMember is null)
                {
                    return null;
                }

                var maps = mapsMember.ReadObjects();
                for (var index = 0; index < maps.Count; index++)
                {
                    var mapBinding = maps[index];
                    var usage = mapBinding is null ? null : ReadString(mapBinding, "Usage");
                    var baseColor = string.Equals(
                                        usage, "Diffuse Color", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(usage, "color", StringComparison.OrdinalIgnoreCase);
                    if (mapBinding is null || !baseColor ||
                        ReadObject(mapBinding, "Map") is not { } nested)
                    {
                        continue;
                    }

                    var found = ResolveTextureObject(nested, active);
                    if (found is not null)
                    {
                        materialTextures[material.Address] = found;
                        return found;
                    }
                }

                return null;
            }
            finally
            {
                active.Remove(material.Address);
            }
        }
    }

    private sealed record BuiltMesh(ModelMesh Mesh, bool RequiresSkin, int? RigidBone);

    private sealed record SkeletonNodes(
        int SkinIndex,
        IReadOnlyList<int> RootNodes,
        int[] AnimatedBoneNodeIndices,
        int[] SkinJointNodeIndices,
        IReadOnlyDictionary<string, int> BoneIndicesByExactName);

    private sealed record SkeletonData(
        string Name,
        BoneData[] Bones,
        Matrix4x4[] World,
        Matrix4x4[] Inverse,
        Matrix4x4[] LegacyWorld,
        Matrix4x4[] LegacyInverse,
        bool[] UnresolvedInverse,
        Dictionary<string, int> UniqueNames);

    private sealed record BoneData(
        string Name,
        int Parent,
        TransformData Transform,
        Matrix4x4 StoredInverse);

    private sealed record TransformData(
        Vector3 Translation,
        Quaternion Rotation,
        Matrix4x4 ScaleShear,
        Matrix4x4 Matrix);
}
