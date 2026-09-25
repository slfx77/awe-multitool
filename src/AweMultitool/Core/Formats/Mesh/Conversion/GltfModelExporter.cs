using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Memory;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;
using AlphaMode = SharpGLTF.Materials.AlphaMode;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

using GltfVertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using GltfMesh = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using SkinnedGltfVertex = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexJoints4>;
using SkinnedGltfMesh = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexJoints4>;

/// <summary>
///     Builds a glTF 2.0 binary (GLB) from a <see cref="LegacyModelDocument" />.
/// </summary>
public static class GltfModelExporter
{
    private const string MatrixAnimationExtrasName = "aweMatrixAnimations";
    private const string MatrixTargetMarker = "__aweMatrixSourceNode";

    private static readonly MaterialBuilder DefaultMaterial =
        new MaterialBuilder("default").WithUnlitShader().WithDoubleSide(true);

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

    /// <summary>Uses the shared graph writer for admitted source semantics and retains specialized compatibility output.</summary>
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
        var bakeAdditiveAlpha = intent != GltfExportIntent.Viewer;
        if (TryAdaptForSharedExport(document, intent, retainBrowserProjection, out var neutral,
            out var legacyProjection, out var presentationSource, cancellationToken))
        {
            var triangles = SceneValidation.CountSceneTriangles(neutral, cancellationToken);
            if (triangles == 0) return (null, 0);
            if (legacyProjection)
                AweExportAnimationClips.ValidateMatrixNames(document, cancellationToken);
            if (bakeAdditiveAlpha && neutral.Materials.Any(static material => material.AlphaMode == SceneAlphaMode.Additive))
                neutral = SceneAdditiveInterchange.Prepare(neutral, cancellationToken);
            var graph = SceneGltfBuilder.Build(neutral, intent, cancellationToken);
            AweGltfPresentationMetadata.Apply(graph.Model, presentationSource, !bakeAdditiveAlpha, cancellationToken);
            if (retainBrowserProjection || intent != GltfExportIntent.Viewer || !HasCollidingClipNames(document))
                AweGltfMatrixMetadata.Apply(graph.Model, cancellationToken);
            GltfNormalSmoother.SmoothNormals(graph.Model, cancellationToken);
            return (graph.Model, triangles);
        }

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

        var bakedAlpha = bakeAdditiveAlpha ? new Dictionary<int, byte[]>() : null;
        var scene = new SceneBuilder();
        var materials = document.Materials
            .Select(m => BuildMaterial(m, document.Textures, bakedAlpha))
            .ToArray();

        // A skinned document cannot be flattened — its skeleton has to survive as a node tree — so it
        // takes an entirely separate path. Everything below is the rigid, flattening path unchanged.
        if (document.Skins.Count > 0)
        {
            var skinned = BuildSkinnedModel(document, scene, materials);
            PreserveSourceExtras(skinned.Model, document, cancellationToken);
            return skinned;
        }

        var totalTriangles = 0;

        var roots = document.Scenes.Count > 0
            ? document.Scenes.SelectMany(static s => s.RootNodeIndices).ToArray()
            : [.. Enumerable.Range(0, document.Nodes.Count)];

        var visited = new HashSet<int>();
        var meshCache = new Dictionary<int, GltfMesh?>();
        foreach (var rootIndex in roots)
        {
            totalTriangles += AddNodeRecursive(
                scene, document, materials, rootIndex, Matrix4x4.Identity, visited, meshCache);
        }

        if (totalTriangles == 0)
        {
            return (null, 0);
        }

        var model = scene.ToGltf2();
        AddMorphAnimation(model, document);
        PreserveSourceExtras(model, document, cancellationToken);
        GltfNormalSmoother.SmoothNormals(model, cancellationToken);
        return (model, totalTriangles);
    }

    /// <summary>Retains explicit source and compatibility provenance when an unadapted model uses the existing writer.</summary>
    /// <param name="model">The generated graph, or null when the source has no exportable geometry.</param>
    /// <param name="document">The model carrying optional object-shaped source metadata.</param>
    /// <param name="cancellationToken">Cancellation checked before parsing and for each copied property.</param>
    /// <exception cref="InvalidDataException">Metadata is not object-shaped or collides with generated metadata.</exception>
    private static void PreserveSourceExtras(ModelRoot? model, LegacyModelDocument document, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (model is null || document.ExtrasJson is not { } json) return;
        var source = JsonNode.Parse(json) as JsonObject
            ?? throw new InvalidDataException("Model source metadata must be an object.");
        if (model.Extras is not null && model.Extras is not JsonObject)
            throw new InvalidDataException("Generated model metadata must be an object.");
        var extras = model.Extras as JsonObject ?? new JsonObject();
        foreach (var property in source)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (extras.ContainsKey(property.Key))
                throw new InvalidDataException($"Source metadata collides with generated '{property.Key}' metadata.");
            extras.Add(property.Key, property.Value?.DeepClone());
        }
        model.Extras = extras;
    }

    /// <summary>Admits ASE, OMT and Granny output while retaining compatibility paths for unadapted geometry and animation semantics.</summary>
    /// <param name="document">The existing game model and its explicit producer.</param>
    /// <param name="intent">Whether the output serves the retained viewer or ordinary interchange consumers.</param>
    /// <param name="retainBrowserProjection">Whether complete bindings use the retained browser's explicit four-slot projection.</param>
    /// <param name="scene">The immutable shared scene, or null when compatibility output remains required.</param>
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
        if (document.SourceKind is not (ModelSourceKind.Ase or ModelSourceKind.Omt or ModelSourceKind.Granny1 or ModelSourceKind.Granny2))
            return false;
        // Matrix disk output requires the explicitly selected sidecar policy; ordinary interchange stays strict.
        if (intent == GltfExportIntent.Interchange &&
            document.SkeletalAnimations.Any(static clip => clip.MatrixTracks.Count > 0)) return false;
        if (document.Skins.Count == 0 && document.SkeletalAnimations.Count > 0) return false;
        foreach (var clip in document.SkeletalAnimations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (clip.MatrixTracks.Count > 0 && string.IsNullOrWhiteSpace(clip.Name)) return false;
            foreach (var nodeIndex in clip.MatrixTracks.Select(static track => track.NodeIndex))
            {
                cancellationToken.ThrowIfCancellationRequested();
                // AWE requires its raw-matrix child representation even though Shared can animate authored TRS nodes.
                if ((uint)nodeIndex >= (uint)document.Nodes.Count || document.Nodes[nodeIndex].LocalTrs is not null)
                    return false;
            }
            foreach (var track in clip.Tracks)
            {
                foreach (var time in track.Times)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // The export adapter orders valid keys; malformed times retain their existing failure path.
                    if (!float.IsFinite(time) || time < 0) return false;
                }
            }
        }
        var complete = AweExportAttributeDefaults.Prepare(document, cancellationToken);
        var repairedAttributes = !ReferenceEquals(complete, document);
        document = complete;
        var legacyOutput = retainBrowserProjection || intent != GltfExportIntent.Viewer;
        var extendedSkin = legacyOutput && HasExtendedSkinInfluences(document, cancellationToken);
        legacyProjection = retainBrowserProjection && extendedSkin ||
            repairedAttributes && legacyOutput && (retainBrowserProjection || !extendedSkin);
        if (legacyProjection && document.Skins.Count > 0)
            document = AweExportSkinProjection.Prepare(document, cancellationToken, force: true,
                browserOutput: retainBrowserProjection);
        var morphClockSource = document;
        // Native files retain original local matrices. Historical rigid output can instead use
        // exact composed world placements when every emitted transform fits ordinary glTF.
        if (legacyOutput && HasNonportableRestTransforms(document, cancellationToken))
        {
            var recovered = AweExportGeometry.Prepare(document, cancellationToken);
            if (!AweRigidExportProjection.TryPrepare(recovered, out var projected, cancellationToken)) return false;
            document = projected;
        }
        presentationSource = document;
        return ModelNeutralSceneAdapter.TryAdaptForExport(document,
            !retainBrowserProjection && intent == GltfExportIntent.Viewer, out scene, out _, cancellationToken,
            retainLegacyClipOrder: legacyProjection || (legacyOutput && document.NativePreviewLimitations.Count > 0),
            discloseNativeLimitations: true, morphClockSource: morphClockSource);
    }

    /// <summary>
    ///     The skinned path: the node hierarchy is reproduced as a glTF node tree so the skeleton
    ///     survives, meshes bind to their skin's joints, and each bone track becomes a node animation.
    /// </summary>
    private static (ModelRoot? Model, int Triangles) BuildSkinnedModel(
        LegacyModelDocument document, SceneBuilder scene, IReadOnlyList<MaterialBuilder> materials)
    {
        var builders = new NodeBuilder?[document.Nodes.Count];
        var effectiveSky = new bool[document.Nodes.Count];
        var visited = new HashSet<int>();
        foreach (var root in SkinnedRoots(document))
        {
            BuildNodeTree(
                document, root, null, builders, effectiveSky, visited, false);
        }

        var totalTriangles = 0;
        var meshCache = new Dictionary<int, GltfMesh?>();
        var skinnedMeshCache = new Dictionary<(int MeshIndex, int JointCount), (SkinnedGltfMesh Mesh, int Triangles)>();

        for (var i = 0; i < document.Nodes.Count; i++)
        {
            var node = document.Nodes[i];
            if (builders[i] is not { } nb ||
                node.MeshIndex is not { } meshIndex ||
                (uint)meshIndex >= (uint)document.Meshes.Count)
            {
                continue;
            }

            if (node.SkinIndex is { } skinIndex && (uint)skinIndex < (uint)document.Skins.Count)
            {
                totalTriangles += AddSkinnedMesh(
                    document, scene, materials, meshIndex, document.Skins[skinIndex], builders,
                    skinnedMeshCache, node, effectiveSky[i]);
            }
            else
            {
                // A rigid mesh inside a skinned document rides its own node, not a joint.
                var (mesh, triangles) = GetOrBuildMesh(document, materials, meshIndex, meshCache);
                if (mesh is not null)
                {
                    scene.AddRigidMesh(mesh, nb);
                    totalTriangles += triangles;
                }
            }
        }

        if (totalTriangles == 0)
        {
            return (null, 0);
        }

        var matrixTargets = ValidateMatrixAnimations(document, builders);
        MarkMatrixTargets(builders, matrixTargets);
        WireSkeletalAnimations(document, builders);

        var model = scene.ToGltf2();
        AddMorphAnimation(model, document);
        if (matrixTargets.Count > 0)
        {
            var targetNodes = ExtractMatrixTargets(model, matrixTargets.Count);
            AddMatrixAnimations(model, document, targetNodes);
        }

        GltfNormalSmoother.SmoothNormals(model);
        return (model, totalTriangles);
    }

    /// <summary>The topological roots: scene roots when given, otherwise nodes no node parents.</summary>
    private static IEnumerable<int> SkinnedRoots(LegacyModelDocument document)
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
                children.Add(child);
            }
        }

        return Enumerable.Range(0, document.Nodes.Count).Where(index => !children.Contains(index));
    }

    /// <summary>Reproduces one node and its descendants as a <see cref="NodeBuilder" /> subtree.</summary>
    private static void BuildNodeTree(
        LegacyModelDocument document, int index, NodeBuilder? parent, NodeBuilder?[] builders,
        bool[] effectiveSky, HashSet<int> visited, bool inheritedSky)
    {
        if ((uint)index >= (uint)document.Nodes.Count || !visited.Add(index))
        {
            return;
        }

        var node = document.Nodes[index];
        var nb = parent is null ? new NodeBuilder(node.Name) : parent.CreateNode(node.Name);
        var sky = inheritedSky || node.Sky;
        effectiveSky[index] = sky;
        if (node.LocalTrs is { } trs)
        {
            nb.WithLocalScale(trs.Scale).WithLocalRotation(trs.Rotation).WithLocalTranslation(trs.Translation);
        }
        else
        {
            nb.LocalMatrix = node.Transform;
        }

        if (BuildExtras(node, sky) is { } extras)
        {
            nb.Extras = extras;
        }

        builders[index] = nb;
        foreach (var child in node.ChildNodeIndices)
        {
            BuildNodeTree(document, child, nb, builders, effectiveSky, visited, sky);
        }
    }

    /// <summary>Builds a skinned mesh and binds it to its skin's joints, with the IR's bind matrices.</summary>
    private static int AddSkinnedMesh(
        LegacyModelDocument document, SceneBuilder scene, IReadOnlyList<MaterialBuilder> materials,
        int meshIndex, ModelSkin skin, NodeBuilder?[] builders,
        Dictionary<(int MeshIndex, int JointCount), (SkinnedGltfMesh Mesh, int Triangles)> meshCache,
        ModelNode node, bool sky)
    {
        var bindings = new (NodeBuilder Joint, Matrix4x4 InverseBindMatrix)[skin.JointNodeIndices.Length];
        for (var j = 0; j < bindings.Length; j++)
        {
            var nodeIndex = skin.JointNodeIndices[j];
            if ((uint)nodeIndex >= (uint)builders.Length || builders[nodeIndex] is not { } joint)
            {
                return 0; // a skin whose joints were never built cannot be posed
            }

            bindings[j] = (joint, skin.InverseBindMatrices[j]);
        }

        var cacheKey = (meshIndex, bindings.Length);
        if (!meshCache.TryGetValue(cacheKey, out var cached))
        {
            var modelMesh = document.Meshes[meshIndex];
            var mesh = new SkinnedGltfMesh(modelMesh.Name);
            var triangles = 0;
            foreach (var primitive in modelMesh.Primitives)
            {
                var builder = mesh.UsePrimitive(ResolveMaterial(primitive, materials));
                triangles += AddSkinnedTriangles(builder, primitive, bindings.Length);
            }

            cached = (mesh, triangles);
            meshCache.Add(cacheKey, cached);
        }

        if (cached.Triangles == 0)
        {
            return 0;
        }

        var instance = scene.AddSkinnedMesh(cached.Mesh, bindings).WithName(node.Name);
        if (BuildExtras(node, sky) is { } extras)
        {
            instance.WithExtras(extras);
        }

        return cached.Triangles;
    }

    private static int AddSkinnedTriangles(
        PrimitiveBuilder<MaterialBuilder, VertexPositionNormal, VertexColor1Texture1, VertexJoints4> builder,
        ModelPrimitive primitive, int jointCount)
    {
        if (primitive.Indices.Length % 3 != 0)
        {
            throw new InvalidDataException(
                $"Mesh primitive '{primitive.Name}' has {primitive.Indices.Length} indices; " +
                "triangle indices must come in complete triples.");
        }

        var triangles = 0;
        for (var i = 0; i + 2 < primitive.Indices.Length; i += 3)
        {
            var ia = primitive.Indices[i];
            var ib = primitive.Indices[i + 1];
            var ic = primitive.Indices[i + 2];

            if ((uint)ia >= (uint)primitive.Vertices.Length ||
                (uint)ib >= (uint)primitive.Vertices.Length ||
                (uint)ic >= (uint)primitive.Vertices.Length)
            {
                continue;
            }

            builder.AddTriangle(
                MakeSkinnedVertex(primitive, ia, jointCount),
                MakeSkinnedVertex(primitive, ib, jointCount),
                MakeSkinnedVertex(primitive, ic, jointCount));
            triangles++;
        }

        return triangles;
    }

    private static SkinnedGltfVertex MakeSkinnedVertex(ModelPrimitive primitive, int index, int jointCount)
    {
        var vertex = primitive.Vertices[index];
        var geometry = new VertexPositionNormal(vertex.Position, vertex.Normal);
        var material = new VertexColor1Texture1(vertex.Color, vertex.TexCoord);
        var skin = primitive.VertexSkin is { } bindings && index < bindings.Count
            ? MakeJoints(bindings[index], jointCount)
            : new VertexJoints4(0);
        return new SkinnedGltfVertex(geometry, material, skin);
    }

    private static VertexJoints4 MakeJoints(ModelVertexSkin binding, int jointCount)
    {
        Span<float> indices = [binding.Joints.X, binding.Joints.Y, binding.Joints.Z, binding.Joints.W];
        Span<float> weights = [binding.Weights.X, binding.Weights.Y, binding.Weights.Z, binding.Weights.W];

        var pairs = new (int, float)[4];
        for (var k = 0; k < 4; k++)
        {
            var joint = (int)indices[k];
            pairs[k] = ((uint)joint < (uint)jointCount ? joint : 0, weights[k]);
        }

        return new VertexJoints4(pairs);
    }

    private static void WireSkeletalAnimations(LegacyModelDocument document, NodeBuilder?[] builders)
    {
        foreach (var clip in document.SkeletalAnimations)
        {
            foreach (var track in clip.Tracks)
            {
                if ((uint)track.NodeIndex >= (uint)builders.Length || builders[track.NodeIndex] is not { } joint)
                {
                    continue;
                }

                var times = track.Times;
                if (track.Translations is { } translations)
                {
                    var curve = joint.UseTranslation(clip.Name);
                    for (var k = 0; k < times.Count && k < translations.Count; k++)
                    {
                        curve.SetPoint(times[k], translations[k]);
                    }
                }

                if (track.Rotations is { } rotations)
                {
                    var curve = joint.UseRotation(clip.Name);
                    for (var k = 0; k < times.Count && k < rotations.Count; k++)
                    {
                        curve.SetPoint(times[k], rotations[k]);
                    }
                }

                if (track.Scales is { } scales)
                {
                    var curve = joint.UseScale(clip.Name);
                    for (var k = 0; k < times.Count && k < scales.Count; k++)
                    {
                        curve.SetPoint(times[k], scales[k]);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Validates the custom matrix-animation surface before any accessor or metadata is emitted.
    /// </summary>
    /// <remarks>
    ///     Matrix tracks deliberately target raw-matrix child nodes, while ordinary glTF translation
    ///     and rotation continue to target their animated parents. Rejecting overlap here prevents a
    ///     viewer from having two different transform representations fight over the same node.
    /// </remarks>
    private static HashSet<int> ValidateMatrixAnimations(
        LegacyModelDocument document, NodeBuilder?[] builders)
    {
        var targets = new HashSet<int>();
        AweExportAnimationClips.ValidateMatrixNames(document, CancellationToken.None);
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
                var context = $"Matrix animation '{clip.Name}' node {track.NodeIndex}";
                if ((uint)track.NodeIndex >= (uint)document.Nodes.Count ||
                    (uint)track.NodeIndex >= (uint)builders.Length ||
                    builders[track.NodeIndex] is null)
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

                targets.Add(track.NodeIndex);
            }
        }

        return targets;
    }

    /// <summary>
    ///     Tags only custom-matrix targets so their source indices survive SceneBuilder conversion.
    ///     The markers are private transport state and are removed from the schema nodes immediately
    ///     after conversion.
    /// </summary>
    private static void MarkMatrixTargets(NodeBuilder?[] builders, IReadOnlySet<int> targets)
    {
        foreach (var index in targets)
        {
            var builder = builders[index]!;
            if (builder.Extras is not null && builder.Extras is not JsonObject)
            {
                throw new InvalidDataException(
                    $"Matrix target node {index} has non-object extras that cannot carry its export marker.");
            }

            var extras = builder.Extras as JsonObject ?? new JsonObject();
            if (extras.ContainsKey(MatrixTargetMarker))
            {
                throw new InvalidDataException(
                    $"Matrix target node {index} already uses the private export marker.");
            }

            extras[MatrixTargetMarker] = index;
            builder.Extras = extras;
        }
    }

    private static Dictionary<int, int> ExtractMatrixTargets(ModelRoot model, int expectedCount)
    {
        var result = new Dictionary<int, int>();
        for (var nodeIndex = 0; nodeIndex < model.LogicalNodes.Count; nodeIndex++)
        {
            var node = model.LogicalNodes[nodeIndex];
            if (node.Extras is not JsonObject extras ||
                !extras.TryGetPropertyValue(MatrixTargetMarker, out var marker) ||
                marker is null)
            {
                continue;
            }

            int sourceIndex;
            try
            {
                sourceIndex = marker.GetValue<int>();
            }
            catch (InvalidOperationException error)
            {
                throw new InvalidDataException(
                    $"Exported node {nodeIndex} has an invalid matrix-target marker.", error);
            }

            if (!result.TryAdd(sourceIndex, nodeIndex))
            {
                throw new InvalidDataException(
                    $"Source matrix target node {sourceIndex} was exported more than once.");
            }

            extras.Remove(MatrixTargetMarker);
            node.Extras = extras.Count == 0 ? null : extras;
        }

        if (result.Count != expectedCount)
        {
            throw new InvalidDataException(
                $"Expected {expectedCount} matrix target nodes after conversion, found {result.Count}.");
        }

        return result;
    }

    /// <summary>
    ///     Carries full local matrices in application extras backed by ordinary binary accessors.
    ///     Standard glTF has no matrix animation target, so these tracks never enter its animation
    ///     channels and generic consumers retain the valid bind pose and parent TR animation.
    /// </summary>
    private static void AddMatrixAnimations(
        ModelRoot model, LegacyModelDocument document, Dictionary<int, int> targetNodes)
    {
        if (model.Extras is not null && model.Extras is not JsonObject)
        {
            throw new InvalidDataException(
                "The glTF root has non-object extras and cannot carry matrix animation metadata.");
        }

        var rootExtras = model.Extras as JsonObject ?? new JsonObject();
        if (rootExtras.ContainsKey(MatrixAnimationExtrasName))
        {
            throw new InvalidDataException(
                $"The glTF root already contains '{MatrixAnimationExtrasName}' extras.");
        }

        var clips = new JsonArray();
        foreach (var clip in document.SkeletalAnimations.Where(static item => item.MatrixTracks.Count > 0))
        {
            var clipObject = new JsonObject
            {
                ["name"] = clip.Name,
                ["duration"] = clip.Duration
            };

            var standardAnimations = model.LogicalAnimations
                .Select((animation, index) => (animation, index))
                .Where(item => string.Equals(item.animation.Name, clip.Name, StringComparison.Ordinal))
                .ToArray();
            if (standardAnimations.Length > 1)
            {
                throw new InvalidDataException(
                    $"Matrix animation '{clip.Name}' matches more than one standard glTF animation.");
            }

            if (standardAnimations.Length == 1)
            {
                clipObject["animation"] = standardAnimations[0].index;
            }

            var tracks = new JsonArray();
            foreach (var track in clip.MatrixTracks)
            {
                var input = CreateFloatAccessor(
                    model,
                    $"{clip.Name}/node-{track.NodeIndex}/matrix-times",
                    track.Times,
                    DimensionType.SCALAR);
                var output = CreateMatrixAccessor(
                    model,
                    $"{clip.Name}/node-{track.NodeIndex}/matrix-values",
                    track.Matrices);

                var trackObject = new JsonObject
                {
                    ["node"] = targetNodes[track.NodeIndex],
                    ["input"] = input,
                    ["output"] = output,
                    ["interpolation"] = track.Interpolation switch
                    {
                        ModelKeyframeInterpolation.StepNext => "STEP_NEXT",
                        ModelKeyframeInterpolation.Linear => "LINEAR",
                        ModelKeyframeInterpolation.QuadraticGranny2 => "GRANNY2_QUADRATIC",
                        _ => throw new UnreachableException()
                    }
                };
                if (track.Interpolation == ModelKeyframeInterpolation.QuadraticGranny2)
                    trackObject["curveDuration"] = track.CurveDurationSeconds;
                tracks.Add(trackObject);
            }

            clipObject["tracks"] = tracks;
            clips.Add(clipObject);
        }

        rootExtras[MatrixAnimationExtrasName] = new JsonObject
        {
            ["version"] = 1,
            ["clips"] = clips
        };
        model.Extras = rootExtras;
    }

    private static int CreateFloatAccessor(
        ModelRoot model, string name, IReadOnlyList<float> values, DimensionType dimensions)
    {
        var bytes = new byte[checked(values.Count * sizeof(float))];
        for (var index = 0; index < values.Count; index++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(
                bytes.AsSpan(index * sizeof(float), sizeof(float)), values[index]);
        }

        var view = model.UseBufferView(
            bytes, 0, bytes.Length, 0, null);
        var accessorIndex = model.LogicalAccessors.Count;
        var accessor = model.CreateAccessor(name);
        accessor.SetData(view, 0, values.Count, new AttributeFormat(dimensions, EncodingType.FLOAT));
        accessor.UpdateBounds();
        return accessorIndex;
    }

    private static int CreateMatrixAccessor(
        ModelRoot model, string name, IReadOnlyList<Matrix4x4> values)
    {
        const int floatsPerMatrix = 16;
        var bytes = new byte[checked(values.Count * floatsPerMatrix * sizeof(float))];
        var offset = 0;
        foreach (var value in values)
        {
            Write(value.M11);
            Write(value.M12);
            Write(value.M13);
            Write(value.M14);
            Write(value.M21);
            Write(value.M22);
            Write(value.M23);
            Write(value.M24);
            Write(value.M31);
            Write(value.M32);
            Write(value.M33);
            Write(value.M34);
            Write(value.M41);
            Write(value.M42);
            Write(value.M43);
            Write(value.M44);
        }

        var view = model.UseBufferView(
            bytes, 0, bytes.Length, 0, null);
        var accessorIndex = model.LogicalAccessors.Count;
        var accessor = model.CreateAccessor(name);
        accessor.SetData(
            view, 0, values.Count, new AttributeFormat(DimensionType.MAT4, EncodingType.FLOAT));
        return accessorIndex;

        void Write(float component)
        {
            BinaryPrimitives.WriteSingleLittleEndian(
                bytes.AsSpan(offset, sizeof(float)), component);
            offset += sizeof(float);
        }
    }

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

    /// <summary>
    ///     Walks the node tree, accumulating world transforms. The IR hierarchy is flattened: each
    ///     mesh-bearing node is added to the scene with its composed world matrix rather than being
    ///     reproduced as a glTF node tree.
    /// </summary>
    private static int AddNodeRecursive(
        SceneBuilder scene, LegacyModelDocument document, IReadOnlyList<MaterialBuilder> materials,
        int nodeIndex, Matrix4x4 parentTransform, HashSet<int> visited,
        Dictionary<int, GltfMesh?> meshCache, bool sky = false)
    {
        if ((uint)nodeIndex >= (uint)document.Nodes.Count || !visited.Add(nodeIndex))
        {
            return 0;
        }

        var node = document.Nodes[nodeIndex];
        var worldTransform = node.Transform * parentTransform;
        var totalTriangles = 0;
        // The tree is flattened at export, so an inherited flag has to ride down to the
        // mesh-bearing nodes that survive.
        sky |= node.Sky;

        if (node.MeshIndex is { } meshIndex && (uint)meshIndex < (uint)document.Meshes.Count)
        {
            var (mesh, triangles) = GetOrBuildMesh(document, materials, meshIndex, meshCache);
            if (mesh is not null)
            {
                // Instances are placed through a NodeBuilder rather than a bare matrix because only
                // the node carries a writable name and extras.
                var instanceNode = new NodeBuilder(node.Name) { LocalMatrix = worldTransform };
                if (BuildExtras(node, sky) is { } extras)
                {
                    instanceNode.Extras = extras;
                }

                scene.AddRigidMesh(mesh, instanceNode);
                totalTriangles += triangles;
            }
        }

        foreach (var childIndex in node.ChildNodeIndices)
        {
            totalTriangles += AddNodeRecursive(
                scene, document, materials, childIndex, worldTransform, visited, meshCache, sky);
        }

        return totalTriangles;
    }

    /// <summary>
    ///     The node's runtime intent as glTF <c>extras</c>, or <see langword="null" /> when it has none.
    /// </summary>
    /// <remarks>
    ///     glTF cannot express "face the camera", "surround the camera" or "cycle these frames", so the
    ///     intent rides along as node extras and arrives in three.js as <c>userData</c>. A flipbook
    ///     frame travels as one compact string, <c>"group:frame:count:periodMs"</c> — the viewer
    ///     reassembles the groups; any other importer sees a stack of quads.
    /// </remarks>
    private static JsonObject? BuildExtras(ModelNode node, bool sky)
    {
        if (node.Billboard is null && !sky && node.Flipbook is null)
        {
            return null;
        }

        var extras = new JsonObject();
        if (node.Billboard is { } kind)
        {
            extras["billboard"] = kind == ModelBillboard.Axial ? "axial" : "spherical";
        }

        if (sky)
        {
            extras["sky"] = true;
        }

        if (node.Flipbook is { } flipbook)
        {
            extras["flipbook"] = string.Create(
                CultureInfo.InvariantCulture,
                $"{flipbook.Group}:{flipbook.Frame}:{flipbook.Count}:{flipbook.PeriodMs}");
        }

        return extras;
    }

    /// <summary>
    ///     Builds each mesh once and reuses the builder for every node that references it.
    /// </summary>
    /// <remarks>
    ///     SharpGLTF keys instancing on the mesh builder instance, so reusing one emits a single glTF
    ///     mesh with several nodes pointing at it. Rebuilding per node would duplicate the geometry —
    ///     which matters as soon as a level places hundreds of copies of the same sprite quad.
    /// </remarks>
    private static (GltfMesh? Mesh, int Triangles) GetOrBuildMesh(
        LegacyModelDocument document, IReadOnlyList<MaterialBuilder> materials,
        int meshIndex, Dictionary<int, GltfMesh?> cache)
    {
        if (cache.TryGetValue(meshIndex, out var cached))
        {
            return (cached, cached is null ? 0 : CountTriangles(document.Meshes[meshIndex]));
        }

        var modelMesh = document.Meshes[meshIndex];
        var mesh = new GltfMesh(modelMesh.Name);
        var totalTriangles = 0;

        foreach (var primitive in modelMesh.Primitives)
        {
            var builder = mesh.UsePrimitive(ResolveMaterial(primitive, materials));
            totalTriangles += AddTriangles(builder, primitive);
            AddMorphTargets(mesh, primitive);
        }

        var result = totalTriangles == 0 ? null : mesh;
        cache[meshIndex] = result;
        return (result, totalTriangles);
    }

    /// <summary>
    ///     Adds a primitive's animation poses as glTF morph targets.
    /// </summary>
    /// <remarks>
    ///     SharpGLTF keys a target's deltas by the rest-pose vertex rather than by index, so every
    ///     duplicated corner sharing a position moves together. That is what the source intends —
    ///     duplicated corners all came from one Max vertex — with the single caveat that two distinct
    ///     vertices sitting at exactly the same rest position would be welded for animation purposes.
    /// </remarks>
    private static void AddMorphTargets(GltfMesh mesh, ModelPrimitive primitive)
    {
        for (var target = 0; target < primitive.MorphTargets.Count; target++)
        {
            var deltas = primitive.MorphTargets[target];
            var builder = mesh.UseMorphTarget(target);


            for (var v = 0; v < primitive.Vertices.Length && v < deltas.Length; v++)
            {
                // Vertex 0 is always written, even when it does not move: a target with no entries
                // at all is dropped on export, which would leave the weight track addressing more
                // targets than the mesh has. A pose identical to the rest pose is legitimate — an
                // animation that returns to where it started has one.
                if (v > 0 && deltas[v].LengthSquared() < 1e-12f)
                {
                    continue;
                }

                var vertex = primitive.Vertices[v];
                builder.SetVertexDelta(
                    new VertexPositionNormal(vertex.Position, vertex.Normal),
                    new VertexGeometryDelta(deltas[v], Vector3.Zero, Vector3.Zero));
            }
        }
    }

    /// <summary>
    ///     Drives the morph weights so the poses play back in order, each held for its own keyframe.
    /// </summary>
    /// <remarks>
    ///     Applied to the finished model rather than through the scene builder, because only here is the
    ///     exported target count knowable — the weight track has to be exactly as wide as the mesh's
    ///     morph targets, and a builder-side count can disagree with what conversion produced.
    /// </remarks>
    private static void AddMorphAnimation(ModelRoot model, LegacyModelDocument document)
    {
        // A level carries no document-wide clip — each merged prop brings its own times — so the
        // track is created whenever anything in the scene has morph targets to drive.
        var name = document.Animation?.Name ?? "idle";
        var shared = document.Animation?.FrameTimes;

        // glTF meshes are emitted in document order, so a node's mesh name identifies the source
        // mesh whose times apply.
        var timesByMeshName = document.Meshes
            .Where(static mesh => mesh.FrameTimes is { Count: > 0 })
            .GroupBy(static mesh => mesh.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().FrameTimes!, StringComparer.Ordinal);

        Animation? track = null;

        foreach (var node in model.LogicalNodes)
        {
            var targets = node.Mesh?.Primitives.Max(static p => p.MorphTargetsCount) ?? 0;
            if (targets == 0)
            {
                continue;
            }

            var times = node.Mesh?.Name is { } meshName &&
                        timesByMeshName.TryGetValue(meshName, out var own)
                ? own
                : shared;

            var keyframes = new Dictionary<float, ArraySegment<float>>();
            for (var pose = 0; pose <= targets; pose++)
            {
                var time = times is not null && pose < times.Count ? times[pose] : pose / 30f;

                // Pose 0 is the base mesh, so its keyframe is every weight at zero.
                var weights = new float[targets];
                if (pose > 0)
                {
                    weights[pose - 1] = 1f;
                }

                keyframes[time] = new ArraySegment<float>(weights);
            }

            track ??= model.CreateAnimation(name);
            track.CreateMorphChannel(node, keyframes, targets, true);
        }
    }

    /// <summary>
    ///     Triangles a mesh contributes on a repeat instancing, counted the same way
    ///     <see cref="AddTriangles" /> does: indices addressing a vertex that does not exist are dropped.
    /// </summary>
    private static int CountTriangles(ModelMesh modelMesh)
    {
        var triangles = 0;
        foreach (var primitive in modelMesh.Primitives)
        {
            for (var i = 0; i + 2 < primitive.Indices.Length; i += 3)
            {
                if (IsInRange(primitive, i) && IsInRange(primitive, i + 1) && IsInRange(primitive, i + 2))
                {
                    triangles++;
                }
            }
        }

        return triangles;

        static bool IsInRange(ModelPrimitive primitive, int i)
        {
            return (uint)primitive.Indices[i] < (uint)primitive.Vertices.Length;
        }
    }

    private static int AddTriangles(
        PrimitiveBuilder<MaterialBuilder, VertexPositionNormal, VertexColor1Texture1, VertexEmpty> builder,
        ModelPrimitive primitive)
    {
        if (primitive.Indices.Length % 3 != 0)
        {
            throw new InvalidDataException(
                $"Mesh primitive '{primitive.Name}' has {primitive.Indices.Length} indices; " +
                "triangle indices must come in complete triples.");
        }

        var triangles = 0;
        for (var i = 0; i + 2 < primitive.Indices.Length; i += 3)
        {
            var ia = primitive.Indices[i];
            var ib = primitive.Indices[i + 1];
            var ic = primitive.Indices[i + 2];

            // Shipped art occasionally contains stale indices, so a single out-of-range value drops
            // its own triangle rather than failing the whole mesh.
            if ((uint)ia >= (uint)primitive.Vertices.Length ||
                (uint)ib >= (uint)primitive.Vertices.Length ||
                (uint)ic >= (uint)primitive.Vertices.Length)
            {
                continue;
            }

            builder.AddTriangle(
                MakeVertex(primitive.Vertices[ia]),
                MakeVertex(primitive.Vertices[ib]),
                MakeVertex(primitive.Vertices[ic]));
            triangles++;
        }

        return triangles;
    }

    private static GltfVertex MakeVertex(ModelVertex vertex)
    {
        return new GltfVertex(
            new VertexPositionNormal(vertex.Position, vertex.Normal),
            new VertexColor1Texture1(vertex.Color, vertex.TexCoord));
    }

    private static MaterialBuilder ResolveMaterial(ModelPrimitive primitive, IReadOnlyList<MaterialBuilder> materials)
    {
        return primitive.MaterialIndex >= 0 && primitive.MaterialIndex < materials.Count
            ? materials[primitive.MaterialIndex]
            : DefaultMaterial;
    }

    private static MaterialBuilder BuildMaterial(
        RenderMaterial material,
        List<ModelTexture> textures,
        Dictionary<int, byte[]>? bakedAlpha)
    {
        var builder = new MaterialBuilder(material.Name)
            .WithBaseColor(material.BaseColor)
            .WithDoubleSide(material.DoubleSided);

        if (material.Unlit)
        {
            builder.WithUnlitShader();
        }
        else
        {
            // glTF defaults metallicFactor to 1.0, which renders these fixed-function surfaces as
            // rough metal — glossy in ways the original engine never was.
            builder.WithMetallicRoughness(0f, 1f);
        }

        // Baking replaces the image, so it has to happen before the channel is set.
        var baking = bakedAlpha is not null && material.AlphaMode == ModelAlphaMode.Add;

        if (material.TextureIndex is { } textureIndex &&
            (uint)textureIndex < (uint)textures.Count &&
            textures[textureIndex].PngBytes is { Length: > 0 } pngBytes)
        {
            if (baking)
            {
                // Cached per texture: one effect's art is shared by every instance of its class.
                if (!bakedAlpha!.TryGetValue(textureIndex, out var baked))
                {
                    baked = ImageWriter.BakeBrightnessIntoAlpha(pngBytes);
                    bakedAlpha[textureIndex] = baked;
                }

                pngBytes = baked;
            }

            builder.WithChannelImage(KnownChannel.BaseColor, new MemoryImage(pngBytes));

            // The sampler is set through a re-fetched channel handle, after the image.
            var wrap = material.RepeatTexture ? TextureWrapMode.REPEAT : TextureWrapMode.CLAMP_TO_EDGE;
            builder.GetChannel(KnownChannel.BaseColor)!.Texture.WithSampler(wrap, wrap);
        }

        switch (material.AlphaMode)
        {
            case ModelAlphaMode.Mask:
                builder.WithAlpha(AlphaMode.MASK, material.AlphaCutoff);
                break;
            case ModelAlphaMode.Blend:
                builder.WithAlpha(AlphaMode.BLEND);
                break;
            case ModelAlphaMode.Add:
                builder.WithAlpha(AlphaMode.BLEND);

                // Two ways to say the same thing, for two audiences. In the file the transparency
                // is baked into the image, so any glTF viewer shows a translucent effect. In
                // memory the image is untouched and the tag tells this tool's viewer to blend
                // additively, which is what the game does.
                if (!baking)
                {
                    builder.Extras = new JsonObject { ["blend"] = "add" };
                }

                break;
        }

        return builder;
    }
}
