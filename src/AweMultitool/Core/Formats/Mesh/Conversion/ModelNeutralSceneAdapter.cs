using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Snapshots supported AWE model output after game conversion, skin resolution and companion decoding.</summary>
internal static class ModelNeutralSceneAdapter
{
    /// <summary>Copies an eligible document or reports the native capability that requires its existing writer.</summary>
    /// <param name="document">Game-specific normalized source; its arrays are borrowed only during this call.</param>
    /// <param name="scene">The fully validated owned snapshot on success, otherwise null.</param>
    /// <param name="unsupportedReason">An explicit unsupported producer or rendering behavior.</param>
    /// <param name="cancellationToken">Cancellation checked during copying and final shared validation.</param>
    /// <returns>Whether all declared source capabilities can be represented by the shared scene.</returns>
    internal static bool TryAdapt(LegacyModelDocument document, [NotNullWhen(true)] out ModelDocument? scene,
        out string? unsupportedReason, CancellationToken cancellationToken) =>
        TryAdapt(document, out scene, out unsupportedReason, includePresentation: false,
            requireNativePresentation: false, prepareForExport: false, preserveAnimationIdentity: false, cancellationToken);

    /// <summary>Copies native presentation metadata while preserving the existing export adapter's capability boundary.</summary>
    /// <param name="document">The normalized source with explicit game presentation flags.</param>
    /// <param name="scene">The owned scene only after shared presentation admission succeeds.</param>
    /// <param name="unsupportedReason">An explicit unsupported source or camera-dependent transform behavior.</param>
    /// <param name="cancellationToken">Cancellation checked during normalization and shared admission.</param>
    /// <returns>Whether the source can retain every declared effect in the native scene.</returns>
    internal static bool TryAdaptForNative(LegacyModelDocument document, [NotNullWhen(true)] out ModelDocument? scene,
        out string? unsupportedReason, CancellationToken cancellationToken) =>
        TryAdaptForNative(document, 0, out scene, out unsupportedReason, cancellationToken);

    /// <summary>Retains the complete source while validating native presentation against one explicit scene.</summary>
    /// <param name="document">The unchanged model whose arrays and scene definitions are copied.</param>
    /// <param name="sceneIndex">The authored ordinal, or zero for the synthetic scene when no scenes are declared.</param>
    /// <param name="scene">The owned complete document on success; selection does not change its default scene.</param>
    /// <param name="unsupportedReason">An invalid scene index or unsupported source or presentation behavior.</param>
    /// <param name="cancellationToken">Cancellation checked before conversion and throughout shared admission.</param>
    /// <returns>Whether all source behavior is represented and the requested scene has supported preview geometry.</returns>
    /// <exception cref="OperationCanceledException">Conversion or admission is canceled.</exception>
    internal static bool TryAdaptForNative(LegacyModelDocument document, int sceneIndex, [NotNullWhen(true)] out ModelDocument? scene,
        out string? unsupportedReason, CancellationToken cancellationToken) =>
        TryAdapt(document, out scene, out unsupportedReason, includePresentation: true,
            requireNativePresentation: true, prepareForExport: false, preserveAnimationIdentity: false,
            cancellationToken, nativeSceneIndex: sceneIndex);

    /// <summary>Retains declared effects for shared export without requiring that the native viewport can frame or render them.</summary>
    /// <param name="document">The completed game model and its explicit presentation semantics.</param>
    /// <param name="scene">The validated immutable scene on success, otherwise null.</param>
    /// <param name="unsupportedReason">The source behavior that cannot yet be represented without loss.</param>
    /// <param name="cancellationToken">Cancellation checked throughout normalization and shared validation.</param>
    /// <returns>Whether geometry, materials, animation and declared effects can be exported through the shared graph.</returns>
    /// <remarks>Multiple explicit source scenes use AWE's ordered union. Without explicit scenes, rigid
    /// export starts from source node order and skinned export starts from topological roots. Standard transform channels sort
    /// paired source keys and retain the last value at each timestamp. Stale triangle tuples are excluded
    /// with source mappings and complete retained attributes; duplicate standard skeletal names use the
    /// historical merge policy. Native source adaptation retains authored geometry, scenes and independent
    /// clip identities; full-matrix key semantics are unchanged.</remarks>
    /// <exception cref="NotSupportedException">The scene union omits a required skin joint or matrix target.</exception>
    internal static bool TryAdaptForExport(LegacyModelDocument document, [NotNullWhen(true)] out ModelDocument? scene,
        out string? unsupportedReason, CancellationToken cancellationToken) =>
        TryAdaptForExport(document, false, out scene, out unsupportedReason, cancellationToken);

    /// <summary>Prepares export geometry while optionally retaining independently indexed native animation clips.</summary>
    /// <param name="document">The unchanged game model.</param>
    /// <param name="preserveAnimationIdentity">Whether generated native files retain distinct clips with equal names.</param>
    /// <param name="scene">The validated shared scene on success.</param>
    /// <param name="unsupportedReason">A capability that requires an explicit remaining compatibility path.</param>
    /// <param name="cancellationToken">Cancellation during export normalization.</param>
    /// <param name="retainLegacyClipOrder">Whether projected browser skins retain toolkit clip ordering and standard durations.</param>
    /// <returns>Whether every export behavior can be represented.</returns>
    internal static bool TryAdaptForExport(LegacyModelDocument document, bool preserveAnimationIdentity,
        [NotNullWhen(true)] out ModelDocument? scene, out string? unsupportedReason, CancellationToken cancellationToken,
        bool retainLegacyClipOrder = false) =>
        TryAdapt(document, out scene, out unsupportedReason, includePresentation: true,
            requireNativePresentation: false, prepareForExport: true, preserveAnimationIdentity, cancellationToken, retainLegacyClipOrder);

    /// <summary>Shares geometry, material and animation conversion between the existing exporter and native presentation.</summary>
    /// <param name="document">The source whose buffers are copied.</param>
    /// <param name="scene">The validated result, or null for unsupported capabilities.</param>
    /// <param name="unsupportedReason">The capability that requires the retained viewer or exporter.</param>
    /// <param name="includePresentation">Whether declared sky, billboard, flipbook and additive behavior is retained.</param>
    /// <param name="requireNativePresentation">Whether the current viewport must also support every effect and have frameable world geometry.</param>
    /// <param name="prepareForExport">Whether to apply the existing scene-union and standard animation-key export policies.</param>
    /// <param name="cancellationToken">Cancellation checked through both conversion and presentation validation.</param>
    /// <param name="preserveAnimationIdentity">Whether native generated files bypass historical name-based animation merging.</param>
    /// <param name="retainLegacyClipOrder">Whether browser projection retains the legacy toolkit's clip emission policy.</param>
    /// <param name="nativeSceneIndex">The scene whose roots must satisfy native presentation when required.</param>
    /// <returns>Whether every admitted source behavior was represented.</returns>
    private static bool TryAdapt(LegacyModelDocument document, [NotNullWhen(true)] out ModelDocument? scene,
        out string? unsupportedReason, bool includePresentation, bool requireNativePresentation, bool prepareForExport,
        bool preserveAnimationIdentity, CancellationToken cancellationToken, bool retainLegacyClipOrder = false,
        int nativeSceneIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        scene = null;
        if (requireNativePresentation && (uint)nativeSceneIndex >= (uint)Math.Max(document.Scenes.Count, 1))
        {
            unsupportedReason = string.Create(CultureInfo.InvariantCulture,
                $"The requested scene index {nativeSceneIndex} does not exist in the source ({Math.Max(document.Scenes.Count, 1)} scenes).");
            return false;
        }
        if (prepareForExport)
        {
            var recovered = AweExportGeometry.Prepare(document, cancellationToken);
            if (!ReferenceEquals(recovered, document) && recovered.Meshes.Count == 0)
            {
                // The tolerant writer returns no output before processing animation when no triangles survive.
                scene = new ModelDocument(SourceFormat(document.SourceKind), document.Name,
                    [new SceneDefinition(document.Name, [])], [], [], sourceIdentity: document.SourceIdentity,
                    extrasJson: recovered.ExtrasJson);
                SceneValidation.Validate(scene, cancellationToken);
                unsupportedReason = null;
                return true;
            }
            document = recovered;
        }
        unsupportedReason = UnsupportedReason(document, includePresentation, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (unsupportedReason is not null) return false;

        var images = Images(document, cancellationToken);
        var samplers = new List<SceneSampler>();
        var materials = new List<SceneMaterial>();
        foreach (var material in document.Materials)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SceneTextureBinding? binding = null;
            if (material.TextureIndex is { } image && (uint)image < (uint)images.Length)
            {
                var wrap = material.RepeatTexture ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge;
                binding = new SceneTextureBinding(image, samplers.Count);
                samplers.Add(new SceneSampler(wrap, wrap, document.Textures[image].MipLevels.Count > 0
                    ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic));
            }
            materials.Add(new SceneMaterial(material.Name, material.BaseColor, binding, Alpha(material.AlphaMode),
                material.AlphaCutoff, material.DoubleSided, material.Unlit));
        }

        var fallbackIndex = materials.Count;
        if (document.Meshes.SelectMany(static mesh => mesh.Primitives)
            .Any(primitive => (uint)primitive.MaterialIndex >= (uint)materials.Count))
            materials.Add(new SceneMaterial("default", Vector4.One, doubleSided: true, unlit: true));
        var meshes = new List<SceneMesh>(document.Meshes.Count);
        foreach (var mesh in document.Meshes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var primitives = new List<ScenePrimitive>(mesh.Primitives.Count);
            foreach (var primitive in mesh.Primitives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var vertices = Vertices(primitive, cancellationToken);
                var targets = Targets(primitive, cancellationToken);
                var material = (uint)primitive.MaterialIndex < (uint)document.Materials.Count
                    ? primitive.MaterialIndex : fallbackIndex;
                primitives.Add(new ScenePrimitive(primitive.Name, vertices, primitive.Indices, material,
                    SceneColorEncoding.UnsignedByteNormalized, targets, primitive.ExtrasJson,
                    skinInfluences: SkinInfluences(primitive, cancellationToken)));
            }
            meshes.Add(SceneMorphDomains.CompleteTrailingTargets(
                new SceneMesh(mesh.Name, primitives, PoseTiming(mesh, document.Animation)), cancellationToken));
        }

        var nodes = document.Nodes.Select(node => Node(node, includePresentation)).ToArray();
        var skins = document.Skins.Select(static skin => new SceneSkin(skin.Name, skin.JointNodeIndices,
            skin.InverseBindMatrices, skin.SkeletonRootNodeIndex, JointNames(skin.JointNames))).ToArray();
        var scenes = Scenes(document, prepareForExport, cancellationToken);
        var tracks = MorphTracks(document, meshes, out var durationSeconds, cancellationToken);
        var animations = SkeletalAnimations(document, prepareForExport, cancellationToken);
        var morph = tracks.Count > 0 ? new SceneAnimation(document.Animation?.Name ?? "idle", tracks,
            durationSeconds: durationSeconds) : null;
        if (prepareForExport && !preserveAnimationIdentity)
            animations = AweExportAnimationClips.Create(document, animations, morph, cancellationToken, retainLegacyClipOrder);
        else if (morph is not null) animations.Insert(0, morph);
        if (includePresentation)
        {
            unsupportedReason = PrepareFlipbookPlayback(document, animations, tracks.Count > 0, cancellationToken);
            if (unsupportedReason is not null) return false;
        }
        var candidate = new ModelDocument(SourceFormat(document.SourceKind), document.Name, scenes, nodes, meshes,
            materials, images, samplers, animations, sourceIdentity: document.SourceIdentity, skins: skins,
            extrasJson: DocumentExtras(document), diagnostics: document.Diagnostics);
        if (prepareForExport) candidate = AweExportSceneUnion.Prepare(candidate, document.Scenes.Count == 0, cancellationToken);
        SceneValidation.Validate(candidate, cancellationToken);
        if (requireNativePresentation)
        {
            try
            {
                var presentation = new ScenePresentationWorkspace(candidate, nativeSceneIndex, cancellationToken);
                if (!presentation.HasPreviewGeometry)
                {
                    unsupportedReason = "The selected scene has no indexed geometry outside sky subtrees for native framing.";
                    return false;
                }
            }
            catch (NotSupportedException exception)
            {
                unsupportedReason = exception.Message;
                return false;
            }
        }
        scene = candidate;
        return true;
    }

    /// <summary>Combines source provenance with the separately selected animation identity.</summary>
    /// <param name="document">The model whose object-shaped metadata is copied.</param>
    /// <returns>Owned JSON metadata, or null when the model declares none.</returns>
    /// <exception cref="InvalidDataException">Source metadata is not an object or collides with the animation identity.</exception>
    private static string? DocumentExtras(LegacyModelDocument document)
    {
        if (document.ExtrasJson is null && document.AnimationSourceIdentity is null) return null;
        var extras = document.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
            : new JsonObject();
        if (document.AnimationSourceIdentity is { } animationSource)
        {
            if (extras.ContainsKey("aweAnimationSource"))
                throw new InvalidDataException("Source metadata already declares an animation source.");
            extras.Add("aweAnimationSource", animationSource);
        }
        return SceneJson.Serialize(extras);
    }

    /// <summary>Identifies unsupported semantics before any source arrays are copied or discarded.</summary>
    private static string? UnsupportedReason(LegacyModelDocument document, bool includePresentation, CancellationToken cancellationToken)
    {
        if (document.SourceKind is not (ModelSourceKind.Ase or ModelSourceKind.Granny1 or ModelSourceKind.Granny2 or ModelSourceKind.Omt))
            return "The document has no supported explicit model producer.";
        if (document.SourceKind == ModelSourceKind.Omt && document.Meshes.Any(mesh => mesh.Primitives.Any(primitive =>
                primitive.MaterialIndex != -1 && (uint)primitive.MaterialIndex >= (uint)document.Materials.Count)))
            return "Only explicitly included OMT collision geometry may use a missing-material fallback.";
        if (document.NativePreviewLimitations.Count > 0) return string.Join("; ", document.NativePreviewLimitations);
        if (document.SourceKind == ModelSourceKind.Ase && (document.Skins.Count > 0 || document.SkeletalAnimations.Count > 0))
            return "Skins and skeletal/native matrix animation retain the native writer.";
        if (document.SourceKind == ModelSourceKind.Ase &&
            document.Nodes.Any(static node => node.SkinIndex.HasValue || node.LocalTrs.HasValue))
            return "ASE skeletal node semantics retain their existing writer.";
        if (!includePresentation && document.Nodes.Any(static node => node.Flipbook is not null))
            return "Flipbook behavior requires an explicit rendering extension.";
        if (includePresentation && document.Nodes.Any(static node => node.Flipbook is { } frame &&
                (frame.Count <= 0 || frame.Frame < 0 || frame.Frame >= frame.Count ||
                 !float.IsFinite(frame.PeriodMs) || frame.PeriodMs <= 0 || (float)(frame.PeriodMs / 1000d) <= 0)))
            return "Flipbook frame indices and periods must be valid and representable by the native clock.";
        if (!includePresentation && document.Nodes.Any(static node => node.Billboard.HasValue || node.Sky))
            return "Billboard or sky behavior retains its existing exporter.";
        if (document.Nodes.Any(static node => node.Billboard is not (null or ModelBillboard.Axial or ModelBillboard.Spherical)))
            return "An unknown billboard mode cannot be represented by native presentation.";
        if (document.Materials.Any(static material => material.AlphaMode is not
            (ModelAlphaMode.Opaque or ModelAlphaMode.Mask or ModelAlphaMode.Blend or ModelAlphaMode.Add)))
            return "An unknown alpha mode cannot be represented by the shared material contract.";
        if (!includePresentation && document.Materials.Any(static material => material.AlphaMode == ModelAlphaMode.Add))
            return "Additive viewer/interchange policy retains the native material writer.";
        if (document.Textures.Any(static texture => texture.PngBytes.Length == 0))
            return "An unresolved encoded image retains the native texture fallback.";
        if (document.Meshes.Count == 0) return "An empty document retains the existing empty-result behavior.";
        foreach (var mesh in document.Meshes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (mesh.Primitives.Count == 0 || mesh.Primitives.Any(static primitive => primitive.Indices.Length == 0))
                return "Empty primitives retain the native empty-result behavior.";
            if (document.SourceKind == ModelSourceKind.Ase && mesh.Primitives.Any(static primitive => primitive.VertexSkin is not null))
                return "Per-vertex skin bindings retain the native writer.";
            if (includePresentation)
            {
                foreach (var primitive in mesh.Primitives)
                {
                    for (var vertex = 0; vertex < primitive.Vertices.Length; vertex++)
                    {
                        if ((vertex & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                        var normal = primitive.Vertices[vertex].Normal;
                        if (!float.IsFinite(normal.X) || !float.IsFinite(normal.Y) || !float.IsFinite(normal.Z))
                            return $"Mesh '{mesh.Name}', primitive '{primitive.Name}', vertex {vertex} has a nonfinite normal after source normal resolution; native rendering retains its existing viewer.";
                    }
                }
            }
            var targets = MorphTargetCount(mesh);
            if (targets == 0) continue;
            var times = mesh.FrameTimes ?? document.Animation?.FrameTimes;
            if (times is null || times.Count != targets + 1)
                return "Morph targets require exact explicit ASE pose times; the pilot does not infer a frame rate.";
            for (var index = 0; index < times.Count; index++)
                if (!float.IsFinite(times[index]) || times[index] < 0 || (index > 0 && times[index] < times[index - 1]))
                    return "Descending or non-finite pose times cannot be represented by the neutral morph contract.";
        }
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    /// <summary>Retains independent flipbook cycles on absolute presentation time without rewriting source clip intervals.</summary>
    /// <param name="document">The normalized source retaining the original millisecond periods.</param>
    /// <param name="animations">Owned converted clips; receives one presentation-only clip when the source has no animation.</param>
    /// <param name="hasMorphTracks">Whether an authored morph animation was actually represented.</param>
    /// <param name="cancellationToken">Cancellation checked while inspecting source frames and clip intervals.</param>
    /// <returns>A missing animation or interval limitation, or null when the existing playback owner can present the source.</returns>
    /// <remarks>A flipbook-only document uses its maximum period as a compact seek-bar interval, not a common
    /// cycle. Automatic transport wrapping changes clip-local time only; absolute presentation time keeps
    /// every group's independently authored phase advancing.</remarks>
    private static string? PrepareFlipbookPlayback(LegacyModelDocument document, List<SceneAnimation> animations,
        bool hasMorphTracks, CancellationToken cancellationToken)
    {
        var maximumPeriodMs = 0f;
        foreach (var node in document.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.Flipbook is { } frame) maximumPeriodMs = Math.Max(maximumPeriodMs, frame.PeriodMs);
        }
        if (maximumPeriodMs <= 0) return null;
        if (document.Animation is not null && !hasMorphTracks)
            return "A flipbook clock cannot replace an authored morph animation without instantiated channels.";
        return AweFlipbookPlayback.Prepare(document.Name, maximumPeriodMs, animations, cancellationToken);
    }

    /// <summary>Retains explicit scenes and selects the source's native or legacy export policy for missing scenes.</summary>
    /// <param name="document">The source whose node order and scene definitions are retained.</param>
    /// <param name="prepareForExport">Whether a rigid document without scenes uses the legacy source-node-order walk.</param>
    /// <param name="cancellationToken">Cancellation observed while deriving implicit roots.</param>
    /// <returns>Explicit scenes, or a synthetic scene whose export fallback policy is recorded separately.</returns>
    private static SceneDefinition[] Scenes(LegacyModelDocument document, bool prepareForExport, CancellationToken cancellationToken)
    {
        if (document.Scenes.Count > 0)
            return document.Scenes.Select(static scene => new SceneDefinition(scene.Name, scene.RootNodeIndices)).ToArray();
        var sourceNodeOrder = prepareForExport && document.Skins.Count == 0;
        var children = new HashSet<int>();
        if (!sourceNodeOrder)
        {
            foreach (var node in document.Nodes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var child in node.ChildNodeIndices)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    children.Add(child);
                }
            }
        }
        var roots = new List<int>();
        for (var index = 0; index < document.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sourceNodeOrder || !children.Contains(index)) roots.Add(index);
        }
        var fallback = sourceNodeOrder ? "source-node-order" : "topological-roots";
        var extras = prepareForExport ? SceneJson.Serialize(new JsonObject
        {
            ["aweSceneFallback"] = fallback
        }) : null;
        return [new SceneDefinition(document.Name, roots, extras)];
    }

    /// <summary>Copies each encoded image under cancellation without retaining native decoder buffers.</summary>
    private static SceneImage[] Images(LegacyModelDocument document, CancellationToken cancellationToken)
    {
        var images = new SceneImage[document.Textures.Count];
        for (var index = 0; index < images.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var texture = document.Textures[index];
            images[index] = new SceneImage(texture.Name, texture.PngBytes, SceneJson.Serialize(new JsonObject
            {
                ["aweSourceImage"] = new JsonObject
                {
                    ["chunkId"] = texture.SourceChunkId,
                    ["width"] = texture.Width,
                    ["height"] = texture.Height,
                    ["hasTransparency"] = texture.HasTransparency,
                    ["hasSoftAlpha"] = texture.HasSoftAlpha
                }
            }), texture.MipLevels);
        }
        return images;
    }

    /// <summary>Copies original vertex order and resolves missing normal directions through the shared geometry helper.</summary>
    /// <param name="primitive">The source vertices and exact triangle indices; its arrays remain unchanged.</param>
    /// <param name="cancellationToken">Cancellation during copying and incident-triangle reconstruction.</param>
    /// <returns>Owned normalized vertices; existing unit normals and render-vertex seams are preserved.</returns>
    /// <exception cref="InvalidDataException">Invalid geometry cannot supply a finite direction for a missing normal.</exception>
    private static SceneVertex[] Vertices(ModelPrimitive primitive, CancellationToken cancellationToken)
    {
        var vertices = new SceneVertex[primitive.Vertices.Length];
        for (var index = 0; index < primitive.Vertices.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var vertex = primitive.Vertices[index];
            vertices[index] = new SceneVertex(vertex.Position, vertex.Normal, vertex.Color, vertex.TexCoord);
        }
        SceneVertexNormals.NormalizeAndRepair(vertices, primitive.Indices, cancellationToken);
        return vertices;
    }

    /// <summary>Copies each complete pose delta domain without dropping or resampling targets.</summary>
    private static IEnumerable<SceneMorphTarget> Targets(ModelPrimitive primitive, CancellationToken cancellationToken)
    {
        for (var target = 0; target < primitive.MorphTargets.Count; target++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new SceneMorphTarget("pose_" + (target + 1), Deltas(primitive.MorphTargets[target], cancellationToken));
        }
    }

    /// <summary>Allows cancellation while the neutral contract snapshots a large pose buffer.</summary>
    private static IEnumerable<Vector3> Deltas(Vector3[] deltas, CancellationToken cancellationToken)
    {
        for (var index = 0; index < deltas.Length; index++)
        {
            if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            yield return deltas[index];
        }
    }

    /// <summary>Creates exact-node morph channels and the existing ASE writer's zero-origin playback envelope.</summary>
    /// <param name="document">Validated ASE output whose animated meshes carry explicit pose times.</param>
    /// <param name="meshes">Completed shared meshes in source order, providing constant-time target counts for repeated instances.</param>
    /// <param name="durationSeconds">The latest final source pose time among instantiated animated meshes, or zero without channels.</param>
    /// <param name="cancellationToken">Cancellation checked while copying each source pose and weight key.</param>
    /// <returns>Independent mesh-instance channels preserving absolute times, last-coincident-pose selection and linear weights.</returns>
    /// <remarks>The ASE writer starts playback at zero and ends at its last emitted pose key. Mesh-local times
    /// take precedence over the document fallback; neither the first key nor the scene's frame range shifts
    /// this interval. Channels hold their endpoint pose outside their own key domain.</remarks>
    private static List<SceneMorphTrack> MorphTracks(LegacyModelDocument document, List<SceneMesh> meshes, out float durationSeconds,
        CancellationToken cancellationToken)
    {
        var tracks = new List<SceneMorphTrack>();
        durationSeconds = 0;
        for (var node = 0; node < document.Nodes.Count; node++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.Nodes[node].MeshIndex is not { } meshIndex || (uint)meshIndex >= (uint)document.Meshes.Count)
                continue;
            var mesh = document.Meshes[meshIndex];
            var targets = meshes[meshIndex].Primitives[0].MorphTargets.Count;
            if (targets == 0) continue;
            var times = mesh.FrameTimes ?? document.Animation!.FrameTimes;
            durationSeconds = Math.Max(durationSeconds, times[^1]);
            // The native ASE writer selects the last source pose at coincident times. Retain
            // every target and source time in mesh metadata, but encode each key time only once.
            var lastPoseByTime = new Dictionary<float, int>();
            for (var pose = 0; pose < times.Count; pose++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lastPoseByTime[times[pose]] = pose;
            }
            var keys = lastPoseByTime.OrderBy(static entry => entry.Key).ToArray();
            var weights = new float[checked(keys.Length * targets)];
            for (var key = 0; key < keys.Length; key++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (keys[key].Value > 0) weights[key * targets + keys[key].Value - 1] = 1;
            }
            tracks.Add(new SceneMorphTrack(node, targets, keys.Select(static entry => entry.Key), weights));
        }
        return tracks;
    }

    /// <summary>Retains optional authored palette names separately from generated scene-node labels.</summary>
    /// <param name="names">Source names in exact skin-palette order, or null when unavailable.</param>
    /// <returns>Owned object-shaped source metadata, or null without authored names.</returns>
    private static string? JointNames(IReadOnlyList<string>? names)
    {
        if (names is null) return null;
        var array = new JsonArray();
        foreach (var name in names) array.Add(name);
        return new JsonObject { ["aweJointNames"] = array }.ToJsonString();
    }

    /// <summary>Retains the complete native pose-time domain, original primitive target counts and coincident-key playback rule.</summary>
    /// <param name="mesh">Source primitives whose target slots share the same authored pose indices.</param>
    /// <param name="animation">Fallback source times when the mesh has no local timing.</param>
    /// <returns>Owned pose metadata, or null for a completely static mesh.</returns>
    private static string? PoseTiming(ModelMesh mesh, ModelMorphAnimation? animation)
    {
        var targets = MorphTargetCount(mesh);
        if (targets == 0) return null;
        var times = mesh.FrameTimes ?? animation!.FrameTimes;
        var sourceTimes = new JsonArray();
        foreach (var time in times) sourceTimes.Add((JsonNode)time);
        var timing = new JsonObject
        {
            ["version"] = 1,
            ["sourcePoseTimes"] = sourceTimes,
            ["coincidentKeyPolicy"] = "last-authored-pose"
        };
        if (mesh.Primitives.Any(primitive => primitive.MorphTargets.Count != targets))
        {
            var counts = new JsonArray();
            foreach (var primitive in mesh.Primitives) counts.Add((JsonNode)primitive.MorphTargets.Count);
            timing.Add("sourceTargetCounts", counts);
        }
        return SceneJson.Serialize(new JsonObject
        {
            ["aweAsePoseTiming"] = timing
        });
    }

    /// <summary>Finds the shared ordinal pose domain, including a static first primitive or missing trailing poses.</summary>
    /// <param name="mesh">The already admitted nonempty primitive collection.</param>
    /// <returns>The largest authored target count; every absent trailing slot has zero displacement.</returns>
    private static int MorphTargetCount(ModelMesh mesh) => mesh.Primitives.Max(static primitive => primitive.MorphTargets.Count);

    /// <summary>Maps source blend semantics after admission; additive is available only to the native presentation route.</summary>
    private static SceneAlphaMode Alpha(ModelAlphaMode mode) => mode switch
    {
        ModelAlphaMode.Opaque => SceneAlphaMode.Opaque,
        ModelAlphaMode.Mask => SceneAlphaMode.Mask,
        ModelAlphaMode.Blend => SceneAlphaMode.Blend,
        ModelAlphaMode.Add => SceneAlphaMode.Additive,
        _ => throw new InvalidDataException("Unsupported portable alpha mode.")
    };

    /// <summary>Retains hierarchy, skin identity, transforms and explicitly requested camera-dependent presentation.</summary>
    /// <param name="node">The game builder's indexed node.</param>
    /// <param name="includePresentation">Whether native sky and billboard metadata is retained.</param>
    /// <returns>An independently owned shared node with the same children and instance binding.</returns>
    private static SceneNode Node(ModelNode node, bool includePresentation)
    {
        var presentation = includePresentation ? Presentation(node) : null;
        return node.LocalTrs is { } trs
            ? new SceneNode(node.Name, new SceneTrs(trs.Translation, trs.Rotation, trs.Scale),
                node.ChildNodeIndices, node.MeshIndex, skinIndex: node.SkinIndex, presentation: presentation)
            : new SceneNode(node.Name, node.Transform, node.ChildNodeIndices, node.MeshIndex, skinIndex: node.SkinIndex,
                presentation: presentation);
    }

    /// <summary>Maps only the game's known camera-facing conventions; sky inheritance remains a shared graph responsibility.</summary>
    /// <param name="node">The source node, whose transform and label are retained separately.</param>
    /// <returns>Immutable typed presentation, or null for an ordinary node.</returns>
    private static SceneNodePresentation? Presentation(ModelNode node)
    {
        if (!node.Sky && node.Billboard is null && node.Flipbook is null) return null;
        var mode = node.Billboard switch
        {
            null => SceneBillboardMode.None,
            ModelBillboard.Axial => SceneBillboardMode.AxialY,
            ModelBillboard.Spherical => SceneBillboardMode.CameraPlane,
            _ => throw new InvalidDataException("Unknown source billboard mode.")
        };
        var flipbook = node.Flipbook is { } frame
            ? new SceneFlipbookFrame(frame.Group.ToString(CultureInfo.InvariantCulture), frame.Frame, frame.Count, frame.PeriodMs / 1000d)
            : null;
        return new SceneNodePresentation(node.Sky, mode, flipbook);
    }

    /// <summary>Copies every positive influence, merging repeated palette entries instead of pruning them.</summary>
    /// <param name="primitive">The exact vertex domain and complete or legacy binding list.</param>
    /// <param name="cancellationToken">Cancellation checked while visiting vertices and influences.</param>
    /// <returns>Owned vertex-major bindings padded with zero-weight slot zero, or null for rigid primitives.</returns>
    /// <exception cref="InvalidDataException">Binding indices, weights or vertex counts are malformed.</exception>
    private static SceneSkinInfluences? SkinInfluences(ModelPrimitive primitive, CancellationToken cancellationToken)
    {
        if (primitive.VertexSkin is not { } source) return null;
        if (source.Count != primitive.Vertices.Length) throw new InvalidDataException("A skin binding must match every source vertex.");
        var rows = new List<ModelVertexInfluence>[source.Count];
        var stride = 1;
        for (var vertex = 0; vertex < source.Count; vertex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var binding = source[vertex];
            var merged = new Dictionary<int, double>();
            var count = binding.AllInfluences?.Count ?? 4;
            for (var slot = 0; slot < count; slot++)
            {
                if ((slot & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                var influence = binding.AllInfluences is { } complete ? complete[slot] : LegacyInfluence(binding, slot);
                if (influence.JointIndex < 0 || !float.IsFinite(influence.Weight) || influence.Weight < 0)
                    throw new InvalidDataException("Skin influences require finite nonnegative weights and palette indices.");
                if (influence.Weight > 0)
                    merged[influence.JointIndex] = merged.GetValueOrDefault(influence.JointIndex) + influence.Weight;
            }
            var row = merged.Select(static pair => new ModelVertexInfluence(pair.Key, (float)pair.Value)).ToList();
            if (row.Count == 0) throw new InvalidDataException("A vertex has no positive skin influence; no fallback joint is inferred.");
            rows[vertex] = row;
            stride = Math.Max(stride, row.Count);
        }
        var joints = new int[checked(source.Count * stride)];
        var weights = new float[joints.Length];
        for (var vertex = 0; vertex < rows.Length; vertex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var slot = 0; slot < rows[vertex].Count; slot++)
            {
                if ((slot & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                joints[vertex * stride + slot] = rows[vertex][slot].JointIndex;
                weights[vertex * stride + slot] = rows[vertex][slot].Weight;
            }
        }
        return new SceneSkinInfluences(stride, joints, weights);
    }

    /// <summary>Reads one legacy floating-point joint slot without truncating fractional or overflowing indices.</summary>
    /// <param name="binding">The original four-slot reader result.</param>
    /// <param name="slot">A slot from zero through three.</param>
    /// <returns>The integral palette index and unchanged weight.</returns>
    [SuppressMessage("Major Code Smell", "S1244:Floating point numbers should not be tested for equality",
        Justification = "Serialized joint identifiers must be exactly integral; an approximate comparison would admit a different palette index.")]
    private static ModelVertexInfluence LegacyInfluence(ModelVertexSkin binding, int slot)
    {
        var joint = binding.Joints[slot];
        if (!float.IsFinite(joint) || joint < 0 || joint >= 2147483648f || joint != MathF.Truncate(joint))
            throw new InvalidDataException("A legacy skin joint is not an integral palette index.");
        return new ModelVertexInfluence((int)joint, binding.Weights[slot]);
    }

    /// <summary>Copies every skeletal clip in source order with exact duration and interpolation semantics.</summary>
    /// <param name="document">The normalized game output.</param>
    /// <param name="prepareForExport">Whether standard channels use the legacy sorted, last-coincident-value export policy.</param>
    /// <param name="cancellationToken">Cancellation checked during channel and key traversal.</param>
    /// <returns>Independent clips preserving duplicate display names and exact target node indices.</returns>
    private static List<SceneAnimation> SkeletalAnimations(LegacyModelDocument document, bool prepareForExport,
        CancellationToken cancellationToken)
    {
        var animations = new List<SceneAnimation>(document.SkeletalAnimations.Count);
        foreach (var source in document.SkeletalAnimations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var transforms = prepareForExport
                ? AweExportTransformTracks.Create(source, cancellationToken)
                : CopyTransformTracks(source, cancellationToken);
            var matrices = new List<SceneMatrixTrack>(source.MatrixTracks.Count);
            foreach (var track in source.MatrixTracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var interpolation = track.Interpolation switch
                {
                    ModelKeyframeInterpolation.StepNext => SceneMatrixInterpolation.NextKey,
                    ModelKeyframeInterpolation.Linear => SceneMatrixInterpolation.LinearExtrapolatedEnd,
                    ModelKeyframeInterpolation.QuadraticGranny2 => SceneMatrixInterpolation.QuadraticGranny2,
                    _ => throw new InvalidDataException("The model matrix interpolation is unsupported.")
                };
                matrices.Add(new SceneMatrixTrack(track.NodeIndex, track.Times, track.Matrices, interpolation,
                    track.CurveDurationSeconds));
            }
            if (transforms.Count == 0 && matrices.Count == 0 && source.TransformBases.Count == 0)
                throw new InvalidDataException("An authored skeletal clip contains no supported channels.");
            animations.Add(new SceneAnimation(source.Name, [], transformTracks: transforms,
                matrixTracks: matrices, durationSeconds: source.Duration, transformBases: source.TransformBases));
        }
        return animations;
    }

    /// <summary>Copies source transform channels exactly for strict native admission.</summary>
    /// <param name="source">The clip whose key order, component lengths and repeated targets are retained.</param>
    /// <param name="cancellationToken">Cancellation checked while copying channels and values.</param>
    /// <returns>Independent channels in authored track and component order.</returns>
    private static List<SceneTransformTrack> CopyTransformTracks(ModelSkeletalAnimation source,
        CancellationToken cancellationToken)
    {
        var transforms = new List<SceneTransformTrack>();
        foreach (var track in source.Tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (track.Translations is { } translations)
                transforms.Add(new SceneTransformTrack(track.NodeIndex, SceneTransformProperty.Translation,
                    track.Times, VectorValues(translations, cancellationToken)));
            if (track.Rotations is { } rotations)
                transforms.Add(new SceneTransformTrack(track.NodeIndex, SceneTransformProperty.Rotation,
                    track.Times, RotationValues(rotations, cancellationToken)));
            if (track.Scales is { } scales)
                transforms.Add(new SceneTransformTrack(track.NodeIndex, SceneTransformProperty.Scale,
                    track.Times, VectorValues(scales, cancellationToken)));
        }
        return transforms;
    }

    /// <summary>Copies vector channels under cancellation without changing key order or values.</summary>
    /// <param name="values">Parallel source vectors.</param>
    /// <param name="cancellationToken">Cancellation checked for every key.</param>
    /// <returns>Key-major XYZ scalar values.</returns>
    private static IEnumerable<float> VectorValues(IReadOnlyList<Vector3> values, CancellationToken cancellationToken)
    {
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return value.X;
            yield return value.Y;
            yield return value.Z;
        }
    }

    /// <summary>Copies already normalized reader rotations without changing signs or interpolation.</summary>
    /// <param name="values">Parallel source quaternions.</param>
    /// <param name="cancellationToken">Cancellation checked for every key.</param>
    /// <returns>Key-major XYZW scalar values.</returns>
    private static IEnumerable<float> RotationValues(IReadOnlyList<Quaternion> values, CancellationToken cancellationToken)
    {
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return value.X;
            yield return value.Y;
            yield return value.Z;
            yield return value.W;
        }
    }

    /// <summary>Names only explicitly identified producer families.</summary>
    /// <param name="kind">The admitted game builder identity.</param>
    /// <returns>The stable source-format identifier retained by shared rendering and export.</returns>
    private static string SourceFormat(ModelSourceKind kind) => kind switch
    {
        ModelSourceKind.Ase => "ASE",
        ModelSourceKind.Granny1 => "Granny1",
        ModelSourceKind.Granny2 => "Granny2",
        ModelSourceKind.Omt => "OMT",
        _ => throw new InvalidDataException("The model has no supported producer identity.")
    };
}
