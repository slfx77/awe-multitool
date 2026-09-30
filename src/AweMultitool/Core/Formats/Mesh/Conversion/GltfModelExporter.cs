using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;
using SharpGLTF.Validation;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>
///     Builds a glTF 2.0 binary (GLB) from a <see cref="LegacyModelDocument" />.
/// </summary>
public static class GltfModelExporter
{
    /// <summary>
    ///     Builds a GLB in memory for this tool's own viewer. Returns <c>(null, 0)</c> when the
    ///     document has no geometry.
    /// </summary>
    /// <param name="document">The complete model retained without mutation during encoding.</param>
    /// <returns>The browser-compatible bytes and exact triangle count, or no bytes for absent geometry.</returns>
    /// <remarks>
    ///     Additive effects keep their original art and carry a <c>blend: "add"</c> tag, because the
    ///     viewer reproduces the engine's blending exactly. CLI interchange export bakes instead — see
    ///     <see cref="Save(LegacyModelDocument, string, string, CancellationToken)" />.
    /// </remarks>
    public static (byte[]? GlbBytes, int Triangles) BuildGlbBytes(LegacyModelDocument document) =>
        BuildBrowserGlbBytes(document, CancellationToken.None);

    /// <summary>Encodes the existing browser representation while observing the owning preview's cancellation.</summary>
    /// <param name="document">Owned prepared geometry and complete bindings; browser projection leaves them unchanged.</param>
    /// <param name="cancellationToken">Cancels adaptation, shared graph construction and guarded encoding.</param>
    /// <returns>The compatible GLB and triangle count, or no bytes when geometry is absent.</returns>
    internal static (byte[]? GlbBytes, int Triangles) BuildBrowserGlbBytes(LegacyModelDocument document,
        CancellationToken cancellationToken) =>
        EncodePresentation(document, retainBrowserProjection: true, cancellationToken);

    /// <summary>Encodes generated GUI exports with complete skin bindings, exact native rest matrices and original presentation materials.</summary>
    /// <param name="document">The completed source model, including all authored influences.</param>
    /// <param name="cancellationToken">Cancellation observed throughout shared adaptation and encoding.</param>
    /// <returns>The complete presentation GLB and exact triangle count, or no bytes for absent geometry.</returns>
    /// <exception cref="NotSupportedException">A remaining compatibility path would discard skin influences.</exception>
    /// <remarks>Nonportable rest transforms use the shared native matrix protocol. Their exact presentation
    /// requires a matrix-aware consumer; this method does not claim an ordinary glTF rest-pose fallback.</remarks>
    internal static (byte[]? GlbBytes, int Triangles) BuildExportGlbBytes(LegacyModelDocument document,
        CancellationToken cancellationToken) =>
        EncodePresentation(document, retainBrowserProjection: false, cancellationToken);

    /// <summary>Uses the shared encoder with viewer materials and an explicit browser compatibility policy.</summary>
    /// <param name="document">The source-independent prepared model.</param>
    /// <param name="retainBrowserProjection">Whether the browser's established four-slot skin representation is permitted.</param>
    /// <param name="cancellationToken">Cancellation observed during graph construction and encoding.</param>
    /// <returns>The owned GLB bytes and exact triangle count, or no bytes for absent geometry.</returns>
    private static (byte[]? GlbBytes, int Triangles) EncodePresentation(LegacyModelDocument document,
        bool retainBrowserProjection, CancellationToken cancellationToken)
    {
        var (model, triangles) = BuildModel(document, GltfExportIntent.Viewer, retainBrowserProjection, cancellationToken);
        if (model is null)
        {
            return (null, 0);
        }

        var intermediate = new GltfDocument(model, "Awe", document.Name, GltfExportIntent.Viewer);
        return (GltfExporter.Encode(intermediate, cancellationToken), triangles);
    }

    /// <summary>
    ///     Writes a GLB to disk. The output directory is only created once the model is valid.
    /// </summary>
    /// <param name="document">The completed application model, retained without mutation during encoding.</param>
    /// <param name="outputDirectory">The selected output directory.</param>
    /// <param name="stem">The existing portable output filename stem.</param>
    /// <param name="cancellationToken">Cancellation checked around model construction and at the shared publication boundary.</param>
    /// <returns>The committed path and exact exported triangle count, or no path when geometry is absent.</returns>
    /// <exception cref="NotSupportedException">A remaining compatibility path would discard skin influences.</exception>
    /// <remarks>
    ///     Additive effects receive their established brightness-as-alpha image approximation.
    ///     Matrix animations retain complete keys in explicit versioned metadata; ordinary consumers
    ///     receive valid bind geometry and supported standard channels. Complete matrix playback requires
    ///     a consumer of that metadata, while sky, billboard and flipbook effects retain their existing tags.
    /// </remarks>
    public static (string? OutputPath, int Triangles) Save(LegacyModelDocument document, string outputDirectory, string stem,
        CancellationToken cancellationToken = default) =>
        Save(document, outputDirectory, stem, overwrite: true, cancellationToken);

    /// <summary>Writes the established interchange representation with an explicit atomic replacement policy.</summary>
    /// <param name="document">The unchanged prepared application model.</param>
    /// <param name="outputDirectory">The captured output directory, created only for valid drawable geometry.</param>
    /// <param name="stem">The caller's planned filename stem.</param>
    /// <param name="overwrite">Whether the shared publisher may replace an existing output.</param>
    /// <param name="cancellationToken">Cancels encoding and publication before the atomic commit.</param>
    /// <returns>The committed path and exact exported triangle count, or no path for empty geometry.</returns>
    /// <exception cref="IOException">An existing output is protected or output publication fails.</exception>
    /// <exception cref="NotSupportedException">Complete source fidelity cannot be preserved by the existing writer.</exception>
    /// <exception cref="OperationCanceledException">Encoding or pre-publication work is canceled.</exception>
    public static (string? OutputPath, int Triangles) Save(LegacyModelDocument document, string outputDirectory, string stem,
        bool overwrite, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var intent = GetInterchangeIntent(document);
        var (model, triangles) = BuildModel(document, intent, retainBrowserProjection: false, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (model is null)
        {
            return (null, 0);
        }

        var intermediate = new GltfDocument(model, "Awe", document.Name, intent);
        var outputPath = GltfExporter.Save(intermediate, outputDirectory, stem, overwrite, cancellationToken);
        return (outputPath, triangles);
    }

    /// <summary>Declares the disk representation required by the model's existing complete animation channels.</summary>
    /// <param name="document">The prepared model, retained without mutation during planning and export.</param>
    /// <returns>Strict interchange for ordinary channels, or the explicit matrix-sidecar policy when matrix keys exist.</returns>
    /// <exception cref="ArgumentNullException">The prepared model is null.</exception>
    internal static GltfExportIntent GetInterchangeIntent(LegacyModelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.SkeletalAnimations.Any(static clip => clip.MatrixTracks.Count > 0)
            ? GltfExportIntent.InterchangeWithMatrixSidecar : GltfExportIntent.Interchange;
    }

    /// <summary>Identifies source bindings that the retained browser's four-slot representation cannot preserve.</summary>
    /// <param name="document">The complete model captured for preview and export.</param>
    /// <param name="cancellationToken">Cancellation observed while scanning prepared vertex bindings.</param>
    /// <returns>Whether any vertex has more than four authored influences.</returns>
    internal static bool HasExtendedSkinInfluences(LegacyModelDocument document, CancellationToken cancellationToken)
    {
        foreach (var mesh in document.Meshes)
        {
            foreach (var primitive in mesh.Primitives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (primitive.VertexSkin is not { } bindings) continue;
                foreach (var binding in bindings)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (binding.AllInfluences is { Count: > 4 }) return true;
                }
            }
        }
        return false;
    }

    /// <summary>Identifies prepared file output that cannot reuse the retained browser's representation.</summary>
    /// <param name="document">The complete prepared model, borrowed without mutation.</param>
    /// <param name="cancellationToken">Cancellation observed while inspecting bindings and node transforms.</param>
    /// <returns>Whether complete influences, repaired attributes, exact transforms or independent clip identities require separate file output.</returns>
    internal static bool RequiresSeparateFileExport(LegacyModelDocument document, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return HasCollidingClipNames(document) ||
            document.SkeletalAnimations.Any(static clip => clip.TransformBases.Count > 0) ||
            HasExtendedSkinInfluences(document, cancellationToken) ||
            HasNonportableRestTransforms(document, cancellationToken) ||
            AweExportAttributeDefaults.RequiresPreparation(document, cancellationToken);
    }

    /// <summary>Identifies name collisions for which generated native files must retain independent source clips.</summary>
    /// <param name="document">The source animation labels and possible morph clock.</param>
    /// <returns>Whether compatibility export merges or rejects labels that native clip indices distinguish.</returns>
    private static bool HasCollidingClipNames(LegacyModelDocument document)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (document.Animation is { } morph) names.Add(morph.Name);
        else if (document.Meshes.Any(static mesh => mesh.Primitives.Any(static primitive => primitive.MorphTargets.Count > 0)))
            names.Add("idle");
        return document.SkeletalAnimations.Any(clip => !names.Add(clip.Name));
    }

    /// <summary>Detects raw local transforms that require Shared's exact native matrix metadata.</summary>
    /// <param name="document">The source whose explicit TRS nodes retain their existing standard representation.</param>
    /// <param name="cancellationToken">Cancellation observed for every source node.</param>
    /// <returns>Whether at least one raw matrix cannot be written as a standard local glTF matrix.</returns>
    private static bool HasNonportableRestTransforms(LegacyModelDocument document, CancellationToken cancellationToken)
    {
        foreach (var node in document.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.LocalTrs is null &&
                !Matrix4x4Factory.IsValid(node.Transform, Matrix4x4Factory.MatrixCheck.LocalTransform)) return true;
        }
        return false;
    }

    /// <summary>Prepares supported source semantics and explicit compatibility policies for the shared graph writer.</summary>
    /// <param name="document">The completed source model, which is never mutated.</param>
    /// <param name="intent">The explicit preview or disk policy, including preserved matrix sidecars when required.</param>
    /// <param name="retainBrowserProjection">Whether the retained browser's reduced skin representation is permitted.</param>
    /// <param name="cancellationToken">Cancellation observed during shared adaptation and graph construction.</param>
    /// <returns>The owned graph and exact instance triangle count, or no graph for absent geometry.</returns>
    private static (ModelRoot? Model, int Triangles) BuildModel(
        LegacyModelDocument document, GltfExportIntent intent, bool retainBrowserProjection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();

        if (retainBrowserProjection || intent != GltfExportIntent.Viewer || document.RequiresLegacyBindExport)
            document = GrannyBindCompatibility.Prepare(document, cancellationToken);
        if (TryAdaptForSharedExport(document, intent, retainBrowserProjection, out var neutral,
            out var legacyProjection, out var presentationSource, cancellationToken))
            return BuildSharedModel(document, neutral, presentationSource, intent, legacyProjection,
                retainBrowserProjection, cancellationToken);

        if (document.SkeletalAnimations.Any(static clip => clip.TransformBases.Count > 0))
            throw new NotSupportedException("Exact root placement requires the shared scene exporter.");
        if (!retainBrowserProjection && HasExtendedSkinInfluences(document, cancellationToken))
            throw new NotSupportedException(
                "Complete skin influences cannot be exported through this model's remaining compatibility path.");

        if (document.SkeletalAnimations.Any(static clip => clip.MatrixTracks.Count > 0) &&
            document.Skins.Count == 0)
        {
            throw new InvalidDataException(
                "Matrix animation requires a skinned node hierarchy; the document has no skins.");
        }

        if (document.Skins.Count > 0)
        {
            ValidateLegacySkinnedRestTransforms(document, cancellationToken);
            throw new NotSupportedException("The prepared skinned model requires unsupported shared export semantics.");
        }

        if (!AweRigidExportProjection.TryPrepare(document, out var rigid, cancellationToken, legacyRigidPolicy: true))
            throw new NotSupportedException("The prepared rigid model cannot retain its world placements.");
        if (rigid.Meshes.Count == 0) return (null, 0);
        rigid = AweExportAttributeDefaults.Prepare(rigid, cancellationToken);
        rigid = AweExportGeometry.Prepare(rigid, cancellationToken, retainOnlyReachable: true);
        if (!ModelNeutralSceneAdapter.TryAdaptForExport(rigid, false, out neutral, out var reason, cancellationToken,
            retainLegacyClipOrder: true, discloseNativeLimitations: true, morphClockSource: document,
            legacyRigidExport: true))
            throw new InvalidDataException(reason ?? "The prepared rigid model has unsupported export semantics.");
        return BuildSharedModel(document, neutral, rigid, intent, false, retainBrowserProjection,
            cancellationToken, legacyRigidExport: true);
    }

    /// <summary>Constructs every admitted graph through the shared writer and adds existing application aliases.</summary>
    /// <param name="source">The original prepared document supplying validation and clip-name policy.</param>
    /// <param name="scene">The complete shared export snapshot.</param>
    /// <param name="presentationSource">The source-indexed projected nodes and materials supplying browser aliases.</param>
    /// <param name="intent">Viewer, interchange or explicit matrix-sidecar output policy.</param>
    /// <param name="legacyProjection">Whether skinned output retains the toolkit's matrix-name validation.</param>
    /// <param name="retainBrowserProjection">Whether the retained browser requires reduced compatibility behavior.</param>
    /// <param name="cancellationToken">Cancellation during counting, preparation and shared graph construction.</param>
    /// <param name="legacyRigidExport">Whether raw rigid presentation tags retain historical custom values.</param>
    /// <returns>The shared graph and instance triangle count, or no graph without drawable geometry.</returns>
    private static (ModelRoot? Model, int Triangles) BuildSharedModel(LegacyModelDocument source,
        ModelDocument scene, LegacyModelDocument presentationSource, GltfExportIntent intent, bool legacyProjection,
        bool retainBrowserProjection, CancellationToken cancellationToken, bool legacyRigidExport = false)
    {
        var triangles = SceneValidation.CountSceneTriangles(scene, cancellationToken);
        if (triangles == 0) return (null, 0);
        if (legacyProjection) AweExportAnimationClips.ValidateMatrixNames(source, cancellationToken);
        var bakeAdditiveAlpha = intent != GltfExportIntent.Viewer;
        if (bakeAdditiveAlpha && scene.Materials.Any(static material => material.AlphaMode == SceneAlphaMode.Additive))
            scene = SceneAdditiveInterchange.Prepare(scene, cancellationToken);
        var graph = scene.Animations.Any(static clip =>
            clip.TransformTracks.Any(static track => track.GrannyCurve is not null))
            ? SceneGltfBuilder.BuildWithGrannyAnimation(scene, intent, cancellationToken)
            : SceneGltfBuilder.Build(scene, intent, cancellationToken);
        AweGltfPresentationMetadata.Apply(graph.Model, presentationSource, !bakeAdditiveAlpha,
            cancellationToken, legacyRigidExport);
        if (retainBrowserProjection || intent != GltfExportIntent.Viewer || !HasCollidingClipNames(source))
            AweGltfMatrixMetadata.Apply(graph.Model, cancellationToken);
        GltfNormalSmoother.SmoothNormals(graph.Model, cancellationToken);
        return (graph.Model, triangles);
    }

    /// <summary>Admits ASE, OMT, Granny and prepared skinned output before optional rigid compatibility projection.</summary>
    /// <param name="document">The existing game model and its explicit producer.</param>
    /// <param name="intent">Whether the output serves the retained viewer or ordinary interchange consumers.</param>
    /// <param name="retainBrowserProjection">Whether complete bindings use the retained browser's explicit four-slot projection.</param>
    /// <param name="scene">The immutable shared scene, or null when explicit compatibility preparation is still required.</param>
    /// <param name="legacyProjection">Whether successful output retains the toolkit's historical skin and animation policies.</param>
    /// <param name="presentationSource">The projected source-indexed hierarchy whose compatibility tags match the exported placements.</param>
    /// <param name="cancellationToken">Cancellation checked before admission and while copying the source.</param>
    /// <returns>Whether the requested consumer can read the shared representation without changing existing behavior.</returns>
    private static bool TryAdaptForSharedExport(LegacyModelDocument document, GltfExportIntent intent, bool retainBrowserProjection,
        [NotNullWhen(true)] out ModelDocument? scene, out bool legacyProjection, out LegacyModelDocument presentationSource,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        scene = null;
        legacyProjection = false;
        presentationSource = document;
        if (document.SourceKind is not (ModelSourceKind.Ase or ModelSourceKind.Omt or ModelSourceKind.Granny1 or ModelSourceKind.Granny2)
            && !(document.SourceKind == ModelSourceKind.Generic && document.Skins.Count > 0)) return false;
        if (document.Skins.Count == 0 && document.SkeletalAnimations.Count > 0) return false;

        var legacySkinned = document.Skins.Count > 0 && RequiresLegacySkinPolicy(document, cancellationToken);
        IReadOnlySet<int>? legacyAnimationNodes = null;
        if (legacySkinned)
        {
            legacyAnimationNodes = ReachedSkinnedNodes(document, cancellationToken);
            if (!HasDrawableSkinnedGeometry(document, legacyAnimationNodes, cancellationToken))
            {
                scene = new ModelDocument("AWE-prepared", document.Name,
                    [new SceneDefinition(document.Name, [])], [], [], sourceIdentity: document.SourceIdentity);
                return true;
            }
            if (document.SkeletalAnimations.Any(static clip => clip.TransformBases.Count > 0))
                throw new NotSupportedException("Exact root placement requires the shared scene exporter.");
            if (!retainBrowserProjection && HasExtendedSkinInfluences(document, cancellationToken))
                throw new NotSupportedException("Complete skin influences cannot be exported through this model's remaining compatibility path.");
            ValidateMatrixAnimations(document, legacyAnimationNodes, cancellationToken);
        }
        var complete = AweExportAttributeDefaults.Prepare(document, cancellationToken);
        var repairedAttributes = !ReferenceEquals(complete, document);
        document = complete;
        var morphClockSource = document;
        var legacyOutput = retainBrowserProjection || intent != GltfExportIntent.Viewer;
        var extendedSkin = legacyOutput && HasExtendedSkinInfluences(document, cancellationToken);
        legacyProjection = legacySkinned || retainBrowserProjection && extendedSkin ||
            repairedAttributes && legacyOutput && (retainBrowserProjection || !extendedSkin);
        if (legacySkinned)
            document = AweExportSkinProjection.PrepareLegacyHierarchy(document, legacyAnimationNodes!, cancellationToken);
        if (legacyProjection && (document.Skins.Count > 0 || legacySkinned))
            document = AweExportSkinProjection.Prepare(document, cancellationToken, force: true,
                browserOutput: retainBrowserProjection);
        if (legacySkinned)
            document = AweExportGeometry.Prepare(document, cancellationToken, retainOnlyReachable: true);
        // Retain exact composed rigid placements when ordinary glTF can represent them.
        if (legacyOutput && HasNonportableRestTransforms(document, cancellationToken))
        {
            var recovered = AweExportGeometry.Prepare(document, cancellationToken);
            if (!AweRigidExportProjection.TryPrepare(recovered, out var projected, cancellationToken)) return false;
            document = projected;
        }
        presentationSource = document;
        return ModelNeutralSceneAdapter.TryAdaptForExport(document,
            !legacySkinned && !retainBrowserProjection && intent == GltfExportIntent.Viewer, out scene, out _, cancellationToken,
            retainLegacyClipOrder: legacyProjection || (legacyOutput && document.NativePreviewLimitations.Count > 0),
            discloseNativeLimitations: true, morphClockSource: morphClockSource, legacyAnimationNodes: legacyAnimationNodes);
    }

    /// <summary>Identifies skinned cases formerly handled by the removed compatibility graph builder.</summary>
    /// <param name="source">The original prepared model whose valid shared paths remain unchanged.</param>
    /// <param name="token">Cancellation while inspecting original channels.</param>
    /// <returns>Whether historical hierarchy, four-slot bindings and channel policy are required.</returns>
    private static bool RequiresLegacySkinPolicy(LegacyModelDocument source, CancellationToken token)
    {
        if (source.SourceKind is ModelSourceKind.Generic or ModelSourceKind.Ase) return true;
        foreach (var clip in source.SkeletalAnimations)
        {
            token.ThrowIfCancellationRequested();
            foreach (var nodeIndex in clip.MatrixTracks.Select(static track => track.NodeIndex))
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(clip.Name) || (uint)nodeIndex >= (uint)source.Nodes.Count ||
                    source.Nodes[nodeIndex].LocalTrs is not null) return true;
            }
            foreach (var track in clip.Tracks)
                foreach (var time in track.Times)
                {
                    token.ThrowIfCancellationRequested();
                    if (!float.IsFinite(time) || time < 0) return true;
                }
        }
        return false;
    }

    /// <summary>Preserves the retained browser's matrix failures without rebuilding its former skinned graph.</summary>
    /// <param name="source">The prepared model refused by shared adaptation.</param>
    /// <param name="token">Cancellation checked while validating reached raw transforms.</param>
    /// <exception cref="ArgumentException">A reached raw matrix is nonfinite, nonaffine or noninvertible.</exception>
    /// <exception cref="SharpGLTF.Validation.DataException">A reached raw matrix cannot be decomposed for ordinary glTF.</exception>
    private static void ValidateLegacySkinnedRestTransforms(LegacyModelDocument source, CancellationToken token)
    {
        var reached = ReachedSkinnedNodes(source, token);
        foreach (var index in reached)
        {
            token.ThrowIfCancellationRequested();
            if (source.Nodes[index].LocalTrs is null)
                Matrix4x4Factory.GuardMatrix("matrix", source.Nodes[index].Transform,
                    Matrix4x4Factory.MatrixCheck.WorldTransform);
        }

        // Node construction used to precede schema validation. Keep that error ordering,
        // using the toolkit's matrix guard directly without allocating an export graph.
        var validation = new ValidationResult(null, ValidationMode.Strict).GetContext();
        foreach (var index in reached)
        {
            token.ThrowIfCancellationRequested();
            if (source.Nodes[index].LocalTrs is null)
                validation.IsMatrix4x3(("nodes.matrix", index), source.Nodes[index].Transform);
        }
    }

    /// <summary>Finds source node identities visited by the historical skinned root traversal.</summary>
    /// <param name="source">Original roots and child references.</param>
    /// <param name="token">Cancellation checked at every node and edge.</param>
    /// <returns>A bounded set of original node indices, without recursion.</returns>
    private static HashSet<int> ReachedSkinnedNodes(LegacyModelDocument source, CancellationToken token)
    {
        var result = new HashSet<int>();
        var pending = new Stack<int>();
        foreach (var root in SkinnedRoots(source, token)) pending.Push(root);
        while (pending.TryPop(out var index))
        {
            token.ThrowIfCancellationRequested();
            if ((uint)index >= (uint)source.Nodes.Count || !result.Add(index)) continue;
            foreach (var child in source.Nodes[index].ChildNodeIndices)
            {
                token.ThrowIfCancellationRequested();
                pending.Push(child);
            }
        }
        return result;
    }

    /// <summary>Preserves no-output ordering before animation validation without constructing a graph.</summary>
    /// <param name="source">The original skinned document.</param>
    /// <param name="nodes">Source nodes reached by the historical traversal.</param>
    /// <param name="token">Cancellation while checking attachments, palettes and triangle references.</param>
    /// <returns>Whether any admitted attachment contains a valid triangle.</returns>
    /// <exception cref="InvalidDataException">A drawable attachment has incomplete triangle tuples.</exception>
    private static bool HasDrawableSkinnedGeometry(LegacyModelDocument source, IReadOnlySet<int> nodes, CancellationToken token)
    {
        var drawable = false;
        foreach (var index in nodes)
        {
            token.ThrowIfCancellationRequested();
            var node = source.Nodes[index];
            if (node.MeshIndex is not { } mesh || (uint)mesh >= (uint)source.Meshes.Count) continue;
            if (node.SkinIndex is { } skin && (uint)skin < (uint)source.Skins.Count)
            {
                var missingJoint = false;
                foreach (var joint in source.Skins[skin].JointNodeIndices)
                {
                    token.ThrowIfCancellationRequested();
                    missingJoint |= !nodes.Contains(joint);
                }
                if (missingJoint) continue;
            }
            foreach (var primitive in source.Meshes[mesh].Primitives)
            {
                token.ThrowIfCancellationRequested();
                if (primitive.Indices.Length % 3 != 0)
                    throw new InvalidDataException($"Mesh primitive '{primitive.Name}' has {primitive.Indices.Length} indices; triangle indices must come in complete triples.");
                for (var offset = 0; offset < primitive.Indices.Length; offset += 3)
                {
                    token.ThrowIfCancellationRequested();
                    drawable |= (uint)primitive.Indices[offset] < (uint)primitive.Vertices.Length &&
                        (uint)primitive.Indices[offset + 1] < (uint)primitive.Vertices.Length &&
                        (uint)primitive.Indices[offset + 2] < (uint)primitive.Vertices.Length;
                }
            }
        }
        return drawable;
    }

    /// <summary>Uses explicit scene roots, otherwise nodes without a source parent.</summary>
    /// <param name="document">The unchanged source topology.</param>
    /// <param name="token">Cancellation checked while finding parentless nodes.</param>
    /// <returns>Source root indices in their established order.</returns>
    private static IEnumerable<int> SkinnedRoots(LegacyModelDocument document, CancellationToken token)
    {
        if (document.Scenes.Count > 0)
        {
            return document.Scenes.SelectMany(static s => s.RootNodeIndices).Distinct();
        }

        var children = new HashSet<int>();
        foreach (var node in document.Nodes)
        {
            foreach (var child in node.ChildNodeIndices)
            {
                token.ThrowIfCancellationRequested();
                children.Add(child);
            }
        }

        return Enumerable.Range(0, document.Nodes.Count).Where(index => !children.Contains(index));
    }

    /// <summary>
    ///     Validates the custom matrix-animation surface before any accessor or metadata is emitted.
    /// </summary>
    /// <remarks>
    ///     Matrix tracks deliberately target raw-matrix child nodes, while ordinary glTF translation
    ///     and rotation continue to target their animated parents. Rejecting overlap here prevents a
    ///     viewer from having two different transform representations fight over the same node.
    /// </remarks>
    /// <param name="document">Original matrix channels, prior to export-only hierarchy projection.</param>
    /// <param name="nodes">The historical exported node tree's source identities.</param>
    /// <param name="token">Cancellation checked per track and key.</param>
    /// <exception cref="InvalidDataException">An authored matrix channel violates the established sidecar contract.</exception>
    private static void ValidateMatrixAnimations(
        LegacyModelDocument document, IReadOnlySet<int> nodes, CancellationToken token)
    {
        AweExportAnimationClips.ValidateMatrixNames(document, token);
        foreach (var clip in document.SkeletalAnimations)
        {
            if (clip.MatrixTracks.Count == 0)
            {
                continue;
            }

            if (!float.IsFinite(clip.Duration) || clip.Duration < 0)
            {
                throw new InvalidDataException(
                    $"Matrix animation '{clip.Name}' has invalid duration {clip.Duration}.");
            }

            var clipTargets = new HashSet<int>();
            foreach (var track in clip.MatrixTracks)
            {
                token.ThrowIfCancellationRequested();
                var context = $"Matrix animation '{clip.Name}' node {track.NodeIndex}";
                if ((uint)track.NodeIndex >= (uint)document.Nodes.Count ||
                    !nodes.Contains(track.NodeIndex))
                {
                    throw new InvalidDataException($"{context} does not exist in the exported node tree.");
                }

                if (document.Nodes[track.NodeIndex].LocalTrs is not null)
                {
                    throw new InvalidDataException(
                        $"{context} carries TRS state; a matrix track must target its raw-matrix child.");
                }

                if (!clipTargets.Add(track.NodeIndex))
                {
                    throw new InvalidDataException($"{context} has more than one matrix track.");
                }

                if (clip.Tracks.Any(candidate => candidate.NodeIndex == track.NodeIndex))
                {
                    throw new InvalidDataException(
                        $"{context} is also targeted by an ordinary TRS track.");
                }

                if (track.Interpolation is not (
                    ModelKeyframeInterpolation.StepNext or ModelKeyframeInterpolation.Linear or
                    ModelKeyframeInterpolation.QuadraticGranny2))
                {
                    throw new InvalidDataException(
                        $"{context} has unsupported interpolation value {(int)track.Interpolation}.");
                }

                if (!float.IsFinite(track.CurveDurationSeconds) || track.CurveDurationSeconds < 0 ||
                    (track.Interpolation != ModelKeyframeInterpolation.QuadraticGranny2 && track.CurveDurationSeconds != 0))
                    throw new InvalidDataException($"{context} has an invalid quadratic curve duration.");

                if (track.Times is null || track.Matrices is null)
                {
                    throw new InvalidDataException($"{context} has null key data.");
                }

                if (track.Times.Count == 0 || track.Times.Count != track.Matrices.Count)
                {
                    throw new InvalidDataException(
                        $"{context} has {track.Times.Count} times and {track.Matrices.Count} matrices.");
                }

                for (var key = 0; key < track.Times.Count; key++)
                {
                    token.ThrowIfCancellationRequested();
                    var time = track.Times[key];
                    if (!float.IsFinite(time))
                    {
                        throw new InvalidDataException(
                            $"{context} has a non-finite time at key {key}.");
                    }

                    // These accessors are project-sidecar data, not core glTF animation sampler
                    // inputs. Preserve equal knots and knots outside the playback interval because
                    // Granny's next-knot evaluator gives both cases defined behavior.
                    if (key > 0 && time < track.Times[key - 1])
                    {
                        throw new InvalidDataException(
                            $"{context} has descending times at keys {key - 1} and {key}.");
                    }

                    var matrix = track.Matrices[key];
                    if (!IsFinite(matrix))
                    {
                        throw new InvalidDataException(
                            $"{context} has a non-finite matrix at key {key}.");
                    }

                    const float affineTolerance = 1e-6f;
                    if (MathF.Abs(matrix.M14) > affineTolerance ||
                        MathF.Abs(matrix.M24) > affineTolerance ||
                        MathF.Abs(matrix.M34) > affineTolerance ||
                        MathF.Abs(matrix.M44 - 1) > affineTolerance)
                    {
                        throw new InvalidDataException(
                            $"{context} has a non-affine matrix at key {key}.");
                    }
                }

                token.ThrowIfCancellationRequested();
            }
        }

    }

    /// <summary>Checks all matrix components before retaining a native animation key.</summary>
    /// <param name="value">The authored local matrix.</param>
    /// <returns>Whether every component is finite.</returns>
    private static bool IsFinite(Matrix4x4 value)
    {
        return float.IsFinite(value.M11) && float.IsFinite(value.M12) &&
               float.IsFinite(value.M13) && float.IsFinite(value.M14) &&
               float.IsFinite(value.M21) && float.IsFinite(value.M22) &&
               float.IsFinite(value.M23) && float.IsFinite(value.M24) &&
               float.IsFinite(value.M31) && float.IsFinite(value.M32) &&
               float.IsFinite(value.M33) && float.IsFinite(value.M34) &&
               float.IsFinite(value.M41) && float.IsFinite(value.M42) &&
               float.IsFinite(value.M43) && float.IsFinite(value.M44);
    }

}
