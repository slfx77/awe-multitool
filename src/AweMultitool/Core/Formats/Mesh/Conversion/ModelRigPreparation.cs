// SPDX-License-Identifier: 0BSD
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Prepares reusable nodes, complete skin bindings and exact animation channels without allocating a legacy document.</summary>
/// <remarks>The caller selects native or existing export channel policy explicitly. Native preparation retains
/// authored local matrices and complete positive influences; browser bind and four-slot projections remain separate.</remarks>
internal static class ModelRigPreparation
{
    private const long MaximumInfluenceBytes = 512L * 1024 * 1024;

    /// <summary>Copies the complete ordered joint palette and authored inverse binds without a compatibility projection.</summary>
    /// <param name="source">Prepared skin values, including optional source names distinct from presentation node names.</param>
    /// <param name="cancellationToken">Cancellation checked before and after owned palette construction.</param>
    /// <returns>An independently owned skin retaining exact joint-node and bind identities.</returns>
    internal static SceneSkin Skin(ModelSkin source, CancellationToken cancellationToken) => Skin(source, true, cancellationToken);

    /// <summary>Copies source skin values with an explicit metadata policy for historical export compatibility.</summary>
    /// <param name="source">Prepared complete palette, inverse binds and optional exact authored names.</param>
    /// <param name="includeJointNames">Whether to carry source names into this representation.</param>
    /// <param name="cancellationToken">Cancellation before and after owned palette construction.</param>
    /// <returns>An independently owned skin retaining exact joint-node and bind identities.</returns>
    internal static SceneSkin Skin(ModelSkin source, bool includeJointNames, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var result = new SceneSkin(source.Name, source.JointNodeIndices, source.InverseBindMatrices,
            source.SkeletonRootNodeIndex, includeJointNames ? JointNames(source.JointNames, cancellationToken) : null);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Retains optional authored palette names separately from generated scene-node labels.</summary>
    /// <param name="names">Source names in exact skin-palette order, or null when unavailable.</param>
    /// <param name="cancellationToken">Cancellation checked at each source name.</param>
    /// <returns>Owned object-shaped source metadata, or null without authored names.</returns>
    private static string? JointNames(IReadOnlyList<string>? names, CancellationToken cancellationToken)
    {
        if (names is null) return null;
        var array = new JsonArray();
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            array.Add(JsonValue.Create(name));
        }
        return new JsonObject { ["aweJointNames"] = array }.ToJsonString();
    }

    /// <summary>Retains hierarchy, skin identity, transforms and explicitly requested camera-dependent presentation.</summary>
    /// <param name="node">The game builder's indexed node.</param>
    /// <param name="includePresentation">Whether native sky and billboard metadata is retained.</param>
    /// <param name="legacyRigidExport">Whether retained rigid export uses its spherical fallback for unknown
    /// billboard modes and preserves invalid flipbooks as raw metadata instead of native playback state.</param>
    /// <returns>An independently owned shared node with the same children and instance binding.</returns>
    internal static SceneNode Node(ModelNode node, bool includePresentation, bool legacyRigidExport = false)
    {
        var presentation = includePresentation ? Presentation(node, legacyRigidExport) : null;
        var extras = legacyRigidExport ? LegacyPresentationExtras(node) : null;
        return node.LocalTrs is { } trs
            ? new SceneNode(node.Name, new SceneTrs(trs.Translation, trs.Rotation, trs.Scale),
                node.ChildNodeIndices, node.MeshIndex, extrasJson: extras, skinIndex: node.SkinIndex, presentation: presentation)
            : new SceneNode(node.Name, node.Transform, node.ChildNodeIndices, node.MeshIndex, skinIndex: node.SkinIndex,
                extrasJson: extras, presentation: presentation);
    }

    /// <summary>Maps only the game's known camera-facing conventions; sky inheritance remains a shared graph responsibility.</summary>
    /// <param name="node">The source node, whose transform and label are retained separately.</param>
    /// <param name="legacyRigidExport">Whether unknown modes use retained rigid-export fallback and invalid
    /// flipbooks remain raw metadata. False retains strict native interpretation.</param>
    /// <returns>Immutable typed presentation, or null for an ordinary node.</returns>
    private static SceneNodePresentation? Presentation(ModelNode node, bool legacyRigidExport)
    {
        if (!node.Sky && node.Billboard is null && node.Flipbook is null) return null;
        var mode = node.Billboard switch
        {
            null => SceneBillboardMode.None,
            ModelBillboard.Axial => SceneBillboardMode.AxialY,
            ModelBillboard.Spherical => SceneBillboardMode.CameraPlane,
            _ when legacyRigidExport => SceneBillboardMode.CameraPlane,
            _ => throw new InvalidDataException("Unknown source billboard mode.")
        };
        var flipbook = node.Flipbook is { } frame && (!legacyRigidExport || IsValidFlipbook(frame))
            ? new SceneFlipbookFrame(frame.Group.ToString(CultureInfo.InvariantCulture), frame.Frame, frame.Count, frame.PeriodMs / 1000d)
            : null;
        return new SceneNodePresentation(node.Sky, mode, flipbook);
    }

    /// <summary>Checks individual frame values without imposing native whole-group or playback-clock admission.</summary>
    /// <param name="frame">Original prepared frame fields.</param>
    /// <returns>Whether the immutable frame contract can retain the source values.</returns>
    private static bool IsValidFlipbook(ModelFlipbook frame) => frame.Count > 0 &&
        frame.Frame >= 0 && frame.Frame < frame.Count && float.IsFinite(frame.PeriodMs) && frame.PeriodMs > 0;

    /// <summary>Discloses rigid-export fallbacks while retaining exact malformed source timing bits.</summary>
    /// <param name="node">Unmodified source values corresponding to this output node.</param>
    /// <returns>Object-shaped compatibility provenance, or null when no fallback was needed.</returns>
    private static string? LegacyPresentationExtras(ModelNode node)
    {
        var projection = new JsonObject { ["version"] = 1 };
        if (node.Billboard is { } mode && mode is not (ModelBillboard.Axial or ModelBillboard.Spherical))
            projection["billboard"] = new JsonObject { ["sourceMode"] = (int)mode, ["fallback"] = "spherical" };
        if (node.Flipbook is { } frame && !IsValidFlipbook(frame))
            projection["flipbook"] = new JsonObject
            {
                ["policy"] = "raw-browser-tag-only",
                ["group"] = frame.Group,
                ["frame"] = frame.Frame,
                ["count"] = frame.Count,
                ["periodMs"] = new JsonObject
                {
                    ["float32Bits"] = BitConverter.SingleToUInt32Bits(frame.PeriodMs).ToString("X8", CultureInfo.InvariantCulture)
                }
            };
        return projection.Count == 1 ? null : new JsonObject { ["aweRigidPresentationProjection"] = projection }.ToJsonString();
    }

    /// <summary>Copies every positive influence, merging repeated palette entries instead of pruning them.</summary>
    /// <param name="source">The complete or legacy binding list, or null for an explicitly rigid primitive.</param>
    /// <param name="vertexCount">The exact primitive vertex domain.</param>
    /// <param name="cancellationToken">Cancellation checked while visiting vertices and influences.</param>
    /// <returns>Owned vertex-major bindings padded with zero-weight slot zero, or null for rigid primitives.</returns>
    /// <exception cref="InvalidDataException">Binding indices, weights or vertex counts are malformed.</exception>
    /// <exception cref="NotSupportedException">Rows, transient merging or padded immutable buffers exceed the 512 MiB working allowance.</exception>
    internal static SceneSkinInfluences? SkinInfluences(IReadOnlyList<ModelVertexSkin>? source, int vertexCount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source is null) return null;
        if (source.Count != vertexCount) throw new InvalidDataException("A skin binding must match every source vertex.");
        long retainedBytes = 64L * source.Count;
        CheckInfluenceBudget(retainedBytes);
        var rows = new List<ModelVertexInfluence>[source.Count];
        var stride = 1;
        for (var vertex = 0; vertex < source.Count; vertex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var binding = source[vertex];
            var count = binding.AllInfluences?.Count ?? 4;
            // Reserve the current dictionary and its row copy before growing either collection.
            CheckInfluenceBudget(checked(retainedBytes + 80L * count));
            var merged = new Dictionary<int, double>();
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
            retainedBytes = checked(retainedBytes + 16L * row.Count);
            stride = Math.Max(stride, row.Count);
            // Integer/weight arrays and the immutable contract's copies coexist with retained rows.
            CheckInfluenceBudget(checked(retainedBytes + 16L * source.Count * stride));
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

    /// <summary>Copies skeletal clips in source order with explicit native or retained-export timing policy.</summary>
    /// <param name="sources">Ordered prepared skeletal clips, independent of an application document.</param>
    /// <param name="prepareForExport">Whether standard channels use the legacy sorted, last-coincident-value export policy.</param>
    /// <param name="cancellationToken">Cancellation checked during channel and key traversal.</param>
    /// <param name="retainedExportNodes">Optional original node identities present in the legacy export tree.
    /// When supplied, standard tracks outside this set are ignored before reading keys, empty clips are omitted,
    /// and standard-only durations come from emitted keys. Null preserves strict source behavior.</param>
    /// <returns>Independent clips preserving duplicate display names and exact target node indices.</returns>
    internal static List<SceneAnimation> SkeletalAnimations(IReadOnlyList<ModelSkeletalAnimation> sources, bool prepareForExport,
        CancellationToken cancellationToken, IReadOnlySet<int>? retainedExportNodes = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        cancellationToken.ThrowIfCancellationRequested();
        var animations = new List<SceneAnimation>(sources.Count);
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var transforms = prepareForExport
                ? AweExportTransformTracks.Create(source, cancellationToken, retainedExportNodes)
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
            {
                if (retainedExportNodes is not null) continue;
                throw new InvalidDataException("An authored skeletal clip contains no supported channels.");
            }
            animations.Add(new SceneAnimation(source.Name, [], transformTracks: transforms,
                matrixTracks: matrices, durationSeconds: retainedExportNodes is not null && matrices.Count == 0 &&
                    !transforms.Any(static track => track.GrannyCurve is not null)
                    ? null : source.Duration, transformBases: source.TransformBases));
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
            if (track.TranslationCurve is { } translationCurve)
                transforms.Add(new SceneTransformTrack(track.NodeIndex, SceneTransformProperty.Translation,
                    [], [], SceneInterpolation.Granny, grannyCurve: translationCurve));
            else if (track.Translations is { } translations)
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

    /// <summary>Rejects padded influence storage and construction work exceeding the separate 512 MiB allowance.</summary>
    /// <param name="bytes">Conservative live row, dictionary and copied numeric-buffer bytes.</param>
    /// <exception cref="NotSupportedException">Prepared complete bindings would exceed their working-memory limit.</exception>
    private static void CheckInfluenceBudget(long bytes)
    {
        if (bytes > MaximumInfluenceBytes)
            throw new NotSupportedException("Complete skin influence preparation exceeds its 512 MiB working-memory budget.");
    }
}
