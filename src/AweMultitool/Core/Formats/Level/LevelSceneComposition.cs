// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Collects the existing level placer's owned templates for one bounded Shared composition.</summary>
/// <remarks>This holds no source, decoder or playback owner. Game resolution and placement remain in LevelAssembler.
/// Direct sprite recipes stay together so each pickup's complete flipbook group keeps its authored clock.</remarks>
internal sealed class LevelSceneComposition
{
    private readonly string _containerPath;
    private readonly string? _entityPath;
    private readonly CancellationToken _cancellationToken;
    private readonly List<ModelScenePlacement> _placements = [];
    private readonly LevelSpriteSceneBuilder _sprites;
    private SceneSourceBasis? _basis;

    /// <summary>Retains exact source identities and a preparation lifetime without opening any input.</summary>
    /// <param name="containerPath">The absolute primary container path.</param>
    /// <param name="entityPath">The explicitly resolved entity scenario path, or null for geometry alone.</param>
    /// <param name="cancellationToken">Cancels placement admission and final composition.</param>
    internal LevelSceneComposition(string containerPath, string? entityPath, CancellationToken cancellationToken)
    {
        _containerPath = containerPath;
        _entityPath = entityPath;
        _cancellationToken = cancellationToken;
        _sprites = new LevelSpriteSceneBuilder(Path.GetFileNameWithoutExtension(containerPath) + " sprites",
            containerPath, cancellationToken);
    }

    /// <summary>Retains one complete template occurrence without rewriting its nodes, skins, materials or animation channels.</summary>
    /// <param name="identity">The unique ordinal-based placement identity, never just an entity label.</param>
    /// <param name="model">The immutable template reused by every equal resolved placement recipe.</param>
    /// <param name="transform">The existing game placement transform in normalized level coordinates.</param>
    /// <param name="presentation">Optional placement-root presentation, currently the camera-centered sky flag.</param>
    /// <exception cref="NotSupportedException">The level exceeds Shared's bounded placement count.</exception>
    internal void Add(string identity, ModelDocument model, Matrix4x4 transform, SceneNodePresentation? presentation = null)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_placements.Count == ModelSceneComposer.MaximumPlacements)
            throw new NotSupportedException("The level exceeds the Shared composition placement limit.");
        if (_placements.Count == 0) _basis = model.SourceBasis;
        _placements.Add(new ModelScenePlacement(identity, model, transform, presentation: presentation));
    }

    /// <summary>Publishes owned composition and independently looping clip selections after all source reads have completed.</summary>
    /// <param name="assembled">The existing placer's counters and warnings; its legacy result carrier is not scene input.</param>
    /// <returns>A direct native preparation plus exact composition mappings and one immutable simultaneous timeline.</returns>
    /// <remarks>The result does not start playback. A consumer must honor its timeline instead of selecting only clip zero.
    /// The temporary legacy assembly result never leaves this method or substitutes for the composed document.</remarks>
    internal LevelPreviewResult Complete(LevelAssemblyResult assembled)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_sprites.Complete() is { } sprites)
            Add("sprites", sprites, Matrix4x4.Identity);
        var identity = _entityPath is null ? _containerPath : _containerPath + "|scenario:" + _entityPath;
        var composition = ModelSceneComposer.Compose(Path.GetFileNameWithoutExtension(_containerPath), _placements,
            SceneUnits.Unknown, _basis, identity, _cancellationToken);
        var document = composition.Document;
        if (document.Animations.Count > SceneAnimationTimeline.MaximumClips)
            throw new NotSupportedException("The level exceeds the simultaneous animation timeline clip limit.");
        var timeline = CaptureAnimationPolicy.CreateTimeline(document, _cancellationToken);
        var preparation = ModelPreviewPreparation.FromScene(document, 1, _cancellationToken);
        _cancellationToken.ThrowIfCancellationRequested();
        return new LevelPreviewResult(preparation, assembled.EntityCount, assembled.SpriteCount, assembled.MeshCount,
            document.Images.Count, assembled.Warnings, composition, timeline, assembled.Scenario, assembled.SkyContainer);
    }

    /// <summary>Registers one already resolved sprite recipe in the complete direct sprite domain.</summary>
    internal int AddSpriteQuad(string label, ModelTexture texture, Vector4 tint, ModelAlphaMode alphaMode) =>
        _sprites.AddQuad(label, texture, tint, alphaMode);

    /// <summary>Retains an existing entity placement and optional flipbook member without legacy node allocation.</summary>
    internal void AddSpriteNode(string label, int meshIndex, Matrix4x4 transform, ModelFlipbook? frame = null) =>
        _sprites.AddNode(label, meshIndex, transform, frame);

    /// <summary>Snapshots a still-legacy reader's complete template without flattening its graph or merging separate clips.</summary>
    /// <param name="source">The owned template after existing class-material and companion-texture resolution.</param>
    /// <param name="cancellationToken">Cancels the existing lossless native adaptation.</param>
    /// <returns>The complete immutable source graph with original local skin and animation domains.</returns>
    /// <exception cref="NotSupportedException">The source cannot be represented faithfully by the temporary native adapter.</exception>
    internal static ModelDocument AdaptTemplate(LegacyModelDocument source, CancellationToken cancellationToken)
    {
        if (!ModelNeutralSceneAdapter.TryAdaptForNative(source, 0, out var result, out var reason, cancellationToken))
            throw new NotSupportedException(reason ?? "The level template has no supported native appearance.");
        return result;
    }

    /// <summary>Measures the source's actual rest skin deformation for the unchanged upward-only ground correction.</summary>
    /// <param name="model">The complete normalized template before its entity placement transform.</param>
    /// <param name="cancellationToken">Cancels pose preparation and vertex traversal.</param>
    /// <returns>The lower of zero and the minimum selected world-space vertex Y, matching the existing grounding policy.</returns>
    internal static float MeasureRestBottom(ModelDocument model, CancellationToken cancellationToken)
    {
        var evaluator = new ScenePoseEvaluator(model, cancellationToken);
        var pose = evaluator.CreateWorkspace(model.DefaultSceneIndex, 128L * 1024 * 1024, cancellationToken);
        evaluator.EvaluateRest(pose, cancellationToken);
        var bottom = 0f;
        for (var instance = 0; instance < pose.Instances.Count; instance++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var vertices = pose.GetWorldPositions(instance).Span;
            for (var index = 0; index < vertices.Length; index++)
            {
                if ((index & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                bottom = MathF.Min(bottom, vertices[index].Y);
            }
        }
        return bottom;
    }

}
