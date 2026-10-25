// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Composes Granny 1 prepared geometry, exact rig and selected animation directly into Shared.</summary>
/// <remarks>Source parsing and game interpretation belong to GrnModelBuilder's common preparation.
/// The native scene preserves full bindings; the retained browser receives its existing explicit projection only on demand.</remarks>
internal static class GrnModelAppearanceBuilder
{
    internal const string Profile = "awt-grn-appearance-v3";
    private static readonly Quaternion YUpRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);

    /// <summary>Builds source-independent native appearance with an optional self-contained animation.</summary>
    /// <param name="grn">The parsed model, borrowed until this method returns.</param>
    /// <param name="name">The display label.</param>
    /// <param name="resolveTexture">Existing external-art resolution; embedded pixels remain authoritative.</param>
    /// <param name="animate">Whether the model's own animation is requested.</param>
    /// <param name="sourceIdentity">Exact model identity, independent of its display name.</param>
    /// <param name="resolveMaterial">Optional exact-name OMT companion material resolver, borrowed for preparation.</param>
    /// <param name="cancellationToken">Cancels preparation, copying and validation.</param>
    /// <returns>The complete Shared appearance, or null when no drawable model exists.</returns>
    /// <exception cref="NotSupportedException">An existing native limitation or retention budget is exceeded.</exception>
    internal static ModelDocument? Build(GrannyFile grn, string name,
        Func<string, ModelTexture?>? resolveTexture = null, bool animate = false,
        string? sourceIdentity = null, Func<string, GrnOmtMaterialBinding?>? resolveMaterial = null,
        CancellationToken cancellationToken = default) =>
        BuildCore(grn, null, name, resolveTexture, animate, sourceIdentity, null, resolveMaterial, cancellationToken);

    /// <summary>Builds exact native appearance with one explicitly selected Granny 1 animation.</summary>
    /// <param name="grn">The geometry, materials and authored skeleton source.</param>
    /// <param name="animation">The explicitly selected clip source; model art is unchanged.</param>
    /// <param name="name">The model label.</param>
    /// <param name="resolveTexture">Existing model-art resolver.</param>
    /// <param name="sourceIdentity">Exact model identity.</param>
    /// <param name="animationSourceIdentity">Exact selected animation identity.</param>
    /// <param name="resolveMaterial">Optional exact-name OMT companion material resolver, independent of the animation.</param>
    /// <param name="cancellationToken">Cancels preparation and publication.</param>
    /// <returns>The complete appearance, or null when model geometry is absent.</returns>
    /// <exception cref="NotSupportedException">The native representation or retention budget is unsupported.</exception>
    internal static ModelDocument? Build(GrannyFile grn, GrannyFile animation, string name,
        Func<string, ModelTexture?>? resolveTexture = null, string? sourceIdentity = null,
        string? animationSourceIdentity = null, Func<string, GrnOmtMaterialBinding?>? resolveMaterial = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(animation);
        return BuildCore(grn, animation, name, resolveTexture, false, sourceIdentity,
            animationSourceIdentity, resolveMaterial, cancellationToken);
    }

    /// <summary>Retains complete geometry, rig and selected animation with encoded material candidates instead of decoded pixels.</summary>
    /// <param name="grn">The borrowed original model.</param>
    /// <param name="animation">An explicitly selected borrowed clip, or null.</param>
    /// <param name="name">The original model label.</param>
    /// <param name="resolveTextures">Returns ordered, owned encoded companion candidates without selecting a decoder outcome.</param>
    /// <param name="animate">Whether to use the model's own animation when no separate clip is supplied.</param>
    /// <param name="sourceIdentity">The exact model occurrence.</param>
    /// <param name="animationSourceIdentity">The exact separate animation occurrence.</param>
    /// <param name="resolveMaterial">Optional exact-name OMT companion resolver; materials remain subject to inspection preparation.</param>
    /// <param name="cancellationToken">Cancels preparation and source-state copying.</param>
    /// <returns>A structurally valid inspection document, or null when drawable geometry is absent.</returns>
    /// <exception cref="NotSupportedException">The source exceeds preparation limits or contains unsupported native animation.</exception>
    internal static ModelDocument? Inspect(GrannyFile grn, GrannyFile? animation, string name,
        Func<string, IReadOnlyList<SceneImage>> resolveTextures, bool animate, string? sourceIdentity,
        string? animationSourceIdentity, CancellationToken cancellationToken,
        Func<string, GrnOmtMaterialBinding?>? resolveMaterial = null)
    {
        var parts = GrnModelBuilder.InspectModel(grn, name, resolveTextures, animate, sourceIdentity,
            animation, animationSourceIdentity, resolveMaterial, cancellationToken);
        return parts is null ? null : Compose(parts, Capture(grn, animation, sourceIdentity,
            animationSourceIdentity, cancellationToken), cancellationToken);
    }

    /// <summary>Uses the single game preparation and captures exact parsed records before source retirement.</summary>
    /// <param name="grn">Borrowed parsed model geometry, rig and material records.</param>
    /// <param name="animation">Optional explicitly selected same-generation clip.</param>
    /// <param name="name">The model presentation label.</param>
    /// <param name="resolveTexture">Borrowed prepared-image fallback used only during preparation.</param>
    /// <param name="animate">Whether the model's own animation is requested without an external clip.</param>
    /// <param name="sourceIdentity">The exact model occurrence.</param>
    /// <param name="animationSourceIdentity">The optional separate animation occurrence.</param>
    /// <param name="resolveMaterial">Borrowed exact-registration OMT companion resolver.</param>
    /// <param name="cancellationToken">Cancels preparation, copying and validation.</param>
    /// <returns>The complete owned scene, or null when supported model geometry is absent.</returns>
    private static ModelDocument? BuildCore(GrannyFile grn, GrannyFile? animation, string name,
        Func<string, ModelTexture?>? resolveTexture, bool animate, string? sourceIdentity,
        string? animationSourceIdentity, Func<string, GrnOmtMaterialBinding?>? resolveMaterial,
        CancellationToken cancellationToken)
    {
        var parts = GrnModelBuilder.PrepareModel(grn, name, resolveTexture, animate, sourceIdentity,
            animation, animationSourceIdentity, resolveMaterial, cancellationToken);
        return parts is null ? null : Compose(parts, Capture(grn, animation, sourceIdentity,
            animationSourceIdentity, cancellationToken), cancellationToken);
    }

    /// <summary>Retains a direct native scene and a deferred browser projection from the same owned preparation.</summary>
    /// <param name="grn">The parsed model, never retained by lazy encoding.</param>
    /// <param name="animation">The exact external clip, or null.</param>
    /// <param name="name">The model label.</param>
    /// <param name="resolveTexture">The borrowed source-art resolver, called during preparation only.</param>
    /// <param name="animate">Whether the model's own clip is selected.</param>
    /// <param name="sourceIdentity">Exact model identity.</param>
    /// <param name="animationSourceIdentity">Exact external clip identity.</param>
    /// <param name="resolveMaterial">Optional exact-name OMT companion resolver, released before preview publication.</param>
    /// <param name="sourceProvenance">Digest of the already-consumed original model, independent of animation and companions.</param>
    /// <param name="cancellationToken">Cancels parsing boundaries, construction and publication.</param>
    /// <returns>Owned preview content; unsupported native curves retain their existing explicit legacy fallback.</returns>
    internal static ModelPreviewPreparation? Prepare(GrannyFile grn, GrannyFile? animation, string name,
        Func<string, ModelTexture?>? resolveTexture, bool animate, string? sourceIdentity,
        string? animationSourceIdentity, CancellationToken cancellationToken,
        Func<string, GrnOmtMaterialBinding?>? resolveMaterial = null, SceneSourceProvenance? sourceProvenance = null)
    {
        var parts = GrnModelBuilder.PrepareModel(grn, name, resolveTexture, animate, sourceIdentity,
            animation, animationSourceIdentity, resolveMaterial, cancellationToken);
        if (parts is null) return null;
        var frames = FrameCount(parts);
        if (parts.Animation.SrtLimitations.Count > 0 ||
            (parts.Animation.SrtSources is null && parts.Animation.Limitations.Count > 0))
        {
            var legacy = parts.ToLegacyDocument(cancellationToken);
            legacy.NativePreviewLimitations.AddRange(parts.Animation.SrtLimitations);
            return new ModelPreviewPreparation(legacy, frames);
        }
        var retained = Capture(grn, animation, sourceIdentity, animationSourceIdentity, cancellationToken);
        ModelDocument scene;
        try
        {
            scene = Compose(parts, retained, cancellationToken, sourceProvenance);
        }
        catch (Exception exception) when (parts.Animation.SrtSources is not null &&
            exception is NotSupportedException or ArithmeticException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var legacy = parts.ToLegacyDocument(cancellationToken);
            legacy.NativePreviewLimitations.Add(exception.Message);
            return new ModelPreviewPreparation(legacy, frames);
        }
        return ModelPreviewPreparation.FromScene(scene, frames, token => EncodeBrowser(parts, token), cancellationToken);
    }

    /// <summary>Uses the existing browser projection without reparsing sources or mutating the full scene.</summary>
    private static (byte[]? GlbBytes, int Triangles) EncodeBrowser(GrnPreparedModel parts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = parts.ToLegacyDocument(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var result = GltfModelExporter.BuildBrowserGlbBytes(document, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Copies model and explicit animation records under one aggregate retention budget.</summary>
    private static List<SceneNativeState> Capture(GrannyFile model, GrannyFile? animation,
        string? sourceIdentity, string? animationIdentity, CancellationToken cancellationToken)
    {
        var metadata = new GrnAppearanceMetadata();
        metadata.Capture(model, "model", sourceIdentity, cancellationToken);
        if (animation is not null) metadata.Capture(animation, "animation", animationIdentity, cancellationToken);
        return metadata.States;
    }

    /// <summary>Preserves the existing longest selected skeletal track count for preview details.</summary>
    private static int FrameCount(GrnPreparedModel parts) => parts.Animation.Animation is not { } clip ? 1
        : clip.Tracks.Select(track => track.Times.Count).Concat(clip.MatrixTracks.Select(track => track.Times.Count))
            .DefaultIfEmpty(1).Max();

    /// <summary>Copies prepared rig and geometry once, preserving source ordinals, full influences and absolute animation.</summary>
    /// <param name="parts">Owned format preparation used by both native and compatibility consumers.</param>
    /// <param name="nativeStates">Independently retained parsed source records.</param>
    /// <param name="sourceProvenance">Optional same-read original-model digest for native display policy.</param>
    /// <param name="cancellationToken">Cancels bounded copying, normal repair and validation.</param>
    /// <returns>An immutable, source-independent Shared document.</returns>
    /// <exception cref="NotSupportedException">The existing source curve profile cannot retain native behavior.</exception>
    private static ModelDocument Compose(GrnPreparedModel parts, IReadOnlyList<SceneNativeState> nativeStates,
        CancellationToken cancellationToken, SceneSourceProvenance? sourceProvenance = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (parts.Animation.SrtLimitations.Count > 0)
            throw new NotSupportedException(string.Join("; ", parts.Animation.SrtLimitations));
        if (parts.Animation.SrtSources is null && parts.Animation.Limitations.Count > 0)
            throw new NotSupportedException(string.Join("; ", parts.Animation.Limitations));
        var nativeSrt = parts.Animation.SrtSources is not null;
        var selectedClips = parts.Animation.Animation is { } clip ? new[] { clip } : [];
        var rig = nativeSrt ? GrnNativeSrtRig.Prepare(parts, cancellationToken) :
            (Nodes: parts.Skeleton.Nodes.Select(node => ModelRigPreparation.Node(node, true)).ToList(),
                Skin: ModelRigPreparation.Skin(parts.Skeleton.Skin, cancellationToken),
                Animations: ModelRigPreparation.SkeletalAnimations(selectedClips, false, cancellationToken));
        var nodes = rig.Nodes;
        var skeletonRoots = nativeSrt ? GrnNativeSrtRig.Roots(nodes, cancellationToken) : [parts.Skeleton.RootBone];
        var meshes = new List<SceneMesh>(parts.Geometry.Count);
        var meshNodes = new List<int>(parts.Geometry.Count);
        for (var index = 0; index < parts.Geometry.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var geometry = parts.Geometry[index];
            var vertices = geometry.Vertices.ToArray();
            SceneVertexNormals.NormalizeAndRepair(vertices, geometry.Indices, cancellationToken);
            var influences = ModelRigPreparation.SkinInfluences(geometry.VertexSkin, vertices.Length, cancellationToken);
            var meshName = parts.MeshName(index);
            meshes.Add(new SceneMesh(meshName, [new ScenePrimitive(meshName, vertices, geometry.Indices,
                geometry.MaterialIndex, SceneColorEncoding.UnsignedByteNormalized, skinInfluences: influences)]));
            meshNodes.Add(nodes.Count);
            nodes.Add(new SceneNode(parts.MeshNodeName(index), Matrix4x4.Identity, meshIndex: index, skinIndex: 0));
        }
        var yupIndex = nodes.Count;
        nodes.Add(new SceneNode("yup", new SceneTrs(Vector3.Zero, YUpRotation, Vector3.One),
            skeletonRoots));
        var roots = new List<int>(meshNodes.Count + 1) { yupIndex };
        roots.AddRange(meshNodes);
        var images = new ModelAppearanceImages();
        for (var index = 0; index < parts.Materials.Textures.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            images.Register(index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                parts.Materials.Textures[index], cancellationToken);
        }
        var extras = new JsonObject { ["aweGrnAppearanceProfile"] = Profile };
        if (nativeSrt) extras["aweGrnExternalSrtPolicy"] = "GRANNY1_1_2B_PC53_DEFAULT";
        if (parts.AnimationSourceIdentity is { } animationIdentity) extras["aweAnimationSource"] = animationIdentity;
        var result = new ModelDocument("Granny1", parts.Name, [new SceneDefinition(parts.Name, roots)],
            nodes, meshes, parts.Materials.Materials, parts.Materials.SourceImages ?? images.Images,
            parts.Materials.Samplers, rig.Animations,
            sourceIdentity: parts.SourceIdentity, skins: [rig.Skin],
            units: SceneUnits.Unknown,
            sourceBasis: new SceneSourceBasis(Vector3.UnitY, Vector3.UnitZ, SceneHandedness.RightHanded,
                normalizedByReader: true, provenance: SceneValueProvenance.ReverseEngineered,
                evidence: "Prepared presentation retains source-local geometry and exact skin binds under the existing skeleton Z-up to Y-up parent rotation. Physical source units remain unknown."),
            nativeStates: nativeStates.Concat(parts.Materials.NativeStates), extrasJson: extras.ToJsonString(), diagnostics:
            parts.Materials.Diagnostics.Append(new SceneDiagnostic("awt.grn.derived-appearance", DocumentText.Raw(
                "Prepared appearance preserves existing skin palettes, authored scale/shear, selected animation and texture-slot rules. Parsed source records remain separate from derived presentation; encoded file layout is not reconstructed."))))
            { SourceProvenance = sourceProvenance };
        if (parts.Materials.IsInspection) SceneValidation.ValidateStructure(result, cancellationToken);
        else SceneValidation.Validate(result, cancellationToken);
        return result;
    }
}
