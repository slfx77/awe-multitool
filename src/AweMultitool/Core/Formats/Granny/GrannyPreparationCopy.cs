// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Copies owned prepared Granny data for independent lazy compatibility output without source reads.</summary>
internal static class GrannyPreparationCopy
{
    /// <summary>Copies indexed node data and its mutable child list without changing presentation or compatibility transforms.</summary>
    /// <param name="source">A prepared node whose data remains unchanged.</param>
    /// <returns>An independent mutable compatibility node.</returns>
    internal static ModelNode Node(ModelNode source)
    {
        var result = new ModelNode
        {
            Name = source.Name,
            Transform = source.Transform,
            LocalTrs = source.LocalTrs,
            LegacyExportTransform = source.LegacyExportTransform,
            MeshIndex = source.MeshIndex,
            SkinIndex = source.SkinIndex,
            Billboard = source.Billboard,
            Sky = source.Sky,
            Flipbook = source.Flipbook
        };
        result.ChildNodeIndices.AddRange(source.ChildNodeIndices);
        return result;
    }

    /// <summary>Copies complete joint palettes, source names and both exact and historical inverse-bind buffers.</summary>
    /// <param name="source">The prepared skin, including any required legacy projection.</param>
    /// <returns>An independent mutable compatibility palette.</returns>
    internal static ModelSkin Skin(ModelSkin source) => new()
    {
        Name = source.Name,
        JointNodeIndices = (int[])source.JointNodeIndices.Clone(),
        InverseBindMatrices = (System.Numerics.Matrix4x4[])source.InverseBindMatrices.Clone(),
        LegacyExportInverseBindMatrices = source.LegacyExportInverseBindMatrices is { } legacy
            ? (System.Numerics.Matrix4x4[])legacy.Clone() : null,
        JointNames = source.JointNames is null ? null : Array.AsReadOnly(source.JointNames.ToArray()),
        SkeletonRootNodeIndex = source.SkeletonRootNodeIndex
    };

    /// <summary>Snapshots encoded images without retaining external resolver bytes or mutable mip collections.</summary>
    /// <param name="source">Prepared or borrowed resolver output.</param>
    /// <returns>Independent level-zero bytes and a copied mip collection with identical metadata.</returns>
    internal static ModelTexture Texture(ModelTexture source) => new()
    {
        Name = source.Name,
        PngBytes = (byte[])source.PngBytes.Clone(),
        SourceChunkId = source.SourceChunkId,
        Width = source.Width,
        Height = source.Height,
        HasTransparency = source.HasTransparency,
        HasSoftAlpha = source.HasSoftAlpha,
        MipLevels = source.MipLevels.ToArray()
    };

    /// <summary>Copies every existing portable material factor and wrap decision.</summary>
    /// <param name="source">The completed interpreted surface.</param>
    /// <returns>An independent material with unchanged companion indices and alpha behavior.</returns>
    internal static RenderMaterial Material(RenderMaterial source) => new()
    {
        Name = source.Name,
        BaseColor = source.BaseColor,
        TextureIndex = source.TextureIndex,
        AlphaMode = source.AlphaMode,
        AlphaCutoff = source.AlphaCutoff,
        DoubleSided = source.DoubleSided,
        RepeatTexture = source.RepeatTexture,
        Unlit = source.Unlit
    };

    /// <summary>Copies a scene's original ordered roots without retaining a mutable source list.</summary>
    /// <param name="source">The prepared scene definition.</param>
    /// <returns>An independent compatibility scene.</returns>
    internal static ModelScene Scene(ModelScene source)
    {
        var result = new ModelScene { Name = source.Name };
        result.RootNodeIndices.AddRange(source.RootNodeIndices);
        return result;
    }

    /// <summary>Copies mesh buffers while retaining existing sharing between material groups within the mesh.</summary>
    /// <param name="source">The prepared mesh, whose original buffer order must not change.</param>
    /// <param name="cancellationToken">Cancels between primitive and binding copies.</param>
    /// <returns>Independent geometry, complete bindings and morph arrays with unchanged metadata.</returns>
    internal static ModelMesh Mesh(ModelMesh source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new ModelMesh { Name = source.Name, FrameTimes = source.FrameTimes?.ToArray() };
        var vertices = new Dictionary<ModelVertex[], ModelVertex[]>();
        var skins = new Dictionary<IReadOnlyList<ModelVertexSkin>, IReadOnlyList<ModelVertexSkin>>(ReferenceEqualityComparer.Instance);
        foreach (var primitive in source.Primitives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!vertices.TryGetValue(primitive.Vertices, out var copiedVertices))
            {
                copiedVertices = (ModelVertex[])primitive.Vertices.Clone();
                vertices.Add(primitive.Vertices, copiedVertices);
            }
            IReadOnlyList<ModelVertexSkin>? copiedSkin = null;
            if (primitive.VertexSkin is { } originalSkin && !skins.TryGetValue(originalSkin, out copiedSkin))
            {
                var bindings = new ModelVertexSkin[originalSkin.Count];
                for (var index = 0; index < bindings.Length; index++)
                {
                    if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                    var value = originalSkin[index];
                    bindings[index] = value with
                    {
                        AllInfluences = value.AllInfluences is { } complete
                            ? Array.AsReadOnly(complete.ToArray()) : null
                    };
                }
                copiedSkin = bindings;
                skins.Add(originalSkin, copiedSkin);
            }
            var morphs = new List<System.Numerics.Vector3[]>(primitive.MorphTargets.Count);
            foreach (var target in primitive.MorphTargets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                morphs.Add((System.Numerics.Vector3[])target.Clone());
            }
            result.Primitives.Add(new ModelPrimitive
            {
                Name = primitive.Name,
                MaterialIndex = primitive.MaterialIndex,
                Vertices = copiedVertices,
                Indices = (int[])primitive.Indices.Clone(),
                VertexSkin = copiedSkin,
                MorphTargets = morphs.AsReadOnly(),
                ExtrasJson = primitive.ExtrasJson
            });
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Copies mutable clip containers and keys while preserving independent TRS and full-matrix channels.</summary>
    /// <param name="source">Prepared channels that must remain unchanged for native composition.</param>
    /// <param name="cancellationToken">Cancels between channel copies.</param>
    /// <returns>An independent legacy clip with identical interpolation and compatibility metadata.</returns>
    internal static ModelSkeletalAnimation Animation(ModelSkeletalAnimation source, CancellationToken cancellationToken)
    {
        var result = new ModelSkeletalAnimation
        {
            Name = source.Name,
            Duration = source.Duration,
            LegacyExportError = source.LegacyExportError
        };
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
        track.Translations?.ToArray(), track.Rotations?.ToArray(), track.Scales?.ToArray())
    { TranslationCurve = track.TranslationCurve };
}
