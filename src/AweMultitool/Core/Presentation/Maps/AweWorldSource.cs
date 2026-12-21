using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.Core.Worlds;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Adapts a retained installed-game folder to the Shared world viewer.</summary>
internal sealed class AweWorldSource(BrowserSnapshot snapshot, string root) : IWorldDocumentSource
{
    private readonly object _catalogGate = new();
    private AweWorldCatalog? _catalog;
    private long _catalogLoad;
    private AweWorldSettings _settings = new();

    public long CurrentGeneration => snapshot.Generation;
    internal string Root => root;
    internal BrowserSnapshot Snapshot => snapshot;
    internal AweWorldCatalog? Catalog => Volatile.Read(ref _catalog);
    internal T[] EntriesOfType<T>() => Volatile.Read(ref _catalog)?.EntriesOfType<T>() ?? [];

    internal void SetSettings(AweWorldSettings settings) => Volatile.Write(ref _settings, settings);

    internal object? Resolve(WorldEntry entry) => Volatile.Read(ref _catalog)?.Resolve(entry);

    internal async Task<IReadOnlyList<int>> ReadStoryGatesAsync(LevelEntry level, CancellationToken cancellationToken)
    {
        if (level is not { Kind: ContainerKind.Level, Scenario: { } scenario }) return [];
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, snapshot.CancellationToken);
        await using var lease = snapshot.AcquireLease();
        return await Task.Run(() => LevelAssembler.StoryGates(scenario, linked.Token), linked.Token).ConfigureAwait(false);
    }

    public async ValueTask<WorldCatalog> LoadCatalogAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, snapshot.CancellationToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        long request;
        lock (_catalogGate)
        {
            request = ++_catalogLoad;
        }
        await using var lease = snapshot.AcquireLease();
        var catalog = await Task.Run(() => AweWorldCatalog.Scan(root, snapshot, CurrentGeneration, token), token)
            .ConfigureAwait(false);
        lock (_catalogGate)
        {
            token.ThrowIfCancellationRequested();
            if (request != _catalogLoad)
            {
                throw new OperationCanceledException("A newer catalog load replaced this request.");
            }
            Volatile.Write(ref _catalog, catalog);
        }
        return catalog.Catalog;
    }

    public async ValueTask<WorldMapPresentation?> LoadMapAsync(WorldEntry entry,
        CancellationToken cancellationToken = default)
    {
        var catalog = Catalog;
        var source = catalog?.Resolve(entry);
        var settings = Volatile.Read(ref _settings);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, snapshot.CancellationToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        await using var lease = snapshot.AcquireLease();
        return source switch
        {
            SceneEntry scene => await Task.Run(() => RenderSceneMap(entry, scene, settings.Scene,
                catalog?.SupportsEotmProjection == true, token), token).ConfigureAwait(false),
            Gen4LevelEntry grid => await Task.Run(() => RenderWalkGrid(entry, grid, settings.ObjectMarkers, token), token).ConfigureAwait(false),
            _ => null
        };
    }

    public async ValueTask<WorldScenePresentation?> LoadSceneAsync(WorldEntry entry,
        CancellationToken cancellationToken = default)
    {
        if (Resolve(entry) is not LevelEntry level)
        {
            return null;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, snapshot.CancellationToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        await using var lease = snapshot.AcquireLease();
        var settings = Volatile.Read(ref _settings);
        return await Task.Run(() => AweWorldLevel.Prepare(entry, level, snapshot, settings.Level, token), token)
            .ConfigureAwait(false);
    }

    private WorldMapPresentation RenderSceneMap(WorldEntry entry, SceneEntry scene, SceneCompositorOptions options,
        bool supportsEotmProjection, CancellationToken token)
    {
        var rendered = SceneComposition.Compose(scene, root, options, token);
        using var source = rendered.Document;
        IReadOnlyList<MapLayer> overlays = supportsEotmProjection
            ? EotmSceneGridProjection.CreateLayers(source, rendered.Composite, token)
            : [];
        var preview = new SceneMapPresentation(source, rendered.Composite, snapshot, CurrentGeneration, entry,
            scene.RelativePath, overlays: overlays);
        token.ThrowIfCancellationRequested();
        return new WorldMapPresentation(entry, preview.Document)
        {
            Inspection = preview,
            Describe = preview.Describe
        };
    }

    private WorldMapPresentation? RenderWalkGrid(WorldEntry entry, Gen4LevelEntry grid, bool objectMarkers,
        CancellationToken token)
    {
        using var source = File.OpenRead(grid.Path);
        var document = LevelFile.Parse(source, Path.GetFileName(grid.Path), token);
        if (document.WalkGrid.Length != LevelDocument.WalkGridBytes)
        {
            return null;
        }

        var render = Gen4WalkGridRenderer.Render(document, objectMarkers, token);
        var preview = new Gen4MapPresentation(document, render, snapshot, CurrentGeneration, entry, grid.RelativePath);
        token.ThrowIfCancellationRequested();
        return new WorldMapPresentation(entry, preview.Document)
        {
            Inspection = preview,
            Describe = preview.Describe
        };
    }
}

internal sealed record AweWorldSettings
{
    internal LevelAssemblyOptions Level { get; init; } = new();
    internal SceneCompositorOptions Scene { get; init; } = new();
    internal bool ObjectMarkers { get; init; } = true;
}
