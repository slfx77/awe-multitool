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
    internal const string Profile = "awt-gr2-appearance-v8-zero-root-motion";

    /// <summary>Identifies the deliberately selected, revision-qualified deformation policy without inferring an engine from file bytes.</summary>
    private const string SkinEvidence = "LCP Granny 2.4.0.10 bf8352a753a7b769faa3fdd4b10ed1b95bf5de2b5432ff5c097a7d87bfb6fb33: " +
        "this preparation explicitly selects the qualified four-weight SSE deformation policy for retained NormalUInt8[4] weights and UInt8[4] joints. " +
        "Named reflected fields determine source offsets. Container revision 6 does not identify the game, DLL version or CPU dispatch; this is a prepared policy, not a format-wide engine default.";

    /// <summary>Builds a native appearance from one borrowed model tree and optional semantic animation clips.</summary>
    /// <param name="model">The original parsed model, borrowed until preparation returns.</param>
    /// <param name="name">The presentation name, separate from source identity.</param>
    /// <param name="resolver">External art resolution, preceding embedded decoding under Granny 2's existing policy.</param>
    /// <param name="proprietaryDecoder">Optional embedded codec used before the ordinary Granny 2 decoder.</param>
    /// <param name="animations">Explicitly supplied clips; no nearby animation source is discovered.</param>
    /// <param name="sourceIdentity">Exact model identity, when known.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity, when known.</param>
    /// <param name="cancellationToken">Cancels preparation, copying and validation.</param>
    /// <param name="materialProfile">Exact source-qualified texture lookup, or null for generic reader behavior.</param>
    /// <returns>An owned Shared scene, or null when no renderable model exists.</returns>
    /// <exception cref="NotSupportedException">The existing native profile cannot represent the prepared source.</exception>
    internal static ModelDocument? Build(Gr2TypeTree model, string name,
        Func<string, ModelTexture?>? resolver = null,
        Func<Gr2Object, string, ModelTexture?>? proprietaryDecoder = null,
        IReadOnlyList<Gr2AnimationClip>? animations = null, string? sourceIdentity = null,
        string? animationSourceIdentity = null, Gr2MaterialTextureProfile? materialProfile = null,
        CancellationToken cancellationToken = default)
    {
        var parts = Gr2ModelBuilder.PrepareModel(model, name, resolver, proprietaryDecoder, animations,
            sourceIdentity, animationSourceIdentity, materialProfile, cancellationToken);
        return parts is null ? null : Compose(parts,
            Gr2AppearanceMetadata.Capture(model, null, sourceIdentity, animationSourceIdentity, cancellationToken),
            null, cancellationToken);
    }

    /// <summary>Preserves the generic inspection entry point for callers without qualified installation evidence.</summary>
    /// <param name="model">Borrowed model.</param><param name="name">Presentation label.</param>
    /// <param name="resolver">Encoded-image resolver.</param><param name="animations">Explicit clips.</param>
    /// <param name="sourceIdentity">Model identity.</param><param name="animationSourceIdentity">Clip identity.</param>
    /// <param name="cancellationToken">Preparation lifetime.</param>
    /// <returns>The unchanged generic inspection document, or null without drawable geometry.</returns>
    internal static ModelDocument? Inspect(Gr2TypeTree model, string name,
        Func<string, IReadOnlyList<SceneImage>> resolver, IReadOnlyList<Gr2AnimationClip>? animations,
        string? sourceIdentity, string? animationSourceIdentity, CancellationToken cancellationToken) =>
        Inspect(model, name, resolver, animations, sourceIdentity, animationSourceIdentity, null, cancellationToken);

    /// <summary>Retains the complete prepared model with encoded texture constituents and unresolved material selection.</summary>
    /// <param name="model">Borrowed reflected model tables.</param>
    /// <param name="name">The original model label.</param>
    /// <param name="resolver">Returns ordered owned external candidates without decoding pixels.</param>
    /// <param name="animations">Explicitly selected semantic clips, or null for the rest pose.</param>
    /// <param name="sourceIdentity">The exact model source occurrence.</param>
    /// <param name="animationSourceIdentity">The exact separate animation occurrence, when selected.</param>
    /// <param name="cancellationToken">Cancels preparation and source-state copying.</param>
    /// <param name="materialProfile">Exact source-qualified texture lookup, or null for generic reader behavior.</param>
    /// <returns>A complete structural inspection document, or null when no drawable model exists.</returns>
    /// <exception cref="NotSupportedException">The retained source exceeds budgets or supported geometry/animation interpretation.</exception>
    internal static ModelDocument? Inspect(Gr2TypeTree model, string name,
        Func<string, IReadOnlyList<SceneImage>> resolver, IReadOnlyList<Gr2AnimationClip>? animations,
        string? sourceIdentity, string? animationSourceIdentity, Gr2MaterialTextureProfile? materialProfile = null,
        CancellationToken cancellationToken = default)
    {
        var parts = Gr2ModelBuilder.InspectModel(model, name, resolver, animations,
            sourceIdentity, animationSourceIdentity, materialProfile, cancellationToken);
        return parts is null ? null : Compose(parts,
            Gr2AppearanceMetadata.Capture(model, null, sourceIdentity, animationSourceIdentity, cancellationToken),
            null, cancellationToken);
    }

    /// <summary>Preserves the generic explicit-animation preview entry point without assuming a game revision.</summary>
    /// <param name="model">Borrowed model.</param><param name="animation">Optional explicit clip tree.</param>
    /// <param name="name">Presentation label.</param><param name="resolver">Existing external texture resolver.</param>
    /// <param name="sourceIdentity">Model identity.</param><param name="animationSourceIdentity">Clip identity.</param>
    /// <param name="cancellationToken">Preparation lifetime.</param>
    /// <returns>The unchanged generic preview preparation, or null without drawable geometry.</returns>
    internal static ModelPreviewPreparation? Prepare(Gr2TypeTree model, Gr2TypeTree? animation, string name,
        Func<string, ModelTexture?>? resolver, string? sourceIdentity, string? animationSourceIdentity,
        CancellationToken cancellationToken) =>
        Prepare(model, animation, name, resolver, sourceIdentity, animationSourceIdentity, null, null, cancellationToken);

    /// <summary>Prepares a native scene and a deferred browser projection from the same source-independent parts.</summary>
    /// <param name="model">Borrowed model type tree.</param>
    /// <param name="name">The presentation label.</param>
    /// <param name="resolver">External-first texture lookup, used during preparation only.</param>
    /// <param name="proprietaryDecoder">Optional embedded texture decoder, never retained.</param>
    /// <param name="animations">Explicit semantic clips; their curves are consumed before returning.</param>
    /// <param name="sourceIdentity">Exact model identity.</param>
    /// <param name="animationSourceIdentity">Exact selected clip identity.</param>
    /// <param name="cancellationToken">Cancels preparation and publication.</param>
    /// <param name="materialProfile">Exact source-qualified texture lookup, or null for generic reader behavior.</param>
    /// <param name="sourceProvenance">Optional relative identity and exact digest supplied by the same-read loader.</param>
    /// <returns>Owned preparation; known native limitations retain the existing explicit compatibility path.</returns>
    internal static ModelPreviewPreparation? Prepare(Gr2TypeTree model, string name,
        Func<string, ModelTexture?>? resolver = null,
        Func<Gr2Object, string, ModelTexture?>? proprietaryDecoder = null,
        IReadOnlyList<Gr2AnimationClip>? animations = null, string? sourceIdentity = null,
        string? animationSourceIdentity = null, Gr2MaterialTextureProfile? materialProfile = null,
        SceneSourceProvenance? sourceProvenance = null, CancellationToken cancellationToken = default) =>
        PrepareCore(model, null, name, resolver, proprietaryDecoder, animations, sourceIdentity,
            animationSourceIdentity, materialProfile, sourceProvenance, cancellationToken);

    /// <summary>Consumes the explicitly selected parsed animation and retains its original section data separately.</summary>
    /// <param name="model">The borrowed model tree.</param>
    /// <param name="animation">The selected same-generation animation tree, or null for the rest pose.</param>
    /// <param name="name">The presentation name.</param>
    /// <param name="resolver">The existing external-first model-art resolver.</param>
    /// <param name="sourceIdentity">Exact model identity.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity.</param>
    /// <param name="cancellationToken">Cancels source boundaries, preparation and copying.</param>
    /// <param name="materialProfile">Exact source-qualified texture lookup, or null for generic reader behavior.</param>
    /// <param name="sourceProvenance">Optional original model digest; no source is reopened or copied.</param>
    /// <returns>An owned native preparation or the existing explicitly limited compatibility preparation.</returns>
    internal static ModelPreviewPreparation? Prepare(Gr2TypeTree model, Gr2TypeTree? animation, string name,
        Func<string, ModelTexture?>? resolver, string? sourceIdentity, string? animationSourceIdentity,
        Gr2MaterialTextureProfile? materialProfile = null, SceneSourceProvenance? sourceProvenance = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var animations = animation is null ? null : Gr2AnimationReader.Read(animation);
        cancellationToken.ThrowIfCancellationRequested();
        return PrepareCore(model, animation, name, resolver, null, animations, sourceIdentity,
            animationSourceIdentity, materialProfile, sourceProvenance, cancellationToken);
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
    /// <param name="materialProfile">Exact source-qualified texture lookup, or null for generic reader behavior.</param>
    /// <param name="sourceProvenance">Optional same-read original model provenance.</param>
    /// <returns>Owned prepared content, or null without renderable geometry.</returns>
    /// <remarks>Unsupported native composition retains the existing compatibility viewer data with the exact
    /// limitation. This does not admit the source through direct native Build or Inspect operations.</remarks>
    /// <exception cref="InvalidDataException">The source or its prepared structure is invalid.</exception>
    /// <exception cref="OperationCanceledException">Preparation or compatibility copying was canceled.</exception>
    private static ModelPreviewPreparation? PrepareCore(Gr2TypeTree model, Gr2TypeTree? animation,
        string name, Func<string, ModelTexture?>? resolver,
        Func<Gr2Object, string, ModelTexture?>? proprietaryDecoder,
        IReadOnlyList<Gr2AnimationClip>? animations, string? sourceIdentity, string? animationSourceIdentity,
        Gr2MaterialTextureProfile? materialProfile, SceneSourceProvenance? sourceProvenance,
        CancellationToken cancellationToken)
    {
        var parts = Gr2ModelBuilder.PrepareModel(model, name, resolver, proprietaryDecoder, animations,
            sourceIdentity, animationSourceIdentity, materialProfile, cancellationToken);
        if (parts is null) return null;
        var frames = parts.SkeletalAnimations.SelectMany(clip => clip.Tracks.Select(track => track.Times.Count)
            .Concat(clip.MatrixTracks.Select(track => track.Times.Count))).DefaultIfEmpty(1).Max();
        if (UnsupportedReason(parts) is not null)
            return new ModelPreviewPreparation(parts.ToLegacyDocument(cancellationToken), frames);
        var nativeStates = Gr2AppearanceMetadata.Capture(model, animation, sourceIdentity,
            animationSourceIdentity, cancellationToken);
        ModelDocument scene;
        try
        {
            scene = Compose(parts, nativeStates, sourceProvenance, cancellationToken);
        }
        catch (NotSupportedException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var legacy = parts.ToLegacyDocument(cancellationToken);
            legacy.NativePreviewLimitations.Add(exception.Message);
            return new ModelPreviewPreparation(legacy, frames);
        }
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
    /// <param name="sourceProvenance">Original model provenance supplied before scene publication, if known.</param>
    /// <returns>The complete Shared appearance with separate source provenance and derived data.</returns>
    /// <exception cref="NotSupportedException">An existing native limitation cannot be represented.</exception>
    private static ModelDocument Compose(Gr2PreparedModel parts, IReadOnlyList<SceneNativeState> nativeStates,
        SceneSourceProvenance? sourceProvenance, CancellationToken cancellationToken)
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
                var vertices = SourceVertices(primitive, cancellationToken);
                var material = (uint)primitive.MaterialIndex < (uint)parts.Materials.Count
                    ? primitive.MaterialIndex : fallback;
                primitives.Add(new ScenePrimitive(primitive.Name, vertices, primitive.Indices, material,
                    SceneColorEncoding.UnsignedByteNormalized, extrasJson: primitive.ExtrasJson,
                    skinInfluences: SourceSkinInfluences(primitive, vertices.Length, cancellationToken)));
            }
            meshes.Add(new SceneMesh(mesh.Name, primitives));
        }
        var (nodes, skins, animations, scenes) = Gr2NativeSrtRig.Prepare(parts, cancellationToken);
        var extras = parts.ExtrasJson is { } json ? JsonNode.Parse(json) as JsonObject
            ?? throw new InvalidDataException("Model source metadata must be an object.") : new JsonObject();
        extras.Add("aweGr2AppearanceProfile", Profile);
        extras.Add("aweGr2PrecisionEvidence", Gr2RetainedRig.PrecisionEvidence);
        extras.Add("aweGr2SkinEvidence", SkinEvidence);
        if (parts.AnimationSourceIdentity is { } animationIdentity) extras.Add("aweAnimationSource", animationIdentity);
        var diagnostics = parts.Diagnostics.Concat([new SceneDiagnostic("awt.gr2.derived-appearance", DocumentText.Raw(
            "Prepared appearance retains original bone frames, authored inverse binds, selected noncycling source curves and original four-byte skin weights with all ordered mapped slots and unchanged source normals under its explicit qualified SSE preparation policy. Outer presentation placements and external-first texture rules remain separate from native pose arithmetic. Original encoded sections and parsed tables remain separate; unparsed header and gap bytes are not reconstructed."))]);
        var result = new ModelDocument("Granny2", parts.Name, scenes, nodes, meshes, materials, parts.SourceImages ?? images.Images,
            samplers, animations, sourceIdentity: parts.SourceIdentity, skins: skins, extrasJson: extras.ToJsonString(),
            units: SceneUnits.Unknown, sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ,
                SceneHandedness.RightHanded, normalizedByReader: true, provenance: SceneValueProvenance.ReverseEngineered,
                evidence: "Prepared presentation preserves exact source-local geometry, rigs and instance placements under the existing outer Z-up to Y-up rotation. Physical source units remain unknown."),
            nativeStates: nativeStates.Concat(parts.NativeStates), diagnostics: diagnostics)
            { SourceProvenance = sourceProvenance };
        if (parts.IsInspection || parts.UnresolvedMaterials.Count != 0) SceneValidation.ValidateStructure(result, cancellationToken);
        else SceneValidation.ValidatePose(result, cancellationToken);
        return result;
    }

    /// <summary>Copies original finite normals for the retained source kernel; ordinary geometry keeps its existing normal preparation.</summary>
    /// <param name="primitive">Owned vertices that still contain the original reader values.</param>
    /// <param name="cancellationToken">Cancellation checked before allocation and between vertex batches.</param>
    /// <returns>Owned vertices in unchanged order, without normal repair or normalization for retained source skinning.</returns>
    /// <exception cref="OperationCanceledException">Source copying was canceled.</exception>
    private static SceneVertex[] SourceVertices(ModelPrimitive primitive, CancellationToken cancellationToken)
    {
        if (primitive.Granny2SkinSource is null) return ModelAppearanceGeometry.Vertices(primitive, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var vertices = new SceneVertex[primitive.Vertices.Length];
        for (var index = 0; index < vertices.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var vertex = primitive.Vertices[index];
            vertices[index] = new SceneVertex(vertex.Position, vertex.Normal, vertex.Color, vertex.TexCoord);
        }
        return vertices;
    }

    /// <summary>Uses retained byte influences directly under the explicit prepared SSE policy, without interpreting the legacy projection.</summary>
    /// <param name="primitive">An owned prepared primitive with independent native and compatibility skin data.</param>
    /// <param name="vertexCount">The unchanged source vertex domain.</param>
    /// <param name="cancellationToken">Cancellation checked before and after immutable source copying.</param>
    /// <returns>The complete tagged four-slot source influences, or null for rigid geometry.</returns>
    /// <exception cref="NotSupportedException">Only the historical projected skin remains available.</exception>
    /// <exception cref="InvalidDataException">Retained source rows do not cover the unchanged vertex domain.</exception>
    /// <exception cref="OperationCanceledException">Preparation was canceled.</exception>
    private static SceneSkinInfluences? SourceSkinInfluences(ModelPrimitive primitive, int vertexCount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (primitive.Granny2SkinSource is not { } source)
        {
            if (primitive.VertexSkin is not null)
                throw new NotSupportedException("Native Granny 2 skinning requires original byte weights and all ordered mapped slots.");
            return null;
        }
        if (source.VertexCount != vertexCount)
            throw new InvalidDataException("Original Granny 2 skin rows must match every source vertex.");
        var result = SceneSkinInfluences.FromGranny2FourWeightSse(source.JointIndices, source.Weights);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
