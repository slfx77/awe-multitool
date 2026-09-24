using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Applies the legacy export writer's missing and surplus attribute-row policy before strict scene validation.</summary>
/// <remarks>Only export preparation applies this policy. Native source admission retains its complete-domain checks.</remarks>
internal static class AweExportAttributeDefaults
{
    private const string MetadataName = "aweAttributeDefaults";

    /// <summary>Detects incomplete or surplus morph and skin domains, including absent bindings on skinned attachments.</summary>
    /// <param name="source">The stable source model whose attributes and attachments are inspected without mutation.</param>
    /// <param name="token">Cancellation checked while scanning nodes, primitives and morph targets.</param>
    /// <returns>Whether any export attribute domain needs the legacy row defaults or truncation.</returns>
    /// <remarks>Null skin rows on rigid-only meshes require no preparation. Existing skin rows are inspected only for
    /// their count; complete influence lists and authored joint and weight values are not projected or validated here.</remarks>
    internal static bool RequiresPreparation(LegacyModelDocument source, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        token.ThrowIfCancellationRequested();
        var skinnedMeshes = FindSkinnedMeshes(source, token);
        for (var meshIndex = 0; meshIndex < source.Meshes.Count; meshIndex++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var primitive in source.Meshes[meshIndex].Primitives)
            {
                token.ThrowIfCancellationRequested();
                if (primitive.VertexSkin is { } skin
                        ? skin.Count != primitive.Vertices.Length
                        : skinnedMeshes[meshIndex]) return true;
                foreach (var target in primitive.MorphTargets)
                {
                    token.ThrowIfCancellationRequested();
                    if (target.Length != primitive.Vertices.Length) return true;
                }
            }
        }
        return false;
    }

    /// <summary>Normalizes export attribute row counts while retaining every existing row's complete source value.</summary>
    /// <param name="source">The stable source model, whose objects and buffers are never modified.</param>
    /// <param name="token">Cancellation during attachment scans, attribute copying and document collection copying.</param>
    /// <returns>The source when no repair is needed; otherwise a snapshot owning only repaired attribute arrays.</returns>
    /// <exception cref="InvalidDataException">Source metadata is not object-shaped or already declares this policy.</exception>
    /// <remarks>Missing morph rows become zero position deltas. Missing skin rows become a unit binding to palette
    /// joint zero. Surplus rows are discarded without inspecting their values. Existing skin rows, including complete
    /// influence lists, are copied unchanged. Shared rigid and skinned attachments retain one mesh identity. Provenance
    /// uses original mesh, primitive and target indices because triangle recovery runs after this preparation.
    /// Time is linear in nodes, primitives, targets, copied rows and document collections; storage is proportional to
    /// mesh flags, repaired attributes and the snapshot collections. Unchanged source content remains shared.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken token)
    {
        if (!RequiresPreparation(source, token)) return source;
        var extras = SourceExtras(source);
        var skinnedMeshes = FindSkinnedMeshes(source, token);
        var result = Snapshot(source, token);
        var metadata = new JsonArray();
        for (var meshIndex = 0; meshIndex < source.Meshes.Count; meshIndex++)
        {
            token.ThrowIfCancellationRequested();
            result.Meshes.Add(PrepareMesh(source.Meshes[meshIndex], meshIndex, skinnedMeshes[meshIndex], metadata, token));
        }
        extras.Add(MetadataName, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "legacy-export-attribute-defaults",
            ["indexSpace"] = "before-geometry-recovery",
            ["morphDefault"] = "zero-position-delta",
            ["skinDefault"] = "palette-joint-zero-unit-weight",
            ["meshes"] = metadata
        });
        token.ThrowIfCancellationRequested();
        result.ExtrasJson = SceneJson.Serialize(extras);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Marks meshes attached to any node with an in-range skin identity.</summary>
    /// <param name="source">The original node, mesh and skin collections.</param>
    /// <param name="token">Cancellation checked for every attachment.</param>
    /// <returns>One flag per source mesh; rigid attachments do not clear an existing skinned flag.</returns>
    /// <remarks>Palette contents and hierarchy validity remain the strict scene validator's responsibility.</remarks>
    private static bool[] FindSkinnedMeshes(LegacyModelDocument source, CancellationToken token)
    {
        var result = new bool[source.Meshes.Count];
        foreach (var node in source.Nodes)
        {
            token.ThrowIfCancellationRequested();
            if (node.MeshIndex is { } meshIndex && (uint)meshIndex < (uint)result.Length &&
                node.SkinIndex is { } skinIndex && (uint)skinIndex < (uint)source.Skins.Count)
                result[meshIndex] = true;
        }
        return result;
    }

    /// <summary>Replaces only primitives needing row repair while preserving mesh identity, ordering and animation timing.</summary>
    /// <param name="source">The original mesh and its unchanged primitive order.</param>
    /// <param name="sourceIndex">The mesh index before geometry recovery.</param>
    /// <param name="skinned">Whether any valid skin attachment requires bindings for every primitive.</param>
    /// <param name="metadata">Owned document provenance receiving this mesh's repairs.</param>
    /// <param name="token">Cancellation during primitive scans and reference copying.</param>
    /// <returns>The source mesh when unchanged, otherwise a replacement sharing unrepaired primitives.</returns>
    private static ModelMesh PrepareMesh(ModelMesh source, int sourceIndex, bool skinned, JsonArray metadata,
        CancellationToken token)
    {
        ModelMesh? result = null;
        var primitives = new JsonArray();
        for (var index = 0; index < source.Primitives.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var original = source.Primitives[index];
            var prepared = PreparePrimitive(original, index, skinned, primitives, token);
            if (!ReferenceEquals(original, prepared) && result is null)
            {
                result = new ModelMesh { Name = source.Name, FrameTimes = source.FrameTimes };
                for (var preceding = 0; preceding < index; preceding++)
                {
                    if ((preceding & 1023) == 0) token.ThrowIfCancellationRequested();
                    result.Primitives.Add(source.Primitives[preceding]);
                }
            }
            result?.Primitives.Add(prepared);
        }
        if (result is null) return source;
        metadata.Add(new JsonObject { ["sourceMesh"] = sourceIndex, ["primitives"] = primitives });
        return result;
    }

    /// <summary>Repairs parallel attribute lengths without changing geometry, indices, extras or complete binding values.</summary>
    /// <param name="source">The source primitive whose vertex count defines each attribute domain.</param>
    /// <param name="sourceIndex">The primitive's original index within its mesh.</param>
    /// <param name="skinned">Whether absent bindings require the palette-joint-zero default.</param>
    /// <param name="metadata">Owned mesh provenance receiving only changed attribute domains.</param>
    /// <param name="token">Cancellation during target scans and row copying.</param>
    /// <returns>The source primitive when unchanged, otherwise one borrowing geometry and unrepaired attributes.</returns>
    private static ModelPrimitive PreparePrimitive(ModelPrimitive source, int sourceIndex, bool skinned,
        JsonArray metadata, CancellationToken token)
    {
        var vertexCount = source.Vertices.Length;
        var skin = source.VertexSkin;
        JsonObject? skinMetadata = null;
        if (skin is not null ? skin.Count != vertexCount : skinned)
        {
            skinMetadata = RowCounts(skin?.Count ?? 0, vertexCount);
            skinMetadata["wasMissing"] = skin is null;
            skin = CopyRows(skin, vertexCount, new ModelVertexSkin(Vector4.Zero, Vector4.UnitX), token);
        }

        Vector3[][]? morphs = null;
        JsonArray? morphMetadata = null;
        for (var index = 0; index < source.MorphTargets.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var original = source.MorphTargets[index];
            if (original.Length != vertexCount)
            {
                if (morphs is null)
                {
                    morphs = new Vector3[source.MorphTargets.Count][];
                    for (var preceding = 0; preceding < index; preceding++)
                    {
                        if ((preceding & 1023) == 0) token.ThrowIfCancellationRequested();
                        morphs[preceding] = source.MorphTargets[preceding];
                    }
                }
                morphs[index] = CopyRows(original, vertexCount, Vector3.Zero, token);
                var counts = RowCounts(original.Length, vertexCount);
                counts["sourceTarget"] = index;
                morphMetadata ??= new JsonArray();
                morphMetadata.Add(counts);
            }
            else if (morphs is not null) morphs[index] = original;
        }

        if (skinMetadata is null && morphs is null) return source;
        var provenance = new JsonObject { ["sourcePrimitive"] = sourceIndex, ["vertexCount"] = vertexCount };
        if (skinMetadata is not null) provenance["skin"] = skinMetadata;
        if (morphMetadata is not null) provenance["morphTargets"] = morphMetadata;
        metadata.Add(provenance);
        return new ModelPrimitive
        {
            Name = source.Name,
            MaterialIndex = source.MaterialIndex,
            Vertices = source.Vertices,
            Indices = source.Indices,
            ExtrasJson = source.ExtrasJson,
            VertexSkin = skin,
            MorphTargets = morphs ?? source.MorphTargets
        };
    }

    /// <summary>Copies retained rows verbatim, appends missing defaults and ignores surplus source rows.</summary>
    /// <typeparam name="T">A morph delta or a complete skin binding, including its optional influence list.</typeparam>
    /// <param name="source">The unchanged attribute list, or null for entirely missing skin bindings.</param>
    /// <param name="rowCount">The primitive's complete vertex domain size.</param>
    /// <param name="defaultValue">The historical export value for a missing row.</param>
    /// <param name="token">Cancellation checked at bounded intervals during copying and default filling.</param>
    /// <returns>An owned array whose complete retained row values are unchanged.</returns>
    private static T[] CopyRows<T>(IReadOnlyList<T>? source, int rowCount, T defaultValue, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = new T[rowCount];
        var retained = Math.Min(source?.Count ?? 0, rowCount);
        for (var index = 0; index < rowCount; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            result[index] = index < retained ? source![index] : defaultValue;
        }
        return result;
    }

    /// <summary>Records exact source, copied, defaulted and discarded row counts for one repaired attribute domain.</summary>
    /// <param name="original">The original row count, with zero representing an absent skin list.</param>
    /// <param name="required">The primitive's vertex count before triangle recovery.</param>
    /// <returns>Owned count metadata whose retained plus defaulted count equals the required domain size.</returns>
    private static JsonObject RowCounts(int original, int required) => new()
    {
        ["originalRowCount"] = original,
        ["retainedRowCount"] = Math.Min(original, required),
        ["defaultedRowCount"] = Math.Max(required - original, 0),
        ["discardedRowCount"] = Math.Max(original - required, 0)
    };

    /// <summary>Copies every document field and collection except the separately populated mesh collection.</summary>
    /// <param name="source">The original document with unchanged hierarchy, skins, animations and diagnostics.</param>
    /// <param name="token">Cancellation while copying collection references.</param>
    /// <returns>A snapshot sharing source content that attribute preparation never modifies.</returns>
    private static LegacyModelDocument Snapshot(LegacyModelDocument source, CancellationToken token)
    {
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            ExtrasJson = source.ExtrasJson,
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        CopyCollection(source.Scenes, result.Scenes, token);
        CopyCollection(source.Nodes, result.Nodes, token);
        CopyCollection(source.Materials, result.Materials, token);
        CopyCollection(source.Textures, result.Textures, token);
        CopyCollection(source.Skins, result.Skins, token);
        CopyCollection(source.SkeletalAnimations, result.SkeletalAnimations, token);
        CopyCollection(source.Diagnostics, result.Diagnostics, token);
        CopyCollection(source.NativePreviewLimitations, result.NativePreviewLimitations, token);
        return result;
    }

    /// <summary>Retains collection order and values without an uninterruptible bulk copy.</summary>
    /// <typeparam name="T">An unchanged source collection element.</typeparam>
    /// <param name="source">The stable source collection.</param>
    /// <param name="destination">The snapshot's independently owned collection.</param>
    /// <param name="token">Cancellation checked at bounded intervals while copying.</param>
    private static void CopyCollection<T>(IReadOnlyList<T> source, List<T> destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        for (var index = 0; index < source.Count; index++)
        {
            if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
            destination.Add(source[index]);
        }
    }

    /// <summary>Copies source extras and rejects a reserved provenance collision before recording attribute repairs.</summary>
    /// <param name="source">The unchanged document with optional object-shaped extras.</param>
    /// <returns>An owned JSON object preserving every existing source property.</returns>
    /// <exception cref="InvalidDataException">The source metadata is not an object or already declares this policy.</exception>
    private static JsonObject SourceExtras(LegacyModelDocument source)
    {
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
            : new JsonObject();
        if (extras.ContainsKey(MetadataName))
            throw new InvalidDataException("Source metadata already declares AWE attribute defaults.");
        return extras;
    }
}
