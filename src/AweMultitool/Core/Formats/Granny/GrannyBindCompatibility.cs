using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Keeps historical glTF bind approximations separate from Granny's decoded native transforms.</summary>
internal static class GrannyBindCompatibility
{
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
    internal static ModelDocument Prepare(ModelDocument source, CancellationToken cancellationToken)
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
            var projected = new ModelNode { Name = node.Name, Transform = transform, MeshIndex = node.MeshIndex,
                SkinIndex = node.SkinIndex, Sky = node.Sky, Billboard = node.Billboard, Flipbook = node.Flipbook };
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
            skins.Add(new ModelSkin { Name = skin.Name, JointNodeIndices = skin.JointNodeIndices, JointNames = skin.JointNames,
                InverseBindMatrices = binds, SkeletonRootNodeIndex = skin.SkeletonRootNodeIndex });
            skinMetadata.Add(new JsonObject { ["skin"] = index,
                ["sourceInverseBinds"] = Matrices(skin.InverseBindMatrices, cancellationToken),
                ["projectedInverseBinds"] = Matrices(binds, cancellationToken) });
        }
        var extras = SourceExtras(source);
        if (extras.ContainsKey("aweGrannyBindCompatibility"))
            throw new InvalidDataException("Source metadata already declares Granny bind compatibility.");
        extras.Add("aweGrannyBindCompatibility", new JsonObject { ["version"] = 1,
            ["policy"] = "diagonal-scale-bind", ["nodes"] = nodeMetadata, ["skins"] = skinMetadata });
        var result = new ModelDocument { Name = source.Name, SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity, AnimationSourceIdentity = source.AnimationSourceIdentity,
            ExtrasJson = SceneJson.Serialize(extras), Animation = source.Animation, TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport };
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
        result.NativePreviewLimitations.AddRange(source.NativePreviewLimitations);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Records historical model-placement projection without replacing the exact native placement.</summary>
    /// <param name="document">The owned in-progress model receiving compatibility provenance.</param>
    /// <param name="nodeIndex">The just-appended placement node's stable source index.</param>
    /// <param name="source">The original full placement matrix.</param>
    /// <param name="projected">The existing placement used only by compatibility export.</param>
    internal static void RecordPlacement(ModelDocument document, int nodeIndex, Matrix4x4 source, Matrix4x4 projected)
    {
        if (source == projected) return;
        var extras = SourceExtras(document);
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
        document.ExtrasJson = SceneJson.Serialize(extras);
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
    internal static void RecordUnresolvedBind(ModelDocument document, int nodeIndex, int boneIndex, string boneName,
        Matrix4x4 sourceWorld, Matrix4x4 projectedWorld, Matrix4x4 projectedInverse)
    {
        var extras = SourceExtras(document);
        const string key = "aweGrannyUnresolvedBind";
        if (extras[key] is not JsonObject protocol)
        {
            if (extras.ContainsKey(key)) throw new InvalidDataException("Granny unresolved-bind provenance must be an object.");
            protocol = new JsonObject { ["version"] = 1, ["nodes"] = new JsonArray() };
            extras.Add(key, protocol);
        }
        if (protocol["nodes"] is not JsonArray nodes)
            throw new InvalidDataException("Granny unresolved-bind provenance requires a node array.");
        nodes.Add(new JsonObject { ["node"] = nodeIndex, ["bone"] = boneIndex, ["name"] = boneName,
            ["sourceWorld"] = Matrix(sourceWorld), ["projectedWorld"] = Matrix(projectedWorld),
            ["projectedInverse"] = Matrix(projectedInverse) });
        document.ExtrasJson = SceneJson.Serialize(extras);
        document.RequiresLegacyBindExport = true;
        const string limitation = "An original Granny bind has no usable affine inverse; only its historical projected bind can be exported.";
        if (!document.NativePreviewLimitations.Contains(limitation)) document.NativePreviewLimitations.Add(limitation);
    }

    /// <summary>Checks explicit source overrides without allocating a compatibility snapshot for ordinary models.</summary>
    /// <param name="source">The stable prepared model.</param>
    /// <param name="cancellationToken">Cancellation checked for every node and palette.</param>
    /// <returns>Whether at least one transform or inverse-bind palette differs in historical output.</returns>
    private static bool HasOverrides(ModelDocument source, CancellationToken cancellationToken)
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
    private static JsonObject SourceExtras(ModelDocument source) => source.ExtrasJson is { } json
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
