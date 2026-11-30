using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Restores AWE's legacy viewer GLB effects through shared native scene contracts.</summary>
/// <remarks>The shared importer remains the owner of standard glTF parsing and validation. This adapter reads
/// only AWE's authored extras, preserves original node/accessor identities, and never rewrites source GLB bytes.</remarks>
internal static class AweGlbMetadataAdapter
{
    /// <summary>Applies camera-facing, sky, flipbook, additive and full-matrix semantics after standard GLB import.</summary>
    /// <param name="imported">The fully validated shared scene for these exact source bytes.</param>
    /// <param name="completeGlb">The admitted original GLB, retained unchanged for passthrough export.</param>
    /// <param name="cancellationToken">Source preparation cancellation, checked while reading metadata and assembling the scene.</param>
    /// <returns>An immutable scene sharing unchanged geometry/images while retaining the declared legacy behavior.</returns>
    /// <exception cref="InvalidDataException">Legacy metadata, references, or animation domains are malformed or contradictory.</exception>
    /// <exception cref="NotSupportedException">A declared legacy revision or behavior has no faithful native representation.</exception>
    /// <exception cref="OperationCanceledException">The source or selected preparation was canceled.</exception>
    internal static ModelDocument Apply(ModelDocument imported, ReadOnlyMemory<byte> completeGlb,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(imported);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (completeGlb.Length < 20) throw new InvalidDataException("The legacy GLB header is incomplete.");
            var jsonLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(completeGlb.Span[12..]));
            using var json = JsonDocument.Parse(completeGlb.Slice(20, jsonLength), new JsonDocumentOptions { MaxDepth = 64 });
            return ApplyCore(imported, json.RootElement, completeGlb, cancellationToken);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or
            OverflowException or IndexOutOfRangeException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Invalid AWE GLB metadata: " + error.Message, error);
        }
    }

    /// <summary>Combines typed legacy effects with the shared importer's original indices, bindings and source metadata.</summary>
    /// <param name="imported">The standard scene with owned mesh, skin and image data.</param>
    /// <param name="root">The already admitted original JSON graph.</param>
    /// <param name="completeGlb">The same original bytes used for bounded matrix accessors.</param>
    /// <param name="token">Cancellation checked throughout metadata conversion.</param>
    /// <returns>The standard scene unchanged when no legacy behavior exists, otherwise a validated owned graph.</returns>
    private static ModelDocument ApplyCore(ModelDocument imported, JsonElement root, ReadOnlyMemory<byte> completeGlb,
        CancellationToken token)
    {
        var animations = AweGlbMatrixAnimationReader.Read(imported, root, completeGlb, token);
        var matrixNodes = new HashSet<int>();
        var componentNodes = new HashSet<int>();
        foreach (var animation in animations)
        {
            foreach (var track in animation.MatrixTracks)
            {
                token.ThrowIfCancellationRequested();
                matrixNodes.Add(track.NodeIndex);
            }
            foreach (var track in animation.TransformTracks)
            {
                token.ThrowIfCancellationRequested();
                if (track.State != SceneAnimationChannelState.NotDriven) componentNodes.Add(track.NodeIndex);
            }
            foreach (var track in animation.EulerRotationTracks)
            {
                token.ThrowIfCancellationRequested();
                componentNodes.Add(track.NodeIndex);
            }
            foreach (var basis in animation.TransformBases)
            {
                token.ThrowIfCancellationRequested();
                componentNodes.Add(basis.NodeIndex);
            }
        }
        var nodes = imported.Nodes.ToArray();
        var changed = !ReferenceEquals(animations, imported.Animations);
        var maximumPeriodMs = 0f;
        for (var index = 0; index < nodes.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var originalNode = root.GetProperty("nodes")[index];
            var presentation = ReadPresentation(originalNode, ref maximumPeriodMs);
            var node = nodes[index];
            if (presentation is not null && TryExtra(originalNode, "multitoolNodePresentation", out _))
            {
                RequireMatchingPresentation(originalNode, presentation, node.Presentation);
                presentation = node.Presentation;
            }
            var matrixTarget = matrixNodes.Contains(index);
            if (presentation is null && !matrixTarget) continue;
            presentation ??= node.Presentation;
            // Separate clips may drive the same node through full matrices or authored components.
            // Preserve required components without decomposing matrix-only legacy targets.
            nodes[index] = (!matrixTarget || componentNodes.Contains(index)) && node.LocalTrs is { } trs
                ? new SceneNode(node.Name, trs, node.Children, node.MeshIndex, node.ExtrasJson, node.SkinIndex,
                    presentation, node.MorphWeights, node.CameraIndex)
                {
                    Visible = node.Visible,
                    Role = node.Role,
                    Billboard = node.Billboard,
                    RestPoseProvenance = node.RestPoseProvenance,
                    WorldComposition = node.WorldComposition
                }
                : new SceneNode(node.Name, node.LocalTransform, node.Children, node.MeshIndex, node.ExtrasJson,
                    node.SkinIndex, presentation, node.MorphWeights, node.CameraIndex)
                {
                    Visible = node.Visible,
                    Role = node.Role,
                    Billboard = node.Billboard,
                    RestPoseProvenance = node.RestPoseProvenance,
                    WorldComposition = node.WorldComposition
                };
            changed = true;
        }
        var materials = imported.Materials.ToArray();
        // Shared appends an implicit default material after the authored material indices.
        var authoredMaterials = root.TryGetProperty("materials", out var materialArray) ? materialArray.GetArrayLength() : 0;
        for (var index = 0; index < authoredMaterials; index++)
        {
            token.ThrowIfCancellationRequested();
            if (!TryExtra(materialArray[index], "blend", out var blend)) continue;
            if (blend.ValueKind != JsonValueKind.String) throw new InvalidDataException("An AWE material blend tag must be a string.");
            if (blend.GetString() != "add") throw new NotSupportedException("The AWE GLB blend tag is unsupported.");
            if (TryExtra(materialArray[index], "multitoolMaterialPresentation", out _) &&
                materials[index].AlphaMode != SceneAlphaMode.Additive)
                throw new InvalidDataException("The AWE blend tag conflicts with canonical shared material presentation.");
            materials[index] = WithAdditiveBlend(materials[index]);
            changed = true;
        }
        if (!changed) return imported;
        if (maximumPeriodMs > 0)
        {
            var clips = animations.ToList();
            if (AweFlipbookPlayback.Prepare(imported.Name, maximumPeriodMs, clips, token) is { } reason)
                throw new NotSupportedException(reason);
            animations = clips;
        }
        var result = new ModelDocument(imported.SourceFormat, imported.Name, imported.Scenes, nodes, imported.Meshes,
            materials, imported.Images, imported.Samplers, animations, imported.DefaultSceneIndex,
            imported.SourceIdentity, imported.ExtrasJson, imported.Skins, imported.Diagnostics, imported.Units,
            imported.SourceBasis, imported.NativeStates, imported.LayerSets, imported.Palettes, imported.Cameras)
        { SourceProvenance = imported.SourceProvenance, ReflectedFaces = imported.ReflectedFaces };
        SceneValidation.ValidatePose(result, token);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Rejects conflicting aliases while retaining canonical fields absent from a partial legacy declaration.</summary>
    /// <param name="original">The original node JSON containing both metadata protocols.</param>
    /// <param name="legacy">The already validated legacy values, with defaults for undeclared fields.</param>
    /// <param name="canonical">The shared importer's canonical node presentation.</param>
    /// <exception cref="InvalidDataException">A declared legacy field contradicts the shared presentation protocol.</exception>
    private static void RequireMatchingPresentation(JsonElement original, SceneNodePresentation legacy,
        SceneNodePresentation? canonical)
    {
        if ((TryExtra(original, "sky", out _) && legacy.IsSky != (canonical?.IsSky ?? false)) ||
            (TryExtra(original, "billboard", out _) && legacy.Billboard != (canonical?.Billboard ?? SceneBillboardMode.None)))
            throw new InvalidDataException("AWE node tags conflict with canonical shared presentation.");
        if (!TryExtra(original, "flipbook", out _)) return;
        var first = legacy.Flipbook;
        var second = canonical?.Flipbook;
        // These are two declarations of the same authored period, so approximate equality would hide a conflict.
#pragma warning disable S1244 // Protocol identity requires exact equality, not a tolerance for computed measurements.
        if (first is null || second is null || first.GroupIdentity != second.GroupIdentity ||
            first.FrameIndex != second.FrameIndex || first.FrameCount != second.FrameCount ||
            !first.PeriodSeconds.Equals(second.PeriodSeconds))
            throw new InvalidDataException("The AWE flipbook tag conflicts with canonical shared presentation.");
#pragma warning restore S1244
    }

    /// <summary>Maps original AWE extras without flattening hierarchy, changing placement or inferring behavior from labels.</summary>
    /// <param name="node">One original node JSON object.</param>
    /// <param name="maximumPeriodMs">Receives the greatest original Float32 millisecond period for transport controls.</param>
    /// <returns>Typed camera and visibility rules, or null when no legacy rule is authored.</returns>
    private static SceneNodePresentation? ReadPresentation(JsonElement node, ref float maximumPeriodMs)
    {
        var hasSky = TryExtra(node, "sky", out var sky);
        var hasBillboard = TryExtra(node, "billboard", out var billboard);
        var hasFlipbook = TryExtra(node, "flipbook", out var flipbook);
        if (!hasSky && !hasBillboard && !hasFlipbook) return null;
        var mode = hasBillboard ? billboard.GetString() switch
        {
            "axial" => SceneBillboardMode.AxialY,
            "spherical" => SceneBillboardMode.CameraPlane,
            _ => throw new NotSupportedException("The AWE GLB billboard tag is unsupported.")
        } : SceneBillboardMode.None;
        return new SceneNodePresentation(hasSky && sky.GetBoolean(), mode,
            hasFlipbook ? ReadFlipbook(flipbook, ref maximumPeriodMs) : null);
    }

    /// <summary>Parses the legacy numeric group/frame/count/period tag using AWE's original Float32 millisecond domain.</summary>
    /// <param name="tag">The authored compact string, interpreted with invariant culture.</param>
    /// <param name="maximumPeriodMs">Receives the largest valid source period without altering individual frames.</param>
    /// <returns>The exact group membership and corresponding double-precision seconds.</returns>
    private static SceneFlipbookFrame ReadFlipbook(JsonElement tag, ref float maximumPeriodMs)
    {
        if (tag.ValueKind != JsonValueKind.String) throw new InvalidDataException("An AWE flipbook tag must be a string.");
        var parts = tag.GetString()!.Split(':');
        if (parts.Length != 4 ||
            !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var group) ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var frame) ||
            !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ||
            !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var periodMs) ||
            !float.IsFinite(periodMs) || periodMs <= 0 || (float)(periodMs / 1000d) <= 0)
            throw new InvalidDataException("An AWE flipbook requires group:frame:count:positive-periodMs.");
        var result = new SceneFlipbookFrame(group.ToString(CultureInfo.InvariantCulture), frame, count, periodMs / 1000d);
        maximumPeriodMs = Math.Max(maximumPeriodMs, periodMs);
        return result;
    }

    /// <summary>Reads one semantic extra while refusing duplicate declarations instead of silently choosing the last.</summary>
    /// <param name="owner">The node or material that owns the legacy key.</param>
    /// <param name="name">The exact legacy key; unrelated extras stay opaque in shared source metadata.</param>
    /// <param name="result">The original property when found.</param>
    /// <returns>Whether the object declares this behavior.</returns>
    private static bool TryExtra(JsonElement owner, string name, out JsonElement result)
    {
        result = default;
        if (!owner.TryGetProperty("extras", out var extras) || extras.ValueKind != JsonValueKind.Object) return false;
        var found = false;
        foreach (var property in extras.EnumerateObject())
        {
            if (!property.NameEquals(name)) continue;
            if (found) throw new InvalidDataException($"Duplicate AWE GLB '{name}' metadata.");
            found = true;
            result = property.Value;
        }
        return found;
    }

    /// <summary>Restores legacy source-alpha/one addition while preserving portable factors and exact animated layer identity.</summary>
    /// <param name="source">The shared importer's complete material, including independent lighting-map bindings.</param>
    /// <returns>An immutable material with its alpha mode and corresponding source alpha declarations replaced together.</returns>
    private static SceneMaterial WithAdditiveBlend(SceneMaterial source) => source.Source is { } declared
        ? SceneMaterial.FromSource(source.Name, declared, AdditiveState(source.RenderState), source.ExtrasJson)
        : new(source.Name, source.BaseColor,
        source.Texture, SceneAlphaMode.Additive, source.AlphaCutoff, source.DoubleSided, source.Unlit, source.ExtrasJson)
        {
            LightingModel = source.LightingModel,
            NormalTexture = source.NormalTexture,
            NormalScale = source.NormalScale,
            MetallicRoughnessTexture = source.MetallicRoughnessTexture,
            MetallicFactor = source.MetallicFactor,
            RoughnessFactor = source.RoughnessFactor,
            SpecularTexture = source.SpecularTexture,
            SpecularFactor = source.SpecularFactor,
            SpecularColorTexture = source.SpecularColorTexture,
            SpecularColorFactor = source.SpecularColorFactor,
            OcclusionTexture = source.OcclusionTexture,
            OcclusionStrength = source.OcclusionStrength,
            EmissiveTexture = source.EmissiveTexture,
            EmissiveFactor = source.EmissiveFactor,
            EmissiveStrength = source.EmissiveStrength,
            IndexOfRefraction = source.IndexOfRefraction,
            TransmissionFactor = source.TransmissionFactor,
            TransmissionTexture = source.TransmissionTexture,
            Source = source.Source,
            RenderState = AdditiveState(source.RenderState)
        };

    /// <summary>Updates declared source alpha algebra without losing unrelated original raster declarations.</summary>
    /// <param name="state">Existing prepared source state, or null for an ordinary portable material.</param>
    /// <returns>Source-alpha/one RGB and one/one alpha blending, retaining the original independent raster fields.</returns>
    private static SceneRenderState? AdditiveState(SceneRenderState? state)
    {
        if (state is null) return null;
        var color = new SceneBlendEquation(new SceneBlendTerm(Vector4.Zero, Vector4.One, SceneBlendInput.SourceAlpha),
            SceneBlendTerm.One);
        var alpha = new SceneBlendEquation(SceneBlendTerm.One, SceneBlendTerm.One);
        return new SceneRenderState(new SceneBlendState(color, alpha),
            new SceneAlphaTest(SceneCompareFunction.Always, 0, enabled: false), state.Depth, state.Stencil,
            state.Cull, state.FrontFace, state.DrawOrder, state.VertexColorUse, state.ViewAngleOpacity);
    }
}
