using System.Text.Json.Nodes;
using SharpGLTF.Geometry.VertexTypes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Snapshots the historical four-slot skin representation for compatible shared export.</summary>
internal static class AweExportSkinProjection
{
    /// <summary>Projects extended bindings through the same four-slot toolkit representation as the legacy writer.</summary>
    /// <param name="source">The complete prepared source, whose objects and buffers are never modified.</param>
    /// <param name="cancellationToken">Cancellation checked while visiting attachments, primitives and vertices.</param>
    /// <param name="force">Whether repaired attributes require the historical projection even without extended bindings.</param>
    /// <param name="browserOutput">Whether to retain the browser's existing metadata key instead of declaring interchange projection.</param>
    /// <returns>The source without extended bindings, otherwise a snapshot sharing unchanged source content.</returns>
    /// <exception cref="InvalidDataException">Source metadata is not object-shaped or already declares this projection.</exception>
    /// <remarks>Browser output and repaired ordinary interchange apply this policy. Skinned mesh variants are cached by source mesh
    /// and palette length, exactly as in the legacy writer. Rigid variants ignore skin attributes and retain morph
    /// targets; skinned variants omit morph targets as the historical skinned builder did. Complete source bindings,
    /// original skin metadata and native/file admission remain unchanged. The caller retains its existing attribute
    /// completeness and specialized-source admission checks before requesting this snapshot.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken cancellationToken, bool force = false,
        bool browserOutput = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        if (!force && !GltfModelExporter.HasExtendedSkinInfluences(source, cancellationToken)) return source;

        var metadataName = browserOutput ? "aweBrowserSkinProjection" : "aweExportSkinProjection";
        var extras = SourceExtras(source, metadataName);
        var metadata = new JsonArray();
        var result = Snapshot(source);
        result.Meshes.AddRange(source.Meshes);
        var assigned = new bool[source.Meshes.Count];
        var variants = new Dictionary<(int MeshIndex, int? JointCount), int>();
        foreach (var node in source.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.MeshIndex is not { } meshIndex || (uint)meshIndex >= (uint)source.Meshes.Count)
            {
                result.Nodes.Add(node);
                continue;
            }

            int? jointCount = node.SkinIndex is { } skinIndex && (uint)skinIndex < (uint)source.Skins.Count
                ? source.Skins[skinIndex].JointNodeIndices.Length : null;
            var key = (meshIndex, jointCount);
            if (!variants.TryGetValue(key, out var projectedIndex))
            {
                var original = source.Meshes[meshIndex];
                var projected = ProjectMesh(original, jointCount, cancellationToken);
                projectedIndex = assigned[meshIndex] ? result.Meshes.Count : meshIndex;
                if (assigned[meshIndex]) result.Meshes.Add(projected);
                else result.Meshes[meshIndex] = projected;
                assigned[meshIndex] = true;
                variants.Add(key, projectedIndex);
                metadata.Add(MeshMetadata(original, meshIndex, projectedIndex, jointCount, cancellationToken));
            }

            result.Nodes.Add(projectedIndex == meshIndex ? node : RemapNode(node, projectedIndex, cancellationToken));
        }

        // Shared validates every mesh before removing unused scene content. Unattached geometry must not
        // reintroduce complete skin rows that the retained writer never inspected or emitted.
        for (var index = 0; index < source.Meshes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (assigned[index]) continue;
            result.Meshes[index] = ProjectMesh(source.Meshes[index], null, cancellationToken);
            metadata.Add(MeshMetadata(source.Meshes[index], index, index, null, cancellationToken));
        }

        extras.Add(metadataName, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = browserOutput ? "legacy-four-slot-browser" : "legacy-four-slot-interchange",
            ["jointIndexPolicy"] = "truncate-and-clamp-to-zero",
            ["weightPolicy"] = "SharpGLTF.VertexJoints4",
            ["meshes"] = metadata
        });
        result.ExtrasJson = SceneJson.Serialize(extras);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Copies document collections while borrowing source content that this projection never changes.</summary>
    /// <param name="source">The original document with complete hierarchy, animation and skin metadata.</param>
    /// <returns>A document retaining every source field except the separately populated meshes, nodes and extras.</returns>
    private static LegacyModelDocument Snapshot(LegacyModelDocument source)
    {
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        result.Scenes.AddRange(source.Scenes);
        result.Materials.AddRange(source.Materials);
        result.Textures.AddRange(source.Textures);
        result.Skins.AddRange(source.Skins);
        result.SkeletalAnimations.AddRange(source.SkeletalAnimations);
        result.Diagnostics.AddRange(source.Diagnostics);
        result.NativePreviewLimitations.AddRange(source.NativePreviewLimitations);
        return result;
    }

    /// <summary>Preserves each primitive's geometry and metadata while applying its attachment's historical attributes.</summary>
    /// <param name="source">A source mesh whose arrays remain borrowed and unchanged.</param>
    /// <param name="jointCount">The attached skin's palette length, or null for a rigid or unattached mesh.</param>
    /// <param name="cancellationToken">Cancellation checked for every primitive and projected vertex.</param>
    /// <returns>A mesh with projected bindings, or the original rigid mesh when it already has no skin attributes.</returns>
    private static ModelMesh ProjectMesh(ModelMesh source, int? jointCount, CancellationToken cancellationToken)
    {
        if (jointCount is null && source.Primitives.All(static primitive => primitive.VertexSkin is null)) return source;
        var result = new ModelMesh { Name = source.Name, FrameTimes = source.FrameTimes };
        foreach (var primitive in source.Primitives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Primitives.Add(new ModelPrimitive
            {
                Name = primitive.Name,
                MaterialIndex = primitive.MaterialIndex,
                Vertices = primitive.Vertices,
                Indices = primitive.Indices,
                ExtrasJson = primitive.ExtrasJson,
                MorphTargets = jointCount.HasValue ? [] : primitive.MorphTargets,
                VertexSkin = jointCount is { } count ? ProjectBindings(primitive, count, cancellationToken) : null
            });
        }
        return result;
    }

    /// <summary>Uses the legacy toolkit constructor for every vertex, including the legacy default for missing bindings.</summary>
    /// <param name="primitive">The source vertex domain and optional parallel binding rows.</param>
    /// <param name="jointCount">The exact palette length used by this mesh attachment.</param>
    /// <param name="cancellationToken">Cancellation checked for every projected vertex.</param>
    /// <returns>Owned four-slot rows with no complete-influence extension.</returns>
    private static ModelVertexSkin[] ProjectBindings(ModelPrimitive primitive, int jointCount,
        CancellationToken cancellationToken)
    {
        var result = new ModelVertexSkin[primitive.Vertices.Length];
        for (var index = 0; index < result.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var projected = primitive.VertexSkin is { } bindings && index < bindings.Count
                ? ProjectBinding(bindings[index], jointCount) : new VertexJoints4(0);
            result[index] = new ModelVertexSkin(projected.Joints, projected.Weights);
        }
        return result;
    }

    /// <summary>Reproduces legacy joint truncation and palette clamping before toolkit merging, ordering and normalization.</summary>
    /// <param name="binding">The original four legacy slots; complete influences are intentionally not read.</param>
    /// <param name="jointCount">The palette length for the mesh attachment.</param>
    /// <returns>The exact representation constructed by the legacy skinned vertex builder.</returns>
    private static VertexJoints4 ProjectBinding(ModelVertexSkin binding, int jointCount)
    {
        var pairs = new (int, float)[4];
        for (var slot = 0; slot < pairs.Length; slot++)
        {
            var joint = (int)binding.Joints[slot];
            pairs[slot] = ((uint)joint < (uint)jointCount ? joint : 0, binding.Weights[slot]);
        }
        return new VertexJoints4(pairs);
    }

    /// <summary>Changes only an attachment's mesh index while retaining transforms, presentation flags and hierarchy.</summary>
    /// <param name="source">The source node with its unchanged skin identity.</param>
    /// <param name="meshIndex">The projected variant assigned to this attachment.</param>
    /// <param name="cancellationToken">Cancellation checked while copying child indices.</param>
    /// <returns>A replacement node with all original fields and children.</returns>
    private static ModelNode RemapNode(ModelNode source, int meshIndex, CancellationToken cancellationToken)
    {
        var result = new ModelNode
        {
            Name = source.Name,
            MeshIndex = meshIndex,
            SkinIndex = source.SkinIndex,
            Transform = source.Transform,
            LegacyExportTransform = source.LegacyExportTransform,
            LocalTrs = source.LocalTrs,
            Billboard = source.Billboard,
            Sky = source.Sky,
            Flipbook = source.Flipbook
        };
        foreach (var child in source.ChildNodeIndices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.ChildNodeIndices.Add(child);
        }
        return result;
    }

    /// <summary>Records the palette-specific variant and morph targets omitted by historical skinned output.</summary>
    /// <param name="source">The original mesh whose primitive order is unchanged.</param>
    /// <param name="sourceIndex">The stable source mesh identity.</param>
    /// <param name="projectedIndex">The variant's mesh index in the snapshot.</param>
    /// <param name="jointCount">The skin palette length, or null for a rigid representation.</param>
    /// <param name="cancellationToken">Cancellation checked for each primitive metadata row.</param>
    /// <returns>Owned source-to-projection provenance without altering existing primitive extras.</returns>
    private static JsonObject MeshMetadata(ModelMesh source, int sourceIndex, int projectedIndex, int? jointCount,
        CancellationToken cancellationToken)
    {
        var omittedTargets = new JsonArray();
        foreach (var primitive in source.Primitives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            omittedTargets.Add(jointCount.HasValue ? primitive.MorphTargets.Count : 0);
        }
        return new JsonObject
        {
            ["sourceMesh"] = sourceIndex,
            ["projectedMesh"] = projectedIndex,
            ["jointCount"] = jointCount,
            ["bindingPolicy"] = jointCount.HasValue ? "legacy-four-slot" : "rigid-no-bindings",
            ["omittedMorphTargetCounts"] = omittedTargets
        };
    }

    /// <summary>Copies source provenance and rejects a reserved-policy collision before adding projection metadata.</summary>
    /// <param name="source">The unchanged source with optional object-shaped metadata.</param>
    /// <param name="metadataName">The reserved projection identity for the requested output policy.</param>
    /// <returns>An owned JSON object containing every existing source property.</returns>
    /// <exception cref="InvalidDataException">The source metadata is not an object or already uses the reserved key.</exception>
    private static JsonObject SourceExtras(LegacyModelDocument source, string metadataName)
    {
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
            : new JsonObject();
        if (extras.ContainsKey(metadataName))
            throw new InvalidDataException("Source metadata already declares the AWE skin projection.");
        return extras;
    }
}
