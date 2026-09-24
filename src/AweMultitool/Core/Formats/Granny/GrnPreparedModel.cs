// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns one prepared Granny 1 appearance, independent of parsed sources, files, and texture resolvers.</summary>
/// <remarks>Internal buffers are shared read-only with composition. Compatibility assembly is lazy and copies mutable
/// destinations so historical four-influence and bind projection cannot alter native preparation.</remarks>
internal sealed class GrnPreparedModel
{
    /// <summary>Retains completed source-independent preparation in original binding order.</summary>
    /// <param name="name">The existing model and scene label.</param>
    /// <param name="sourceIdentity">The original model identity.</param>
    /// <param name="animationSourceIdentity">The optional separate clip identity.</param>
    /// <param name="skeleton">Indexed exact and compatibility bind data.</param>
    /// <param name="geometry">Owned prepared mesh bindings.</param>
    /// <param name="materials">Completed texture and UV-wrap decisions.</param>
    /// <param name="animation">Resolved clip channels and existing limitations.</param>
    internal GrnPreparedModel(string name, string? sourceIdentity, string? animationSourceIdentity,
        GrnSkeletonPreparation skeleton, GrnGeometryPreparation[] geometry, GrnMaterialPreparation materials,
        GrnAnimationPreparation animation)
    {
        Name = name;
        SourceIdentity = sourceIdentity;
        AnimationSourceIdentity = animationSourceIdentity;
        Skeleton = skeleton;
        Geometry = Array.AsReadOnly(geometry);
        Materials = materials;
        Animation = animation;
    }

    /// <summary>Gets the original presentation name.</summary>
    internal string Name { get; }
    /// <summary>Gets the explicit model identity.</summary>
    internal string? SourceIdentity { get; }
    /// <summary>Gets the optional separate animation identity.</summary>
    internal string? AnimationSourceIdentity { get; }
    /// <summary>Gets owned indexed skeleton data.</summary>
    internal GrnSkeletonPreparation Skeleton { get; }
    /// <summary>Gets completed geometry in original model binding order.</summary>
    internal IReadOnlyList<GrnGeometryPreparation> Geometry { get; }
    /// <summary>Gets completed material, image, and sampler preparation.</summary>
    internal GrnMaterialPreparation Materials { get; }
    /// <summary>Gets resolved supported animation channels and explicit limitations.</summary>
    internal GrnAnimationPreparation Animation { get; }

    /// <summary>Returns the existing label for one prepared mesh binding.</summary>
    /// <param name="index">The zero-based prepared binding ordinal.</param>
    /// <returns>The model name for one binding, otherwise its existing suffixed label.</returns>
    internal string MeshName(int index) => Geometry.Count == 1 ? Name : $"{Name}_mesh{Geometry[index].MeshId}";

    /// <summary>Returns the existing node label for one prepared mesh binding.</summary>
    /// <param name="index">The zero-based prepared binding ordinal.</param>
    /// <returns>The original single or indexed mesh-node label.</returns>
    internal string MeshNodeName(int index) => Geometry.Count == 1 ? "mesh" : $"mesh{Geometry[index].MeshId}";

    /// <summary>Assembles an independent compatibility document without rereading or reparsing any source.</summary>
    /// <param name="cancellationToken">Cancels copying and assembly before publication.</param>
    /// <returns>The existing legacy hierarchy, materials, complete and four-slot bindings, and channel sidecars.</returns>
    /// <exception cref="OperationCanceledException">Compatibility assembly is canceled.</exception>
    internal LegacyModelDocument ToLegacyDocument(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = new LegacyModelDocument
        {
            Name = Name, SourceKind = ModelSourceKind.Granny1, SourceIdentity = SourceIdentity,
            AnimationSourceIdentity = AnimationSourceIdentity
        };
        foreach (var node in Skeleton.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var copy = new ModelNode
            {
                Name = node.Name, Transform = node.Transform, LocalTrs = node.LocalTrs,
                LegacyExportTransform = node.LegacyExportTransform, MeshIndex = node.MeshIndex, SkinIndex = node.SkinIndex,
                Billboard = node.Billboard, Sky = node.Sky, Flipbook = node.Flipbook
            };
            copy.ChildNodeIndices.AddRange(node.ChildNodeIndices);
            document.Nodes.Add(copy);
        }
        var skin = Skeleton.Skin;
        document.Skins.Add(new ModelSkin
        {
            Name = skin.Name, JointNodeIndices = (int[])skin.JointNodeIndices.Clone(),
            InverseBindMatrices = (System.Numerics.Matrix4x4[])skin.InverseBindMatrices.Clone(),
            LegacyExportInverseBindMatrices = skin.LegacyExportInverseBindMatrices is { } legacy
                ? (System.Numerics.Matrix4x4[])legacy.Clone() : null,
            JointNames = skin.JointNames is null ? null : Array.AsReadOnly(skin.JointNames.ToArray()),
            SkeletonRootNodeIndex = skin.SkeletonRootNodeIndex
        });
        foreach (var texture in Materials.Textures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            document.Textures.Add(GrnMaterialPreparation.CopyTexture(texture));
        }
        for (var index = 0; index < Materials.Materials.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var material = Materials.Materials[index];
            document.Materials.Add(new RenderMaterial
            {
                Name = material.Name, BaseColor = material.BaseColor, TextureIndex = material.Texture?.ImageIndex,
                DoubleSided = material.DoubleSided, Unlit = material.Unlit, AlphaCutoff = material.AlphaCutoff,
                RepeatTexture = Materials.RepeatTextures[index],
                AlphaMode = material.AlphaMode switch
                {
                    SceneAlphaMode.Opaque => ModelAlphaMode.Opaque,
                    SceneAlphaMode.Mask => ModelAlphaMode.Mask,
                    SceneAlphaMode.Blend => ModelAlphaMode.Blend,
                    _ => throw new InvalidOperationException("Granny material preparation returned an unsupported alpha mode.")
                }
            });
        }
        var meshNodes = new List<int>(Geometry.Count);
        for (var index = 0; index < Geometry.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = Geometry[index];
            var vertices = new ModelVertex[source.Vertices.Length];
            for (var vertex = 0; vertex < vertices.Length; vertex++)
            {
                if ((vertex & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                var value = source.Vertices[vertex];
                vertices[vertex] = new ModelVertex(value.Position, value.Normal, value.Color, value.TexCoord);
            }
            var mesh = new ModelMesh { Name = MeshName(index) };
            mesh.Primitives.Add(new ModelPrimitive
            {
                Name = mesh.Name, MaterialIndex = source.MaterialIndex, Vertices = vertices,
                Indices = (int[])source.Indices.Clone(), VertexSkin = (ModelVertexSkin[])source.VertexSkin.Clone()
            });
            document.Meshes.Add(mesh);
            document.Nodes.Add(new ModelNode { Name = MeshNodeName(index), MeshIndex = index, SkinIndex = 0 });
            meshNodes.Add(document.Nodes.Count - 1);
        }
        var yup = new ModelNode { Name = "yup", Transform = GrnModelBuilder.YUpMatrix, LocalTrs = GrnModelBuilder.YUpTrs };
        yup.ChildNodeIndices.Add(Skeleton.RootBone);
        document.Nodes.Add(yup);
        var scene = new ModelScene { Name = Name };
        scene.RootNodeIndices.Add(document.Nodes.Count - 1);
        scene.RootNodeIndices.AddRange(meshNodes);
        document.Scenes.Add(scene);
        if (Animation.Animation is { } animation) document.SkeletalAnimations.Add(CopyAnimation(animation, cancellationToken));
        document.NativePreviewLimitations.AddRange(Animation.Limitations);
        document.RecomputeTriangleCount();
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }

    /// <summary>Copies mutable clip containers and keys while preserving independent TRS and full-matrix channels.</summary>
    /// <param name="source">Prepared channels that must remain unchanged for native composition.</param>
    /// <param name="cancellationToken">Cancels between channel copies.</param>
    /// <returns>An independent legacy clip with identical interpolation and compatibility metadata.</returns>
    private static ModelSkeletalAnimation CopyAnimation(ModelSkeletalAnimation source, CancellationToken cancellationToken)
    {
        var result = new ModelSkeletalAnimation { Name = source.Name, Duration = source.Duration,
            LegacyExportError = source.LegacyExportError };
        foreach (var track in source.Tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Tracks.Add(CopyTrack(track));
        }
        result.TransformBases.AddRange(source.TransformBases);
        if (source.LegacyExportTracks is { } legacy)
        {
            result.LegacyExportTracks = [];
            foreach (var track in legacy)
            {
                cancellationToken.ThrowIfCancellationRequested();
                result.LegacyExportTracks.Add(CopyTrack(track));
            }
        }
        foreach (var track in source.MatrixTracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.MatrixTracks.Add(new ModelMatrixTrack(track.NodeIndex, track.Times.ToArray(), track.Matrices.ToArray(),
                track.Interpolation, track.CurveDurationSeconds));
        }
        return result;
    }

    /// <summary>Copies independent transform key arrays without resampling or changing their source times.</summary>
    /// <param name="track">The borrowed prepared channel.</param>
    /// <returns>An independent channel preserving absent components.</returns>
    private static ModelBoneTrack CopyTrack(ModelBoneTrack track) => new(track.NodeIndex, track.Times.ToArray(),
        track.Translations?.ToArray(), track.Rotations?.ToArray(), track.Scales?.ToArray());
}
