// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Composes Granny 2's prepared instances and exact rigs directly into an owned Shared scene.</summary>
/// <remarks>Format interpretation remains in Gr2ModelBuilder. Compatibility encoding is lazy and never changes
/// the native scene or its separate full file-export cache.</remarks>
internal static class Gr2ModelAppearanceBuilder
{
    /// <summary>Invalidates cached appearance when embedded texture decoding or material preparation changes.</summary>
    internal const string Profile = "awt-gr2-appearance-bink-textures-v2-authored-palette-v1";

    /// <summary>Builds a native appearance from one borrowed model tree and optional semantic animation clips.</summary>
    /// <param name="model">The original parsed model, borrowed until preparation returns.</param>
    /// <param name="name">The presentation name, separate from source identity.</param>
    /// <param name="resolver">External art resolution, preceding embedded decoding under Granny 2's existing policy.</param>
    /// <param name="proprietaryDecoder">Optional embedded codec used before the ordinary Granny 2 decoder.</param>
    /// <param name="animations">Explicitly supplied clips; no nearby animation source is discovered.</param>
    /// <param name="sourceIdentity">Exact model identity, when known.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity, when known.</param>
    /// <param name="cancellationToken">Cancels preparation, copying and validation.</param>
    /// <returns>An owned Shared scene, or null when no renderable model exists.</returns>
    /// <exception cref="NotSupportedException">The existing native profile cannot represent the prepared source.</exception>
    internal static ModelDocument? Build(Gr2TypeTree model, string name,
        Func<string, ModelTexture?>? resolver = null,
        Func<Gr2Object, string, ModelTexture?>? proprietaryDecoder = null,
        IReadOnlyList<Gr2AnimationClip>? animations = null, string? sourceIdentity = null,
        string? animationSourceIdentity = null, CancellationToken cancellationToken = default)
    {
        var parts = Gr2ModelBuilder.PrepareModel(model, name, resolver, proprietaryDecoder, animations,
            sourceIdentity, animationSourceIdentity, cancellationToken);
        return parts is null ? null : Compose(parts,
            Gr2AppearanceMetadata.Capture(model, null, sourceIdentity, animationSourceIdentity, cancellationToken),
            cancellationToken);
    }

    /// <summary>Retains the complete prepared model with encoded texture constituents and unresolved material selection.</summary>
    /// <param name="model">Borrowed reflected model tables.</param>
    /// <param name="name">The original model label.</param>
    /// <param name="resolver">Returns ordered owned external candidates without decoding pixels.</param>
    /// <param name="animations">Explicitly selected semantic clips, or null for the rest pose.</param>
    /// <param name="sourceIdentity">The exact model source occurrence.</param>
    /// <param name="animationSourceIdentity">The exact separate animation occurrence, when selected.</param>
    /// <param name="cancellationToken">Cancels preparation and source-state copying.</param>
    /// <returns>A complete structural inspection document, or null when no drawable model exists.</returns>
    /// <exception cref="NotSupportedException">The retained source exceeds budgets or supported geometry/animation interpretation.</exception>
    internal static ModelDocument? Inspect(Gr2TypeTree model, string name,
        Func<string, IReadOnlyList<SceneImage>> resolver, IReadOnlyList<Gr2AnimationClip>? animations,
        string? sourceIdentity, string? animationSourceIdentity, CancellationToken cancellationToken)
    {
        var parts = Gr2ModelBuilder.InspectModel(model, name, resolver, animations,
            sourceIdentity, animationSourceIdentity, cancellationToken);
        return parts is null ? null : Compose(parts,
            Gr2AppearanceMetadata.Capture(model, null, sourceIdentity, animationSourceIdentity, cancellationToken),
            cancellationToken);
    }

    /// <summary>Prepares a native scene and a deferred browser projection from the same source-independent parts.</summary>
    /// <param name="model">Borrowed model type tree.</param>
    /// <param name="name">The presentation label.</param>
    /// <param name="resolver">External-first texture lookup, used during preparation only.</param>
    /// <param name="proprietaryDecoder">Optional embedded texture decoder, never retained.</param>
    /// <param name="animations">Explicit semantic clips; their curves are consumed before returning.</param>
    /// <param name="sourceIdentity">Exact model identity.</param>
    /// <param name="animationSourceIdentity">Exact selected clip identity.</param>
    /// <param name="cancellationToken">Cancels preparation and publication.</param>
    /// <returns>Owned preparation; known native limitations retain the existing explicit compatibility path.</returns>
    internal static ModelPreviewPreparation? Prepare(Gr2TypeTree model, string name,
        Func<string, ModelTexture?>? resolver = null,
        Func<Gr2Object, string, ModelTexture?>? proprietaryDecoder = null,
        IReadOnlyList<Gr2AnimationClip>? animations = null, string? sourceIdentity = null,
        string? animationSourceIdentity = null, CancellationToken cancellationToken = default) =>
        PrepareCore(model, null, name, resolver, proprietaryDecoder, animations, sourceIdentity,
            animationSourceIdentity, cancellationToken);

    /// <summary>Consumes the explicitly selected parsed animation and retains its original section data separately.</summary>
    /// <param name="model">The borrowed model tree.</param>
    /// <param name="animation">The selected same-generation animation tree, or null for the rest pose.</param>
    /// <param name="name">The presentation name.</param>
    /// <param name="resolver">The existing external-first model-art resolver.</param>
    /// <param name="sourceIdentity">Exact model identity.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity.</param>
    /// <param name="cancellationToken">Cancels source boundaries, preparation and copying.</param>
    /// <returns>An owned native preparation or the existing explicitly limited compatibility preparation.</returns>
    internal static ModelPreviewPreparation? Prepare(Gr2TypeTree model, Gr2TypeTree? animation, string name,
        Func<string, ModelTexture?>? resolver, string? sourceIdentity, string? animationSourceIdentity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var animations = animation is null ? null : Gr2AnimationReader.Read(animation);
        cancellationToken.ThrowIfCancellationRequested();
        return PrepareCore(model, animation, name, resolver, null, animations, sourceIdentity,
            animationSourceIdentity, cancellationToken);
    }

    /// <summary>Completes source interpretation once before retaining native or compatibility content.</summary>
    /// <param name="model">Borrowed model objects, consumed before publication.</param>
    /// <param name="animation">Optional parsed clip source for independent encoded-section retention.</param>
    /// <param name="name">The original presentation label.</param>
    /// <param name="resolver">External-first art lookup, used only by synchronous preparation.</param>
    /// <param name="proprietaryDecoder">Optional application decoder used before built-in embedded decoding.</param>
    /// <param name="animations">The explicitly selected semantic clips.</param>
    /// <param name="sourceIdentity">Exact model identity.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity.</param>
    /// <param name="cancellationToken">Cancels source boundaries, copying and validation.</param>
    /// <returns>Owned prepared content, or null without renderable geometry.</returns>
    private static ModelPreviewPreparation? PrepareCore(Gr2TypeTree model, Gr2TypeTree? animation,
        string name, Func<string, ModelTexture?>? resolver,
        Func<Gr2Object, string, ModelTexture?>? proprietaryDecoder,
        IReadOnlyList<Gr2AnimationClip>? animations, string? sourceIdentity, string? animationSourceIdentity,
        CancellationToken cancellationToken)
    {
        var parts = Gr2ModelBuilder.PrepareModel(model, name, resolver, proprietaryDecoder, animations,
            sourceIdentity, animationSourceIdentity, cancellationToken);
        if (parts is null) return null;
        var frames = parts.SkeletalAnimations.SelectMany(clip => clip.Tracks.Select(track => track.Times.Count)
            .Concat(clip.MatrixTracks.Select(track => track.Times.Count))).DefaultIfEmpty(1).Max();
        if (UnsupportedReason(parts) is not null)
            return new ModelPreviewPreparation(parts.ToLegacyDocument(cancellationToken), frames);
        var scene = Compose(parts, Gr2AppearanceMetadata.Capture(model, animation, sourceIdentity,
            animationSourceIdentity, cancellationToken), cancellationToken);
        return parts.UnresolvedMaterials.Count == 0
            ? ModelPreviewPreparation.FromScene(scene, frames, token => EncodeBrowser(parts, token), cancellationToken)
            : ModelPreviewPreparation.FromSourceScene(scene, frames, token => EncodeBrowser(parts, token), cancellationToken);
    }

    /// <summary>Runs the existing compatibility writer on an independent projection without reopening any source.</summary>
    /// <param name="parts">Owned preparation retaining exact and historical bind/channel alternatives.</param>
    /// <param name="cancellationToken">Cancels copying and the existing compatibility encoder.</param>
    /// <returns>The browser GLB and its triangle count; the full native scene remains unchanged.</returns>
    /// <exception cref="InvalidDataException">An existing deferred compatibility-export failure prevents encoding.</exception>
    private static (byte[]? GlbBytes, int Triangles) EncodeBrowser(Gr2PreparedModel parts,
        CancellationToken cancellationToken)
    {
        var document = parts.ToLegacyDocument(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var result = GltfModelExporter.BuildBrowserGlbBytes(document, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Preserves explicitly recorded unsupported binds/curves and unresolved-image fallback behavior.</summary>
    /// <param name="parts">The completed format preparation with its existing admission limitations.</param>
    /// <returns>The existing limitation, or null when direct scene composition is admitted.</returns>
    private static string? UnsupportedReason(Gr2PreparedModel parts)
    {
        if (parts.NativePreviewLimitations.Count > 0) return string.Join("; ", parts.NativePreviewLimitations);
        return parts.Textures.Any(static texture => texture.PngBytes.Length == 0)
            ? "An unresolved encoded image retains the native texture fallback." : null;
    }

    /// <summary>Builds immutable Shared meshes, hierarchy and animation with the common presentation helpers.</summary>
    /// <param name="parts">Owned completed format preparation in original instance order.</param>
    /// <param name="nativeStates">Independently retained original model/clip section packets.</param>
    /// <param name="cancellationToken">Cancels image, geometry and rig copying and final validation.</param>
    /// <returns>The complete Shared appearance with separate source provenance and derived data.</returns>
    /// <exception cref="NotSupportedException">An existing native limitation cannot be represented.</exception>
    private static ModelDocument Compose(Gr2PreparedModel parts, IReadOnlyList<SceneNativeState> nativeStates,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (UnsupportedReason(parts) is { } unsupported) throw new NotSupportedException(unsupported);
        var images = new ModelAppearanceImages();
        for (var index = 0; index < parts.Textures.Count; index++)
            images.Register(index.ToString(CultureInfo.InvariantCulture), parts.Textures[index], cancellationToken);
        var samplers = new List<SceneSampler>();
        var materials = new List<SceneMaterial>(parts.Materials.Count);
        if (parts.SourceMaterials is { } sourceMaterials)
            materials.AddRange(sourceMaterials);
        else
        {
            for (var index = 0; index < parts.Materials.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                materials.Add(parts.UnresolvedMaterials.TryGetValue(index, out var unresolved) ? unresolved :
                    ModelAppearanceMaterials.Create(parts.Materials[index], parts.Textures, samplers));
            }
        }
        var fallback = materials.Count;
        if (parts.Meshes.SelectMany(static mesh => mesh.Primitives).Any(primitive =>
                (uint)primitive.MaterialIndex >= (uint)parts.Materials.Count))
            materials.Add(new SceneMaterial("default", Vector4.One, doubleSided: true, unlit: true));
        var meshes = new List<SceneMesh>(parts.Meshes.Count);
        foreach (var mesh in parts.Meshes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var primitives = new List<ScenePrimitive>(mesh.Primitives.Count);
            foreach (var primitive in mesh.Primitives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var vertices = ModelAppearanceGeometry.Vertices(primitive, cancellationToken);
                var material = (uint)primitive.MaterialIndex < (uint)parts.Materials.Count
                    ? primitive.MaterialIndex : fallback;
                primitives.Add(new ScenePrimitive(primitive.Name, vertices, primitive.Indices, material,
                    SceneColorEncoding.UnsignedByteNormalized, extrasJson: primitive.ExtrasJson,
                    skinInfluences: ModelRigPreparation.SkinInfluences(primitive.VertexSkin, vertices.Length, cancellationToken)));
            }
            meshes.Add(new SceneMesh(mesh.Name, primitives));
        }
        var nodes = parts.Nodes.Select(node => ModelRigPreparation.Node(node, true)).ToArray();
        var skins = parts.Skins.Select(skin => ModelRigPreparation.Skin(skin, cancellationToken)).ToArray();
        var animations = ModelRigPreparation.SkeletalAnimations(parts.SkeletalAnimations, false, cancellationToken);
        var scenes = parts.Scenes.Select(scene => new SceneDefinition(scene.Name, scene.RootNodeIndices)).ToArray();
        var extras = parts.ExtrasJson is { } json ? JsonNode.Parse(json) as JsonObject
            ?? throw new InvalidDataException("Model source metadata must be an object.") : new JsonObject();
        extras.Add("aweGr2AppearanceProfile", Profile);
        if (parts.AnimationSourceIdentity is { } animationIdentity) extras.Add("aweAnimationSource", animationIdentity);
        var diagnostics = parts.Diagnostics.Concat([new SceneDiagnostic("awt.gr2.derived-appearance", DocumentText.Raw(
            "Prepared appearance preserves the existing model placements, exact rigs, selected animation and external-first texture rules. Original encoded sections and parsed tables remain separate; unparsed header and gap bytes are not reconstructed."))]);
        var result = new ModelDocument("Granny2", parts.Name, scenes, nodes, meshes, materials, parts.SourceImages ?? images.Images,
            samplers, animations, sourceIdentity: parts.SourceIdentity, skins: skins, extrasJson: extras.ToJsonString(),
            units: SceneUnits.Unknown, sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ,
                SceneHandedness.RightHanded, normalizedByReader: true, provenance: SceneValueProvenance.ReverseEngineered,
                evidence: "Prepared presentation preserves exact source-local geometry, rigs and instance placements under the existing outer Z-up to Y-up rotation. Physical source units remain unknown."),
            nativeStates: nativeStates.Concat(parts.NativeStates), diagnostics: diagnostics);
        if (parts.IsInspection || parts.UnresolvedMaterials.Count != 0) SceneValidation.ValidateStructure(result, cancellationToken);
        else SceneValidation.Validate(result, cancellationToken);
        return result;
    }
}
