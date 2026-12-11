using System.Numerics;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Worlds;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Retains the same assembled scene, animation clocks and source occurrence as the Levels browser.</summary>
internal sealed class AweWorldLevel(LevelEntry source, LevelPreviewResult preview, BrowserSnapshot snapshot,
    LevelAssemblyOptions options)
    : IWorldSceneContentProvider
{
    private const string ModelKey = "level";

    internal LevelEntry Source { get; } = source;
    internal LevelPreviewResult Preview { get; } = preview;
    internal BrowserSnapshot Snapshot { get; } = snapshot;
    internal LevelAssemblyOptions Options { get; } = options;

    internal static WorldScenePresentation? Prepare(WorldEntry entry, LevelEntry level, BrowserSnapshot snapshot,
        LevelAssemblyOptions options, CancellationToken token)
    {
        var result = LevelPreviewBuilder.PrepareComposed(level.Path, level.Scenario,
            level.Kind == ContainerKind.Prop ? level.ShapeId : null, options, level.ShapeOrdinal, token);
        if (result.Preparation.SharedScene is not { } model)
        {
            return null;
        }

        var space = result.Scenario is { } scenario
            ? LevelMapCoordinates.Create(scenario)
            : new MapCoordinateSpace(entry.Id, null, "scene units");
        var workspace = new ScenePresentationWorkspace(model, model.DefaultSceneIndex, token);
        var bounds = workspace.MeasureRestPreviewBounds(ScenePoseEvaluator.DefaultMaxBufferBytes, token);
        if (bounds is null)
        {
            return null;
        }

        var document = new WorldSceneDocument(space, Vector3.UnitY, model.Units ?? SceneUnits.Unknown, bounds)
        {
            Instances = [new WorldSceneInstance(0, ModelKey, Matrix4x4.Identity, bounds)],
            Content = new AweWorldLevel(level, result, snapshot, options)
        };
        token.ThrowIfCancellationRequested();
        return new WorldScenePresentation(entry, document);
    }

    public ValueTask<ModelDocument?> LoadModelAsync(string modelKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(modelKey == ModelKey ? Preview.Preparation.SharedScene : null);
    }

    public ValueTask<DecodedImage?> LoadSpriteAsync(string spriteKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<DecodedImage?>(null);
    }
}
