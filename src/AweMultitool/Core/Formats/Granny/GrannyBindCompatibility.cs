using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Keeps historical glTF bind approximations separate from Granny's decoded native transforms.</summary>
internal static class GrannyBindCompatibility
{
    private const string UnresolvedBindLimitation =
        "An original Granny bind has no usable affine inverse; only its historical projected bind can be exported.";

    /// <summary>Computes the existing diagonal-scale fallback without modifying the authored matrix.</summary>
    /// <param name="source">A source scale/shear matrix in row-vector convention.</param>
    /// <returns>The original decomposable matrix, its decomposable diagonal, or the existing identity fallback.</returns>
    internal static Matrix4x4 ScaleShear(Matrix4x4 source)
    {
        if (Matrix4x4.Decompose(source, out _, out _, out _)) return source;
        var diagonal = Matrix4x4.CreateScale(source.M11, source.M22, source.M33);
        return Matrix4x4.Decompose(diagonal, out _, out _, out _) ? diagonal : Matrix4x4.Identity;
    }

    /// <summary>Projects explicitly recorded Granny bind overrides for the retained browser and ordinary interchange.</summary>
    /// <param name="source">The canonical prepared model, borrowed without modifying its hierarchy or buffers.</param>
    /// <param name="cancellationToken">Cancellation checked while scanning and copying nodes, palettes and provenance.</param>
    /// <returns>The original document if unchanged, otherwise a content snapshot with replacement nodes and skins.</returns>
    /// <exception cref="InvalidDataException">Provenance collides with the reserved policy or an override is inconsistent.</exception>
    /// <remarks>Geometry, textures and animation channels are reused. Original and projected matrices remain
    /// in output metadata. Exact native adaptation and file output retain original binds; an unresolved bind
    /// explicitly requires this compatibility projection.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasOverrides(source, cancellationToken)) return source;
        var nodes = new List<ModelNode>(source.Nodes.Count);
        var nodeMetadata = new JsonArray();
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = source.Nodes[index];
            if (node.LegacyExportTransform is not { } transform)
            {
                nodes.Add(node);
                continue;
            }
            if (node.LocalTrs is not null)
                throw new InvalidDataException("A Granny bind projection cannot replace an explicit animated TRS node.");
            var projected = new ModelNode
            {
                Name = node.Name,
                Transform = transform,
                MeshIndex = node.MeshIndex,
                SkinIndex = node.SkinIndex,
                Sky = node.Sky,
                Billboard = node.Billboard,
                Flipbook = node.Flipbook
            };
            foreach (var child in node.ChildNodeIndices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                projected.ChildNodeIndices.Add(child);
            }
            nodes.Add(projected);
            nodeMetadata.Add(new JsonObject { ["node"] = index, ["source"] = Matrix(node.Transform), ["projected"] = Matrix(transform) });
        }
        var skins = new List<ModelSkin>(source.Skins.Count);
        var skinMetadata = new JsonArray();
        for (var index = 0; index < source.Skins.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var skin = source.Skins[index];
            if (skin.LegacyExportInverseBindMatrices is not { } binds)
            {
                skins.Add(skin);
                continue;
            }
            if (binds.Length != skin.JointNodeIndices.Length)
                throw new InvalidDataException("A Granny bind projection must retain the complete joint palette.");
            skins.Add(new ModelSkin
            {
                Name = skin.Name,
                JointNodeIndices = skin.JointNodeIndices,
                JointNames = skin.JointNames,
                InverseBindMatrices = binds,
                SkeletonRootNodeIndex = skin.SkeletonRootNodeIndex
            });
            skinMetadata.Add(new JsonObject
            {
                ["skin"] = index,
                ["sourceInverseBinds"] = Matrices(skin.InverseBindMatrices, cancellationToken),
                ["projectedInverseBinds"] = Matrices(binds, cancellationToken)
            });
        }
        var extras = SourceExtras(source);
        if (extras.ContainsKey("aweGrannyBindCompatibility"))
            throw new InvalidDataException("Source metadata already declares Granny bind compatibility.");
        extras.Add("aweGrannyBindCompatibility", new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "diagonal-scale-bind",
            ["nodes"] = nodeMetadata,
            ["skins"] = skinMetadata
        });
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            ExtrasJson = SceneJson.Serialize(extras),
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        result.Nodes.AddRange(nodes);
        result.Skins.AddRange(skins);
        result.Scenes.AddRange(source.Scenes);
        result.Meshes.AddRange(source.Meshes);
        result.Materials.AddRange(source.Materials);
        result.Textures.AddRange(source.Textures);
        foreach (var animation in source.SkeletalAnimations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (animation.LegacyExportError is { } failure) throw new InvalidDataException(failure);
            if (animation.LegacyExportTracks is not { } tracks)
            {
                result.SkeletalAnimations.Add(animation);
                continue;
            }
            var projected = new ModelSkeletalAnimation { Name = animation.Name, Duration = animation.Duration };
            projected.Tracks.AddRange(tracks);
            projected.MatrixTracks.AddRange(animation.MatrixTracks);
            // A basis-only native clip may have no historical channels after projection.
            if (projected.Tracks.Count > 0 || projected.MatrixTracks.Count > 0)
                result.SkeletalAnimations.Add(projected);
        }
        result.Diagnostics.AddRange(source.Diagnostics);
        var resolvedBind = ResolvesRecordedBinds(source, result, extras, cancellationToken);
        foreach (var limitation in source.NativePreviewLimitations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!resolvedBind || limitation != UnresolvedBindLimitation)
                result.NativePreviewLimitations.Add(limitation);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Recognizes only recorded unresolved binds whose actual projected joint paths and inverse palettes are usable.</summary>
    /// <param name="source">The original model that remains inadmissible for exact native presentation.</param>
    /// <param name="projected">The export snapshot after every explicit local and inverse-bind override.</param>
    /// <param name="extras">Source provenance retained in the snapshot without modification.</param>
    /// <param name="cancellationToken">Cancellation checked throughout hierarchy and joint validation.</param>
    /// <returns>Whether the specific unresolved-bind limitation was resolved for export; unknown or incomplete evidence retains it.</returns>
    private static bool ResolvesRecordedBinds(LegacyModelDocument source, LegacyModelDocument projected, JsonObject extras,
        CancellationToken cancellationToken)
    {
        if (!source.RequiresLegacyBindExport || !source.NativePreviewLimitations.Contains(UnresolvedBindLimitation) ||
            extras["aweGrannyUnresolvedBind"] is not JsonObject record ||
            record["version"] is not JsonValue version || !version.TryGetValue<int>(out var revision) || revision != 1 ||
            record["nodes"] is not JsonArray { Count: > 0 } entries) return false;
        var parents = Enumerable.Repeat(-1, projected.Nodes.Count).ToArray();
        for (var index = 0; index < projected.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var child in projected.Nodes[index].ChildNodeIndices)
            {
                if ((uint)child >= (uint)parents.Length || parents[child] != -1) return false;
                parents[child] = index;
            }
        }
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is not JsonObject item || item["node"] is not JsonValue nodeValue ||
                !nodeValue.TryGetValue<int>(out var node) || (uint)node >= (uint)projected.Nodes.Count ||
                !TryMatrix(item["sourceWorld"], out var originalWorld) ||
                SceneAffineTransform.TryInvert(originalWorld, out _) ||
                !TryMatrix(item["projectedWorld"], out var projectedWorld) ||
                !TryMatrix(item["projectedInverse"], out var recordedInverse) ||
                !Gr2ModelBuilder.TryResolveInverseBind(projectedWorld, recordedInverse, out var verifiedInverse) ||
                verifiedInverse != recordedInverse)
                return false;
            var found = false;
            foreach (var skin in projected.Skins)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var joint = 0; joint < skin.JointNodeIndices.Length; joint++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (skin.JointNodeIndices[joint] != node) continue;
                    if ((uint)joint >= (uint)skin.InverseBindMatrices.Length || skin.InverseBindMatrices[joint] != recordedInverse ||
                        !HasProjectedJointPath(source, projected, parents, skin, node, recordedInverse, cancellationToken))
                        return false;
                    found = true;
                }
            }
            if (!found) return false;
        }
        return true;
    }

    /// <summary>Verifies an actual projected GR2 joint world against its recorded inverse within the decoded skeleton.</summary>
    /// <param name="source">The original hierarchy, borrowed for comparison only.</param>
    /// <param name="projected">The hierarchy with explicit compatibility transforms applied.</param>
    /// <param name="parents">The unambiguous parent of every node, or minus one for roots.</param>
    /// <param name="skin">The complete palette whose joint nodes have explicit animated TRS parents.</param>
    /// <param name="node">The recorded unresolved joint.</param>
    /// <param name="inverse">The projected inverse recorded by the source builder.</param>
    /// <param name="cancellationToken">Cancellation checked for each ancestor.</param>
    /// <returns>False for unknown skeleton layouts, unchanged paths, cycles or a bind that still disagrees with the actual projection.</returns>
    /// <remarks>Model placement and Y-up conversion sit outside the skeleton-relative inverse-bind domain.
    /// The production GR2 layout pairs each raw scale/shear joint with an animated TRS parent; limiting traversal
    /// to those pairs also handles multiple skeleton roots without treating placement as part of a bone bind.</remarks>
    private static bool HasProjectedJointPath(LegacyModelDocument source, LegacyModelDocument projected, int[] parents, ModelSkin skin,
        int node, Matrix4x4 inverse, CancellationToken cancellationToken)
    {
        var skeleton = new HashSet<int>();
        foreach (var joint in skin.JointNodeIndices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)joint >= (uint)parents.Length) return false;
            var parent = parents[joint];
            if (parent < 0 || projected.Nodes[joint].LocalTrs is not null || projected.Nodes[parent].LocalTrs is null) return false;
            skeleton.Add(joint);
            skeleton.Add(parent);
        }
        var changed = false;
        var originalWorld = Matrix4x4.Identity;
        var projectedWorld = Matrix4x4.Identity;
        for (var depth = 0; node >= 0 && skeleton.Contains(node); depth++, node = parents[node])
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth >= parents.Length || !SceneAffineTransform.TryInvert(projected.Nodes[node].Transform, out _)) return false;
            originalWorld *= source.Nodes[node].Transform;
            projectedWorld *= projected.Nodes[node].Transform;
            changed |= source.Nodes[node].Transform != projected.Nodes[node].Transform;
        }
        return changed && !SceneAffineTransform.TryInvert(originalWorld, out _) &&
            Gr2ModelBuilder.TryResolveInverseBind(projectedWorld, inverse, out var verified) && verified == inverse;
    }

    /// <summary>Reads complete finite affine matrices from the internal versioned bind-provenance record.</summary>
    /// <param name="value">Sixteen numeric row-vector components.</param>
    /// <param name="matrix">The validated matrix on success, otherwise the default matrix.</param>
    /// <returns>Whether the record is complete and represents a finite affine matrix.</returns>
    private static bool TryMatrix(JsonNode? value, out Matrix4x4 matrix)
    {
        matrix = default;
        if (value is not JsonArray { Count: 16 } components) return false;
        Span<float> values = stackalloc float[16];
        for (var index = 0; index < values.Length; index++)
            if (components[index] is not JsonValue component || !component.TryGetValue<float>(out values[index])) return false;
        matrix = new Matrix4x4(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11], values[12], values[13], values[14], values[15]);
        return SceneAffineTransform.IsFiniteAffine(matrix);
    }

    /// <summary>Records historical model-placement projection without replacing the exact native placement.</summary>
    /// <param name="document">The owned in-progress model receiving compatibility provenance.</param>
    /// <param name="nodeIndex">The just-appended placement node's stable source index.</param>
    /// <param name="source">The original full placement matrix.</param>
    /// <param name="projected">The existing placement used only by compatibility export.</param>
    internal static void RecordPlacement(LegacyModelDocument document, int nodeIndex, Matrix4x4 source, Matrix4x4 projected)
    {
        document.ExtrasJson = RecordPlacement(document.ExtrasJson, nodeIndex, source, projected);
    }

    /// <summary>Appends the existing placement provenance without requiring a model document.</summary>
    /// <param name="extrasJson">Existing object-shaped source metadata, preserved when the matrices are equal.</param>
    /// <param name="nodeIndex">The original placement node index.</param>
    /// <param name="source">The complete authored placement.</param>
    /// <param name="projected">The historical compatibility placement.</param>
    /// <returns>The unchanged or extended metadata using the existing schema and validation.</returns>
    internal static string? RecordPlacement(string? extrasJson, int nodeIndex, Matrix4x4 source, Matrix4x4 projected)
    {
        if (source == projected) return extrasJson;
        var extras = SourceExtras(extrasJson);
        const string key = "aweGrannyPlacementCompatibility";
        if (extras[key] is not JsonObject protocol)
        {
            if (extras.ContainsKey(key)) throw new InvalidDataException("Granny placement provenance must be an object.");
            protocol = new JsonObject { ["version"] = 1, ["nodes"] = new JsonArray() };
            extras.Add(key, protocol);
        }
        if (protocol["nodes"] is not JsonArray nodes)
            throw new InvalidDataException("Granny placement provenance requires a node array.");
        nodes.Add(new JsonObject { ["node"] = nodeIndex, ["source"] = Matrix(source), ["projected"] = Matrix(projected) });
        return SceneJson.Serialize(extras);
    }

    /// <summary>Records an original bind without a usable inverse while retaining its historical projected export.</summary>
    /// <param name="document">The owned model that must use legacy bind export and reject native source admission.</param>
    /// <param name="nodeIndex">The original scale/shear joint node index.</param>
    /// <param name="boneIndex">The original bone ordinal in its skeleton.</param>
    /// <param name="boneName">The authored bone identity.</param>
    /// <param name="sourceWorld">The finite original affine bind world whose inverse cannot be represented.</param>
    /// <param name="projectedWorld">The historical projected bind world.</param>
    /// <param name="projectedInverse">The valid historical inverse retained only for compatibility export.</param>
    /// <exception cref="InvalidDataException">Existing unresolved-bind provenance has an invalid shape.</exception>
    internal static void RecordUnresolvedBind(LegacyModelDocument document, int nodeIndex, int boneIndex, string boneName,
        Matrix4x4 sourceWorld, Matrix4x4 projectedWorld, Matrix4x4 projectedInverse)
    {
        var prepared = RecordUnresolvedBind(document.ExtrasJson, document.NativePreviewLimitations, nodeIndex,
            boneIndex, boneName, sourceWorld, projectedWorld, projectedInverse);
        document.ExtrasJson = prepared.ExtrasJson;
        document.RequiresLegacyBindExport |= prepared.RequiresLegacyBindExport;
    }

    /// <summary>Prepares the existing unresolved-bind provenance and admission limitation without a document.</summary>
    /// <param name="extrasJson">Existing object-shaped source metadata.</param>
    /// <param name="limitations">The destination for the existing deduplicated native limitation.</param>
    /// <param name="nodeIndex">The original matrix-joint node index.</param>
    /// <param name="boneIndex">The original skeleton palette index.</param>
    /// <param name="boneName">The authored joint identity.</param>
    /// <param name="sourceWorld">The original finite affine world transform without a usable inverse.</param>
    /// <param name="projectedWorld">The historical usable world transform.</param>
    /// <param name="projectedInverse">Its corresponding historical inverse.</param>
    /// <returns>Existing-schema metadata and the required compatibility-only admission flag.</returns>
    /// <exception cref="InvalidDataException">Existing provenance has an incompatible shape.</exception>
    internal static (string ExtrasJson, bool RequiresLegacyBindExport) RecordUnresolvedBind(string? extrasJson,
        List<string> limitations, int nodeIndex, int boneIndex, string boneName,
        Matrix4x4 sourceWorld, Matrix4x4 projectedWorld, Matrix4x4 projectedInverse)
    {
        var extras = SourceExtras(extrasJson);
        const string key = "aweGrannyUnresolvedBind";
        if (extras[key] is not JsonObject protocol)
        {
            if (extras.ContainsKey(key)) throw new InvalidDataException("Granny unresolved-bind provenance must be an object.");
            protocol = new JsonObject { ["version"] = 1, ["nodes"] = new JsonArray() };
            extras.Add(key, protocol);
        }
        if (protocol["nodes"] is not JsonArray nodes)
            throw new InvalidDataException("Granny unresolved-bind provenance requires a node array.");
        nodes.Add(new JsonObject
        {
            ["node"] = nodeIndex,
            ["bone"] = boneIndex,
            ["name"] = boneName,
            ["sourceWorld"] = Matrix(sourceWorld),
            ["projectedWorld"] = Matrix(projectedWorld),
            ["projectedInverse"] = Matrix(projectedInverse)
        });
        var serialized = SceneJson.Serialize(extras);
        if (!limitations.Contains(UnresolvedBindLimitation)) limitations.Add(UnresolvedBindLimitation);
        return (serialized, true);
    }

    /// <summary>Checks explicit source overrides without allocating a compatibility snapshot for ordinary models.</summary>
    /// <param name="source">The stable prepared model.</param>
    /// <param name="cancellationToken">Cancellation checked for every node and palette.</param>
    /// <returns>Whether at least one transform or inverse-bind palette differs in historical output.</returns>
    private static bool HasOverrides(LegacyModelDocument source, CancellationToken cancellationToken)
    {
        foreach (var animation in source.SkeletalAnimations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (animation.LegacyExportTracks is not null || animation.LegacyExportError is not null) return true;
        }
        foreach (var node in source.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.LegacyExportTransform is not null) return true;
        }
        foreach (var skin in source.Skins)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (skin.LegacyExportInverseBindMatrices is not null) return true;
        }
        return false;
    }

    /// <summary>Copies object-shaped source metadata without replacing named provenance fields.</summary>
    /// <param name="source">The source with optional JSON metadata.</param>
    /// <returns>An owned object retaining existing fields.</returns>
    private static JsonObject SourceExtras(LegacyModelDocument source) => SourceExtras(source.ExtrasJson);

    /// <summary>Reads the existing optional source object without changing its metadata validation rules.</summary>
    /// <param name="extrasJson">Original immutable source metadata.</param>
    /// <returns>An independent object ready for an additive provenance row.</returns>
    private static JsonObject SourceExtras(string? extrasJson) => extrasJson is { } json
        ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
        : new JsonObject();

    /// <summary>Copies all inverse-bind matrices in palette order under cancellation.</summary>
    /// <param name="values">The complete source or projected palette.</param>
    /// <param name="cancellationToken">Cancellation checked at each matrix.</param>
    /// <returns>An owned JSON array without decomposition or rounding.</returns>
    private static JsonArray Matrices(IReadOnlyList<Matrix4x4> values, CancellationToken cancellationToken)
    {
        var result = new JsonArray();
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(Matrix(value));
        }
        return result;
    }

    /// <summary>Copies sixteen row-vector components, retaining original shear and translation.</summary>
    /// <param name="value">The complete source or projected affine matrix.</param>
    /// <returns>Owned numeric components in model order.</returns>
    private static JsonArray Matrix(Matrix4x4 value) => new(value.M11, value.M12, value.M13, value.M14,
        value.M21, value.M22, value.M23, value.M24, value.M31, value.M32, value.M33, value.M34,
        value.M41, value.M42, value.M43, value.M44);
}
