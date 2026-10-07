using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Documents;
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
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

    /// <summary>Preserves legacy entry points through the same source-independent preparation used by native composition.</summary>
    /// <param name="tree">Borrowed parsed model objects.</param><param name="name">Document label.</param>
    /// <param name="resolveTexture">Existing external resolver.</param><param name="decodeProprietaryTexture">Existing proprietary decoder.</param>
    /// <param name="sourceAnimations">Optional selected semantic clips.</param><param name="sourceIdentity">Model identity.</param>
    /// <param name="animationSourceIdentity">Selected animation identity.</param><param name="cancellationToken">Preparation and copy lifetime.</param>
    /// <returns>The unchanged compatibility document, or null without drawable geometry.</returns>
    private static LegacyModelDocument? BuildCore(Gr2TypeTree tree, string name,
        Func<string, ModelTexture?>? resolveTexture, Func<Gr2Object, string, ModelTexture?>? decodeProprietaryTexture,
        IReadOnlyList<Gr2AnimationClip>? sourceAnimations, string? sourceIdentity = null,
        string? animationSourceIdentity = null, CancellationToken cancellationToken = default) =>
        PrepareModel(tree, name, resolveTexture, decodeProprietaryTexture, sourceAnimations, sourceIdentity,
            animationSourceIdentity, cancellationToken: cancellationToken)?.ToLegacyDocument(cancellationToken);

    /// <summary>Builds canonical instances while retaining explicit producer and supplied source identities.</summary>
    /// <param name="tree">Parsed model objects.</param>
    /// <param name="name">Document label.</param>
    /// <param name="resolveTexture">Optional external texture lookup.</param>
    /// <param name="decodeProprietaryTexture">Optional embedded texture decoder.</param>
    /// <param name="sourceAnimations">Optional explicitly selected semantic clips.</param>
    /// <param name="sourceIdentity">Exact model identity, when supplied by the owner.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity, when available.</param>
    /// <param name="cancellationToken">Cancellation between models and throughout embedded texture decoding.</param>
    /// <param name="materialProfile">Exact source-qualified texture selection, or null for generic reader behavior.</param>
    /// <returns>Owned prepared values without a document, or null without renderable geometry.</returns>
    /// <remarks>No type tree, address cache or decoder delegate survives in the returned preparation.</remarks>
    internal static Gr2PreparedModel? PrepareModel(
        Gr2TypeTree tree,
        string name,
        Func<string, ModelTexture?>? resolveTexture = null,
        Func<Gr2Object, string, ModelTexture?>? decodeProprietaryTexture = null,
        IReadOnlyList<Gr2AnimationClip>? sourceAnimations = null,
        string? sourceIdentity = null,
        string? animationSourceIdentity = null, Gr2MaterialTextureProfile? materialProfile = null,
        CancellationToken cancellationToken = default)
        => PrepareCore(tree, name, resolveTexture, decodeProprietaryTexture, sourceAnimations, sourceIdentity,
            animationSourceIdentity, null, materialProfile, cancellationToken);

    /// <summary>Prepares the same geometry, placements and animation while retaining undecoded material inputs.</summary>
    /// <param name="tree">Borrowed parsed objects.</param><param name="name">Document label.</param>
    /// <param name="resolveTexture">Borrowed external source-image resolver; no pixel decoding is requested.</param>
    /// <param name="sourceAnimations">Optional explicitly selected semantic clips.</param>
    /// <param name="sourceIdentity">Exact model identity.</param><param name="animationSourceIdentity">Exact animation identity.</param>
    /// <param name="cancellationToken">Cancels preparation and source-image copies before publication.</param>
    /// <param name="materialProfile">Exact source-qualified texture selection, or null for generic reader behavior.</param>
    /// <returns>Inspection-only owned preparation, or null without drawable geometry.</returns>
    /// <remarks>Referenced textures remain unresolved even when their encoded constituents are available.</remarks>
    internal static Gr2PreparedModel? InspectModel(Gr2TypeTree tree, string name,
        Func<string, IReadOnlyList<SceneImage>>? resolveTexture = null,
        IReadOnlyList<Gr2AnimationClip>? sourceAnimations = null, string? sourceIdentity = null,
        string? animationSourceIdentity = null, Gr2MaterialTextureProfile? materialProfile = null,
        CancellationToken cancellationToken = default)
        => PrepareCore(tree, name, null, null, sourceAnimations, sourceIdentity, animationSourceIdentity,
            new Gr2MaterialInspection(resolveTexture, sourceIdentity, cancellationToken), materialProfile, cancellationToken);

    /// <summary>Shares all model, rig, geometry and animation interpretation between material purposes.</summary>
    /// <param name="tree">Borrowed parsed model objects.</param><param name="name">Document label.</param>
    /// <param name="resolveTexture">Conversion-only external texture resolver.</param>
    /// <param name="decodeProprietaryTexture">Conversion-only proprietary decoder.</param>
    /// <param name="sourceAnimations">Explicit semantic clips.</param><param name="sourceIdentity">Model identity.</param>
    /// <param name="animationSourceIdentity">Animation identity.</param>
    /// <param name="inspection">Transient undecoded material owner, or null for unchanged conversion.</param>
    /// <param name="cancellationToken">Preparation lifetime.</param>
    /// <param name="materialProfile">Exact source-qualified material lookup; source owners establish its evidence.</param>
    /// <returns>Owned preparation without callbacks or source-tree references.</returns>
    private static Gr2PreparedModel? PrepareCore(Gr2TypeTree tree, string name,
        Func<string, ModelTexture?>? resolveTexture, Func<Gr2Object, string, ModelTexture?>? decodeProprietaryTexture,
        IReadOnlyList<Gr2AnimationClip>? sourceAnimations, string? sourceIdentity, string? animationSourceIdentity,
        Gr2MaterialInspection? inspection, Gr2MaterialTextureProfile? materialProfile, CancellationToken cancellationToken)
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

        var context = new BuildContext(
            tree, resolveTexture, decodeProprietaryTexture, sourceAnimations, inspection, materialProfile, cancellationToken);
        context.AdmitEntries(models.Count, "models");
        context.AdmitEntries(context.SourceAnimations.Count, "animations");
        context.ReserveGeometry(512L * models.Count);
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

        if (context.Meshes.Count == 0)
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
        context.Nodes.Add(yup);
        var scene = new ModelScene { Name = name };
        scene.RootNodeIndices.Add(context.Nodes.Count - 1);
        context.Scenes.Add(scene);
        context.CompleteWrap();
        cancellationToken.ThrowIfCancellationRequested();
        return new Gr2PreparedModel(name, sourceIdentity, animationSourceIdentity, context.Nodes, context.Skins,
            context.Meshes, context.Materials, context.Textures, context.Scenes, context.SkeletalAnimations,
            context.ExtrasJson, context.Diagnostics, context.RequiresLegacyBindExport, context.NativePreviewLimitations,
            inspection?.Images, inspection?.Materials, inspection?.NativeStates, context.UnresolvedMaterials,
            context.RetainedRigs);
    }

    /// <summary>Prepares one model's indexed placement, rigid attachments and optional skeleton through the existing rules.</summary>
    /// <param name="context">Transient source interpretation and owned output collections.</param>
    /// <param name="model">Borrowed reflected model instance.</param><param name="modelIndex">Original model ordinal.</param>
    /// <param name="documentName">The fallback model label.</param>
    /// <returns>The global placement node, or null without usable mesh bindings.</returns>
    private static int? BuildModel(
        BuildContext context, Gr2Object model, int modelIndex, string documentName)
    {
        var modelName = ReadString(model, "Name");
        if (string.IsNullOrWhiteSpace(modelName))
        {
            modelName = modelIndex == 0 ? documentName : $"{documentName}_model{modelIndex}";
        }

        var skeleton = ReadObject(model, "Skeleton") is { } skeletonObject
            ? ReadSkeleton(skeletonObject, context)
            : null;
        var bindingsMember = FindMember(model, "MeshBindings");
        if (bindingsMember is null)
        {
            return null;
        }

        var bindings = bindingsMember.ReadObjects();
        context.AdmitEntries(bindings.Count, "model mesh bindings");
        context.ReserveGeometry(1024L * bindings.Count);
        var meshes = new List<BuiltMesh>();
        for (var bindingIndex = 0; bindingIndex < bindings.Count; bindingIndex++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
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
            context.CancellationToken.ThrowIfCancellationRequested();
            var meshIndex = context.Meshes.Count;
            context.Meshes.Add(built.Mesh);
            context.Nodes.Add(new ModelNode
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
            var meshNode = context.Nodes.Count - 1;
            if (built.RigidBone is { } bone)
            {
                if (skeletonNodes is null ||
                    (uint)bone >= (uint)skeletonNodes.SkinJointNodeIndices.Length)
                {
                    throw Invalid(context.Tree,
                        $"mesh '{built.Mesh.Name}' has no node for rigid bone {bone}");
                }

                context.Nodes[skeletonNodes.SkinJointNodeIndices[bone]]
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
        context.Nodes.Add(placement);
        var placementIndex = context.Nodes.Count - 1;
        if (placementTransform != legacyPlacement)
        {
            context.ExtrasJson = GrannyBindCompatibility.RecordPlacement(context.ExtrasJson, placementIndex,
                placementTransform, legacyPlacement);
        }
        if (skeleton is not null && skeletonNodes is not null)
            RetainRig(context, skeleton, skeletonNodes, modelIndex, placementIndex, placementTransform, sourcePlacement);
        return placementIndex;
    }

    /// <summary>Retains one original hierarchy beside the unchanged split rig, using exact prepared indices.</summary>
    /// <param name="context">The bounded transient owner.</param>
    /// <param name="skeleton">Original bones and untouched stored inverse candidates.</param>
    /// <param name="nodes">Exact compatibility helper and palette identities.</param>
    /// <param name="modelIndex">The original model ordinal.</param>
    /// <param name="placementIndex">The completed outer model node.</param>
    /// <param name="placement">The separate compatibility placement matrix.</param>
    /// <param name="sourcePlacement">Original placement components, or null for an absent identity placement.</param>
    private static void RetainRig(BuildContext context, SkeletonData skeleton, SkeletonNodes nodes, int modelIndex,
        int placementIndex, Matrix4x4 placement, TransformData? sourcePlacement)
    {
        context.ReserveGeometry(512L * skeleton.Bones.Length);
        var bones = new Gr2RetainedBone[skeleton.Bones.Length];
        for (var index = 0; index < bones.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var bone = skeleton.Bones[index];
            var raw = new SceneGrannySrt(bone.Transform.Translation, bone.Transform.RawRotation,
                Matrix4x4.Transpose(bone.Transform.ScaleShear));
            bones[index] = new Gr2RetainedBone(index, bone.Name, bone.AuthoredName, bone.OriginalParent, bone.Parent,
                nodes.AnimatedBoneNodeIndices[index], nodes.SkinJointNodeIndices[index], raw,
                unchecked((SceneGranny2TransformComponents)bone.Transform.OriginalFlags), bone.StoredInverse);
        }
        var clips = RetainClips(context, skeleton, bones);
        var rawPlacement = sourcePlacement is null
            ? new SceneGranny2Frame(SceneGrannySrt.Identity, SceneGranny2TransformComponents.None, SceneGranny2Precision.Pc24)
            : sourcePlacement.RawFrame;
        context.CancellationToken.ThrowIfCancellationRequested();
        context.RetainedRigs.Add(new Gr2RetainedRig(modelIndex, skeleton.Name, nodes.SkinIndex, placementIndex,
            placement, SceneGranny2Precision.Pc24, bones, clips, rawPlacement, sourcePlacement?.RawFrameLimitation));
    }

    /// <summary>Preserves source ordinals and every exact name binding, including empty and duplicate tracks.</summary>
    /// <param name="context">The bounded source-animation owner.</param>
    /// <param name="skeleton">The same unambiguous exact-name lookup used by compatibility preparation.</param>
    /// <param name="bones">Original complete raw target frames.</param>
    /// <returns>Owned source-order clips having an exactly matching skeleton group.</returns>
    private static List<Gr2RetainedClip> RetainClips(BuildContext context, SkeletonData skeleton,
        Gr2RetainedBone[] bones)
    {
        var clips = new List<Gr2RetainedClip>();
        for (var clipIndex = 0; clipIndex < context.SourceAnimations.Count; clipIndex++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var source = context.SourceAnimations[clipIndex];
            var tracks = new List<Gr2RetainedTrack>();
            var groups = new List<Gr2RetainedGroup>();
            for (var groupIndex = 0; groupIndex < source.TrackGroups.Count; groupIndex++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var group = source.TrackGroups[groupIndex];
                if (!StringComparer.Ordinal.Equals(group.Name, skeleton.Name)) continue;
                groups.Add(new Gr2RetainedGroup(groupIndex, group.AccumulationFlags) { RootMotion = group.RootMotion });
                for (var trackIndex = 0; trackIndex < group.TransformTracks.Count; trackIndex++)
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    var track = group.TransformTracks[trackIndex];
                    if (track.Name is not { } name || !skeleton.UniqueNames.TryGetValue(name, out var bone)) continue;
                    tracks.Add(RetainTrack(context, source, group, track, bones[bone], groupIndex, trackIndex));
                }
            }
            if (groups.Count == 0) continue;
            context.ReserveAnimation(1024L + 32L * (tracks.Count + (long)groups.Count));
            clips.Add(new Gr2RetainedClip(clipIndex, source.Source, source.Name, source.Duration, source.TimeStep, tracks, groups));
        }
        return clips;
    }

    /// <summary>Copies raw controls under an explicit policy, retaining admission failures without changing legacy output.</summary>
    /// <param name="context">The aggregate animation allocation allowance.</param>
    /// <param name="clip">The original source timing.</param>
    /// <param name="group">The original independent group placement.</param>
    /// <param name="track">The exactly matched source track, including an all-empty track.</param>
    /// <param name="bone">The exact original target and raw bind frame.</param>
    /// <param name="groupIndex">The original group ordinal.</param>
    /// <param name="trackIndex">The original transform-track ordinal.</param>
    /// <returns>An immutable retained binding or an explicit raw-preparation limitation.</returns>
    private static Gr2RetainedTrack RetainTrack(BuildContext context, Gr2AnimationClip clip,
        Gr2AnimationTrackGroup group, Gr2TransformTrack track, Gr2RetainedBone bone, int groupIndex, int trackIndex)
    {
        context.ReserveAnimation(1024L + 128L * (track.PositionCurve.KnotCount +
            (long)track.OrientationCurve.KnotCount + track.ScaleShearCurve.KnotCount));
        SceneGranny2SrtCurve? curve = null;
        string? limitation = null;
        try
        {
            // See Gr2RetainedRig.PrecisionEvidence: explicit prepared policies qualified against the retained LCP DLL,
            // not an inference from a GR2 revision or a default for other games.
            curve = Gr2SrtCurvePreparation.Create(track, bone.BindTransform, clip.Duration,
                SceneGranny2Precision.Pc53, SceneGranny2Precision.Pc24, context.CancellationToken);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or
            NotSupportedException or ArithmeticException)
        {
            limitation = $"{clip.Source}: group {groupIndex}, track {trackIndex}, bone {bone.BoneIndex}: {exception.Message}";
        }
        return new Gr2RetainedTrack(bone.BoneIndex, groupIndex, trackIndex, group.Name, track.Name!,
            group.InitialPlacement, curve, limitation, group.RawInitialPlacement, group.RawInitialPlacementLimitation);
    }

    /// <summary>Prepares original material groups over one shared vertex domain without changing topology or palette interpretation.</summary>
    /// <param name="context">Source services and derived allocation allowance.</param><param name="mesh">Borrowed reflected mesh.</param>
    /// <param name="skeleton">Optional resolved bone identities and binds.</param><param name="bindingIndex">Original model binding ordinal.</param>
    /// <returns>Owned grouped geometry and attachment mode, or null under existing missing-data rules.</returns>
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
                out var sourceSkin,
                out var requiresSkin,
                out var rigidBone, context))
        {
            return null;
        }

        var indices = ReadIndices(topology, vertices.Length, meshName, context);
        context.AdmitEntries(groups.Count, "topology groups");
        context.ReserveGeometry(256L * groups.Count);
        var result = new ModelMesh { Name = meshName };
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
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
            // Native primitives own each material group's vertex and complete-influence buffers,
            // even though the prepared source and lazy compatibility copy share their vertex arrays.
            // The tagged factory also retains four original weight bytes beside its int/Float32 lanes.
            context.ReserveGeometry(checked((sourceSkin is null ? 512L : 516L) * vertices.Length + 8L * indexCount));
            var groupIndices = indices.AsSpan(firstIndex, indexCount).ToArray();
            result.Primitives.Add(new ModelPrimitive
            {
                Name = $"{meshName}_group{groupIndex}",
                MaterialIndex = materialIndex,
                Vertices = vertices,
                Indices = groupIndices,
                VertexSkin = vertexSkin,
                Granny2SkinSource = sourceSkin
            });
        }

        return result.Primitives.Count == 0
            ? null
            : new BuiltMesh(result, requiresSkin, rigidBone);
    }

    /// <summary>Reads supported existing vertex layouts under an aggregate derived-buffer allowance.</summary>
    /// <param name="meshName">The mesh label used in failures.</param><param name="source">Borrowed typed vertex rows.</param>
    /// <param name="boneBindings">Optional mesh-local bone names.</param><param name="skeleton">Resolved model palette.</param>
    /// <param name="vertices">Owned unchanged source vertices.</param><param name="vertexSkin">Owned normalized bindings or null for rigid geometry.</param>
    /// <param name="sourceSkin">Owned original byte weights and complete mapped slots, independent of normalized bindings.</param>
    /// <param name="requiresSkin">Whether the declared layout requires a skin.</param><param name="rigidBone">The resolved rigid attachment, when applicable.</param>
    /// <param name="context">Cancellation and allocation admission.</param>
    /// <returns>Whether the existing layout and palette can produce usable vertices.</returns>
    private static bool TryReadVertices(
        string meshName,
        Gr2ObjectList source,
        Gr2ObjectList? boneBindings,
        SkeletonData? skeleton,
        out ModelVertex[] vertices,
        out IReadOnlyList<ModelVertexSkin>? vertexSkin,
        out ModelGranny2SkinSource? sourceSkin,
        out bool requiresSkin,
        out int? rigidBone, BuildContext context)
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

        // The original and immutable copied four-slot source buffers coexist during preparation.
        context.ReserveGeometry((skinnedLayout ? 232L : 192L) * source.Count);
        var bytes = source.ReadRaw().Span;
        vertices = new ModelVertex[source.Count];
        ModelVertexSkin[]? skin = null;
        int[]? sourceJoints = null;
        byte[]? sourceWeights = null;
        sourceSkin = null;
        var unmappedSourceVertex = -1;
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
            sourceJoints = new int[checked(source.Count * 4)];
            sourceWeights = new byte[sourceJoints.Length];
        }

        for (var vertex = 0; vertex < vertices.Length; vertex++)
        {
            if ((vertex & 1023) == 0) context.CancellationToken.ThrowIfCancellationRequested();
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
            if (unmappedSourceVertex < 0 && !TryReadSourceSkin(row, weights!, boneIndices!, palette!,
                    sourceJoints!.AsSpan(vertex * 4, 4), sourceWeights!.AsSpan(vertex * 4, 4)))
                unmappedSourceVertex = vertex;
        }

        vertexSkin = skin;
        if (skin is not null)
        {
            if (unmappedSourceVertex >= 0)
                context.NativePreviewLimitations.Add($"Mesh '{meshName}' vertex {unmappedSourceVertex} has an unmapped original Granny 2 skin slot, including zero-weight slots; only its historical projected skin is available.");
            else
                sourceSkin = new ModelGranny2SkinSource(sourceJoints, sourceWeights, context.CancellationToken);
        }
        return true;
    }

    /// <summary>Retains every original slot without applying the independent legacy skin projection.</summary>
    /// <param name="row">One bounds-checked source vertex row.</param>
    /// <param name="weights">The verified four-byte normalized-unsigned source member.</param>
    /// <param name="indices">The verified four-byte unsigned joint member.</param>
    /// <param name="palette">The unchanged mesh-binding to skeleton-bone mapping.</param>
    /// <param name="sourceJoints">Four private destination slots; partial writes are never published after failure.</param>
    /// <param name="sourceWeights">Four private destination bytes in unchanged source order.</param>
    /// <returns>Whether all four original slots have valid mappings, including those with zero weight.</returns>
    private static bool TryReadSourceSkin(ReadOnlySpan<byte> row, Gr2TypeMember weights, Gr2TypeMember indices,
        int[] palette, Span<int> sourceJoints, Span<byte> sourceWeights)
    {
        for (var lane = 0; lane < 4; lane++)
        {
            var paletteIndex = row[indices.ObjectOffset + lane];
            if (paletteIndex >= (uint)palette.Length || palette[paletteIndex] < 0) return false;
            sourceJoints[lane] = palette[paletteIndex];
            sourceWeights[lane] = row[weights.ObjectOffset + lane];
        }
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

    /// <summary>Reads the existing preferred index buffer with bounds checks and preallocation admission.</summary>
    /// <param name="topology">Borrowed reflected topology.</param><param name="vertexCount">The exact output vertex domain.</param>
    /// <param name="meshName">The failure label.</param><param name="context">Allocation and cancellation services.</param>
    /// <returns>Owned original-order indices.</returns>
    private static int[] ReadIndices(Gr2Object topology, int vertexCount, string meshName, BuildContext context)
    {
        var shortIndices = RequiredMember(topology, "Indices16").ReadObjects();
        var source = shortIndices.Count > 0
            ? shortIndices
            : RequiredMember(topology, "Indices").ReadObjects();
        if (source.ElementType is null)
        {
            throw new InvalidDataException($"Mesh '{meshName}' has an untyped index buffer.");
        }

        context.ReserveGeometry(8L * source.Count);
        var member = AssertSingleScalar(source.ElementType, meshName, "index");
        var bytes = source.ReadRaw().Span;
        var result = new int[source.Count];
        for (var index = 0; index < result.Length; index++)
        {
            if ((index & 1023) == 0) context.CancellationToken.ThrowIfCancellationRequested();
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

    /// <summary>Prepares exact and historical bind matrices with the existing authored-inverse acceptance rules.</summary>
    /// <param name="skeleton">Borrowed reflected skeleton.</param><param name="context">Cancellation and derived allocation admission.</param>
    /// <returns>Owned bind data and exact-name lookup tables used only during preparation.</returns>
    private static SkeletonData ReadSkeleton(Gr2Object skeleton, BuildContext context)
    {
        var bonesSource = RequiredMember(skeleton, "Bones").ReadObjects();
        context.AdmitEntries(bonesSource.Count, "skeleton bones");
        context.ReserveGeometry(2048L * bonesSource.Count);
        var bones = new BoneData[bonesSource.Count];
        var unique = new Dictionary<string, int>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < bones.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var bone = bonesSource[index] ??
                       throw Invalid(skeleton.Tree, "skeleton has a null bone");
            var authoredName = ReadString(bone, "Name");
            var boneName = authoredName ?? $"bone{index}";
            if (!unique.TryAdd(boneName, index))
            {
                ambiguous.Add(boneName);
            }

            var originalParent = RequiredMember(bone, "ParentIndex").ReadInt32();
            var parent = originalParent;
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
            bones[index] = new BoneData(boneName, authoredName, parent, transform, storedInverse, originalParent);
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
            context.CancellationToken.ThrowIfCancellationRequested();
            ComputeWorld(index);
        }

        var inverse = new Matrix4x4[bones.Length];
        var legacyInverse = new Matrix4x4[bones.Length];
        var unresolvedInverse = new bool[bones.Length];
        for (var index = 0; index < bones.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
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

        // Resolves the source palette index to exact and historical parent worlds.
        // Returns the existing exact world matrix, rejecting cycles in the source hierarchy.
        Matrix4x4 ComputeWorld(int index)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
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

    /// <summary>Appends indexed RT and scale/shear nodes while retaining unresolved-bind provenance.</summary>
    /// <param name="context">The transient global output owner.</param><param name="skeleton">Prepared exact and historical binds.</param>
    /// <param name="modelName">The fallback skin label.</param>
    /// <returns>Global node and skin indices for the existing bone-name animation binding.</returns>
    private static SkeletonNodes AppendSkeleton(
        BuildContext context, SkeletonData skeleton, string modelName)
    {
        var document = context;
        var animated = new int[skeleton.Bones.Length];
        var joints = new int[skeleton.Bones.Length];
        for (var index = 0; index < skeleton.Bones.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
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
            context.CancellationToken.ThrowIfCancellationRequested();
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
            {
                var provenance = GrannyBindCompatibility.RecordUnresolvedBind(document.ExtrasJson,
                    document.NativePreviewLimitations, joints[index], index, skeleton.Bones[index].Name,
                    skeleton.World[index], skeleton.LegacyWorld[index], skeleton.LegacyInverse[index]);
                document.ExtrasJson = provenance.ExtrasJson;
                document.RequiresLegacyBindExport |= provenance.RequiresLegacyBindExport;
            }
        }

        var roots = new List<int>();
        for (var index = 0; index < skeleton.Bones.Length; index++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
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
            // Generated labels keep their historical fallback and uniqueness policy. Only a complete
            // authored palette supplies semantic metadata, retaining exact spelling and ambiguity.
            JointNames = skeleton.Bones.All(static bone => !string.IsNullOrWhiteSpace(bone.AuthoredName))
                ? Array.AsReadOnly(skeleton.Bones.Select(static bone => bone.AuthoredName!).ToArray()) : null,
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
            context.CancellationToken.ThrowIfCancellationRequested();
            context.AdmitEntries(sourceClip.TrackGroups.Count, "animation track groups");
            foreach (var trackCount in sourceClip.TrackGroups.Select(static group => group.TransformTracks.Count))
            {
                context.AdmitEntries(trackCount, "animation tracks");
                context.ReserveAnimation(256L * trackCount);
            }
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
                    context.CancellationToken.ThrowIfCancellationRequested();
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
                    if (times is not null) context.ReserveAnimation(512L + 256L * times.Length);
                    if (hasScaleShear) context.ReserveAnimation(512L + 272L * sourceTrack.ScaleShearCurve.Knots.Length);
                    var translations = hasTranslation
                        ? SampleTranslations(
                            sourceTrack.PositionCurve, times!, sourceClip.Duration, context.CancellationToken)
                        : null;
                    var rotations = hasRotation
                        ? SampleRotations(
                            sourceTrack.OrientationCurve, times!, sourceClip.Duration, context.CancellationToken)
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
                                context.RequiresLegacyBindExport = true;
                                const string limitation = "A Granny root placement has no usable affine correction; only its historical projected animation can be exported.";
                                if (!context.NativePreviewLimitations.Contains(limitation))
                                    context.NativePreviewLimitations.Add(limitation);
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
                            matrixNode, context.CancellationToken));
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

    /// <summary>Samples the existing source translation curve on its established shared capture times.</summary>
    /// <param name="curve">The supported source curve.</param><param name="times">Unchanged prepared sample times.</param>
    /// <param name="duration">The original clip duration.</param><param name="cancellationToken">Cancels per sample.</param>
    /// <returns>Owned translation keys without new interpolation or rebasing.</returns>
    private static Vector3[] SampleTranslations(
        Gr2AnimationCurve curve, float[] times, float duration, CancellationToken cancellationToken)
    {
        var values = new Vector3[times.Length];
        Span<float> sample = stackalloc float[3];
        for (var index = 0; index < values.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!curve.TryEvaluate(times[index], sample, duration: duration))
            {
                throw Invalid(curve, "non-empty position curve did not evaluate");
            }

            values[index] = new Vector3(sample[0], sample[1], sample[2]);
        }

        return values;
    }

    /// <summary>Samples source rotations with the existing normalization and sign-continuity policy.</summary>
    /// <param name="curve">The supported source curve.</param><param name="times">Unchanged prepared sample times.</param>
    /// <param name="duration">The source clip duration.</param><param name="cancellationToken">Cancels per sample.</param>
    /// <returns>Owned normalized rotation keys.</returns>
    private static Quaternion[] SampleRotations(
        Gr2AnimationCurve curve, float[] times, float duration, CancellationToken cancellationToken)
    {
        var values = new Quaternion[times.Length];
        Span<float> sample = stackalloc float[4];
        for (var index = 0; index < values.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
        int node) => BuildMatrixTrack(clip, curve, node, CancellationToken.None);

    /// <summary>Copies original scale/shear controls under cancellation without changing degree or endpoint interpretation.</summary>
    /// <param name="clip">The original clip supplying the quadratic terminal interval.</param>
    /// <param name="curve">The parsed nine-component matrix curve.</param>
    /// <param name="node">The original matrix-child target.</param>
    /// <param name="cancellationToken">Cancels control copying before publication.</param>
    /// <returns>The same matrix track used by the existing compatibility path.</returns>
    private static ModelMatrixTrack BuildMatrixTrack(Gr2AnimationClip clip, Gr2AnimationCurve curve,
        int node, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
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
        var originalFlags = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        var flags = respectFlags ? originalFlags : 7;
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
        SceneGranny2Frame? rawFrame = null;
        string? rawLimitation = null;
        try
        {
            rawFrame = Gr2SrtCurvePreparation.ReadFrame(bytes, SceneGranny2Precision.Pc24);
        }
        catch (ArgumentException exception)
        {
            rawLimitation = $"Original transform '{member.Definition.Name}' cannot form a native frame: {exception.Message}";
        }
        return new TransformData(translation, rotation, scaleShear, matrix, rawRotation, originalFlags, rawFrame, rawLimitation);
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

    /// <summary>Owns transient source caches and output lists only until their completed buffers are frozen.</summary>
    /// <param name="tree">Borrowed model type tree.</param><param name="externalTexture">Original external-first art resolver.</param>
    /// <param name="proprietaryTexture">Original game-specific fallback decoder.</param>
    /// <param name="sourceAnimations">Borrowed explicit semantic clips.</param><param name="cancellationToken">Preparation lifetime.</param>
    /// <param name="inspection">Optional undecoded source-material collector.</param>
    /// <param name="materialProfile">Exact source-qualified lookup, or null for generic direct/diffuse selection.</param>
    private sealed class BuildContext(
        Gr2TypeTree tree,
        Func<string, ModelTexture?>? externalTexture,
        Func<Gr2Object, string, ModelTexture?>? proprietaryTexture,
        IReadOnlyList<Gr2AnimationClip>? sourceAnimations, Gr2MaterialInspection? inspection,
        Gr2MaterialTextureProfile? materialProfile, CancellationToken cancellationToken)
    {
        private const int MaximumAnimationIntervals = 1_000_000;
        private const long MaximumPreparedBytes = 512L * 1024 * 1024;
        private long geometryBytes;
        private long animationBytes;
        private long imageBytes;
        private readonly HashSet<string> animationNames = new(StringComparer.Ordinal);

        private readonly Dictionary<Gr2AnimationClip, ModelSkeletalAnimation> animations = [];
        private readonly Dictionary<Gr2AnimationClip, float[]> animationTimes = [];
        private readonly Dictionary<Gr2Address, int> materials = [];
        private readonly Gr2MaterialTextureCache materialTextures = new();
        private readonly JsonArray materialSelections = [];
        private int materialSelectionCharacters;
        private readonly HashSet<string> nodeNames = new(StringComparer.Ordinal);
        private readonly Dictionary<Gr2Address, int?> textures = [];

        /// <summary>Gets the borrowed source tree retained only by this transient context.</summary>
        public Gr2TypeTree Tree { get; } = tree;

        /// <summary>Gets exclusively owned nodes in global construction order.</summary>
        public List<ModelNode> Nodes { get; } = [];
        /// <summary>Gets owned global skin palettes.</summary>
        public List<ModelSkin> Skins { get; } = [];
        /// <summary>Gets owned material-group geometry.</summary>
        public List<ModelMesh> Meshes { get; } = [];
        /// <summary>Gets existing interpreted surface values.</summary>
        public List<RenderMaterial> Materials { get; } = [];
        /// <summary>Gets conversion-only unresolved authored texture materials, keyed by their exact global prepared slot.</summary>
        public Dictionary<int, SceneMaterial> UnresolvedMaterials { get; } = [];
        /// <summary>Gets source-independent encoded image snapshots.</summary>
        public List<ModelTexture> Textures { get; } = [];
        /// <summary>Gets completed scene root definitions.</summary>
        public List<ModelScene> Scenes { get; } = [];
        /// <summary>Gets prepared native and compatibility channels.</summary>
        public List<ModelSkeletalAnimation> SkeletalAnimations { get; } = [];
        /// <summary>Gets original complete Granny 2 sources without compatibility helper-node interpretation.</summary>
        public List<Gr2RetainedRig> RetainedRigs { get; } = [];
        /// <summary>Gets existing immutable source diagnostic rows.</summary>
        public List<SceneDiagnostic> Diagnostics { get; } = [];
        /// <summary>Gets or sets existing source compatibility metadata.</summary>
        public string? ExtrasJson { get; set; }
        /// <summary>Gets or sets whether unresolved binds require historical export.</summary>
        public bool RequiresLegacyBindExport { get; set; }
        /// <summary>Gets deduplicated explicit native limitations.</summary>
        public List<string> NativePreviewLimitations { get; } = [];
        /// <summary>Gets the caller's preparation lifetime.</summary>
        public CancellationToken CancellationToken => cancellationToken;

        /// <summary>Gets borrowed explicit clips, never retained by the returned prepared model.</summary>
        public IReadOnlyList<Gr2AnimationClip> SourceAnimations { get; } =
            sourceAnimations ?? [];

        /// <summary>Rejects excessive derived entry counts without changing source layout interpretation.</summary>
        /// <param name="count">The proposed entry count.</param><param name="kind">The bounded preparation category.</param>
        public void AdmitEntries(int count, string kind)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count < 0 || count > 65_536)
                throw new NotSupportedException($"Granny 2 {kind} exceed the 65,536-entry preparation limit.");
        }

        /// <summary>Reserves conservative aggregate geometry, hierarchy and compatibility-copy work before allocation.</summary>
        /// <param name="bytes">Additional derived bytes, including the owned and future copied buffers.</param>
        public void ReserveGeometry(long bytes) => Reserve(ref geometryBytes, bytes, "geometry");

        /// <summary>Reserves aggregate sample, matrix and channel-copy work before allocating derived animation arrays.</summary>
        /// <param name="bytes">Additional derived animation bytes.</param>
        public void ReserveAnimation(long bytes) => Reserve(ref animationBytes, bytes, "animation");

        /// <summary>Reserves independent encoded-image copies before copying decoder or resolver output.</summary>
        /// <param name="bytes">Additional encoded image ownership and copy allowance.</param>
        private void ReserveImages(long bytes) => Reserve(ref imageBytes, bytes, "images");

        /// <summary>Applies one monotonic preparation estimate without silently truncating derived output.</summary>
        /// <param name="total">The current category estimate.</param><param name="bytes">The proposed addition.</param>
        /// <param name="kind">The category reported if its budget is exceeded.</param>
        private void Reserve(ref long total, long bytes, string kind)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (bytes < 0 || bytes > MaximumPreparedBytes - total)
                throw new NotSupportedException($"Granny 2 prepared {kind} exceed the 512 MiB working estimate.");
            total += bytes;
        }

        /// <summary>Bounds built-in decoded pixel preparation against existing image ownership and the decoder's own limit.</summary>
        /// <returns>The remaining positive decoded-pixel allowance.</returns>
        /// <remarks>Caller-supplied decoder and resolver allocations remain their own responsibility.</remarks>
        private long AvailableDecodedImageBytes()
        {
            var remaining = MaximumPreparedBytes - imageBytes;
            if (remaining <= 0) throw new NotSupportedException("Granny 2 prepared images have exhausted their working estimate.");
            return Math.Min(remaining, Gr2TextureDecoder.DefaultMaximumDecodedBytes);
        }

        /// <summary>Applies the existing material-index and UV-bound wrap policy after every model binding is complete.</summary>
        public void CompleteWrap()
        {
            var repeat = ModelTextureWrapPolicy.Evaluate(Materials.Count,
                Meshes.SelectMany(static mesh => mesh.Primitives).Select(static primitive =>
                    (primitive.MaterialIndex, primitive.Vertices.Select(static vertex => vertex.TexCoord))),
                cancellationToken);
            for (var index = 0; index < Materials.Count; index++) Materials[index].RepeatTexture = repeat[index];
            inspection?.CompleteWrap(Materials);
            var extras = ExtrasJson is null ? new JsonObject() : JsonNode.Parse(ExtrasJson)!.AsObject();
            extras["aweGr2MaterialTextureSelections"] = materialSelections;
            if (materialProfile is not null)
                extras["aweGr2MaterialTextureEvidence"] = JsonNode.Parse(materialProfile.SourceEvidenceJson);
            ExtrasJson = extras.ToJsonString();
        }

        /// <summary>Reuses one prepared clip per original semantic source object and preserves naming order.</summary>
        /// <param name="source">The borrowed original semantic clip.</param>
        /// <returns>The owned output channel container.</returns>
        public ModelSkeletalAnimation GetAnimation(Gr2AnimationClip source)
        {
            if (animations.TryGetValue(source, out var cached))
            {
                return cached;
            }

            AdmitEntries(animations.Count + 1, "prepared animations");
            ReserveAnimation(1024);
            var animation = new ModelSkeletalAnimation
            {
                Name = AnimationName(source.Name),
                Duration = source.Duration
            };
            animations.Add(source, animation);
            SkeletalAnimations.Add(animation);
            return animation;
        }

        /// <summary>Prepares and caches the existing strictly increasing clip sample schedule.</summary>
        /// <param name="source">Original duration and time-step values.</param>
        /// <returns>Owned sample times shared read-only by prepared channels.</returns>
        public float[] SampleTimes(Gr2AnimationClip source)
        {
            if (animationTimes.TryGetValue(source, out var cached))
            {
                return cached;
            }

            if (source.Duration == 0)
            {
                ReserveAnimation(16);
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
                ReserveAnimation(16L * (intervals + 1));
                var times = new List<float>(intervals + 1) { 0f };
                for (var index = 1; index < intervals; index++)
                {
                    if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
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

        /// <summary>Preserves existing sanitized clip labels and deterministic numeric suffixes.</summary>
        /// <param name="requested">The original clip label.</param>
        /// <returns>The unchanged unique naming policy result.</returns>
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

        /// <summary>Preserves unique node labels in global construction order.</summary>
        /// <param name="requested">The original requested label.</param>
        /// <returns>The original label or its existing numeric suffix.</returns>
        public string NodeName(string requested)
        {
            cancellationToken.ThrowIfCancellationRequested();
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

        /// <summary>Resolves one original material address using unchanged map traversal and texture-alpha rules.</summary>
        /// <param name="material">Borrowed reflected source material.</param>
        /// <returns>The stable global interpreted material index.</returns>
        public int MaterialIndex(Gr2Object material)
        {
            if (materials.TryGetValue(material.Address, out var cached))
            {
                return cached;
            }

            cancellationToken.ThrowIfCancellationRequested();
            AdmitEntries(materials.Count + 1, "materials");
            ReserveGeometry(512);
            var selection = materialProfile is null
                ? Gr2MaterialTextureSelection.SelectGenericDiffuse(material, materialTextures, cancellationToken)
                : Gr2MaterialTextureSelection.SelectLcpType2(material, cancellationToken);
            var textureObject = selection.Texture;
            var textureIndex = textureObject is null || inspection is not null ? null : TextureIndex(textureObject);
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
                var texture = Textures[index];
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

            var result = Materials.Count;
            RetainMaterialSelection(result, material.Address, selection);
            inspection?.AddMaterial(result, material.Address, materialName, textureObject, material, selection);
            if (inspection is null && textureObject is not null && textureIndex is null)
            {
                ReserveGeometry(2048);
                var subformat = FindMember(textureObject, "SubFormat")?.ReadInt32();
                UnresolvedMaterials.Add(result, Gr2MaterialInspection.UnresolvedMaterial(materialName,
                    string.Create(System.Globalization.CultureInfo.InvariantCulture, $"No texture candidate or decoder produced pixels for authored material section {material.Address.Section} offset {material.Address.Offset}, texture section {textureObject.Address.Section} offset {textureObject.Address.Offset} (encoding {textureObject["Encoding"].ReadInt32()}, subformat {subformat}). ") +
                    "Texture decoding and pixel-dependent alpha preparation remain unresolved."));
            }
            Materials.Add(render);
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

            AdmitEntries(textures.Count + 1, "texture slots");
            var ordinal = textures.Count;
            var fallback = $"texture{ordinal}";
            var sourceName = ReadString(textureObject, "FromFileName");
            var decoded = !string.IsNullOrWhiteSpace(sourceName)
                ? externalTexture?.Invoke(sourceName)
                : null;
            decoded ??= proprietaryTexture?.Invoke(textureObject, fallback);
            cancellationToken.ThrowIfCancellationRequested();
            decoded ??= Gr2TextureDecoder.Decode(textureObject, fallback,
                maximumDecodedBytes: AvailableDecodedImageBytes(), cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            int? result = null;
            if (decoded is not null)
            {
                result = Textures.Count;
                long encodedBytes = decoded.PngBytes.LongLength;
                foreach (var mip in decoded.MipLevels)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    encodedBytes = checked(encodedBytes + mip.ByteLength);
                }
                ReserveImages(checked(3L * encodedBytes + 64L * decoded.MipLevels.Count));
                Textures.Add(GrannyPreparationCopy.Texture(decoded));
            }
            else
            {
                object subformat = DocumentText.Resource("SceneDiagnostics.Unknown");
                if (FindMember(textureObject, "SubFormat") is { } member) subformat = member.ReadInt32();
                Diagnostics.Add(new SceneDiagnostic("granny.texture.unsupported-encoding",
                    DocumentText.Resource("SceneDiagnostics.TextureUnavailable",
                        DocumentText.Raw(string.IsNullOrWhiteSpace(sourceName) ? fallback : sourceName),
                        DocumentText.Resource("SceneDiagnostics.Encoding", DocumentText.Raw("Granny 2"),
                            textureObject["Encoding"].ReadInt32(), subformat))));
            }

            textures.Add(textureObject.Address, result);
            return result;
        }

        /// <summary>Retains the selected source path and policy without retaining borrowed reflected objects.</summary>
        /// <param name="index">Global prepared material index.</param>
        /// <param name="address">Original material occurrence.</param>
        /// <param name="selection">Bounded selection result consumed before the source owner retires.</param>
        /// <exception cref="NotSupportedException">Selection metadata exceeds the existing 16 Mi-character admission.</exception>
        private void RetainMaterialSelection(int index, Gr2Address address, Gr2MaterialTextureSelection selection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = Gr2MaterialTextureMetadata.Create(index, address, selection, cancellationToken);
            var characters = checked(row.ToJsonString().Length + 1);
            if (characters > 16 * 1024 * 1024 - materialSelectionCharacters)
                throw new NotSupportedException("Granny 2 material selections exceed their retained-text budget.");
            ReserveGeometry(checked(6L * characters));
            materialSelectionCharacters += characters;
            materialSelections.Add(row);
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
        string? AuthoredName,
        int Parent,
        TransformData Transform,
        Matrix4x4 StoredInverse,
        int OriginalParent);

    private sealed record TransformData(
        Vector3 Translation,
        Quaternion Rotation,
        Matrix4x4 ScaleShear,
        Matrix4x4 Matrix,
        Quaternion RawRotation,
        uint OriginalFlags,
        SceneGranny2Frame? RawFrame,
        string? RawFrameLimitation);
}
