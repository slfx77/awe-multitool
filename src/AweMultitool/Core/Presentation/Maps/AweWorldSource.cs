using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Worlds;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Adapts a retained installed-game folder to the Shared world viewer.</summary>
internal sealed class AweWorldSource(
    BrowserSnapshot snapshot,
    string root,
    LevelAssemblyOptions levelOptions) : IWorldDocumentSource
{
    private readonly object _catalogGate = new();
    private AweWorldCatalog? _catalog;
    private long _catalogLoad;

    public long CurrentGeneration => snapshot.Generation;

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
        var catalog = await Task.Run(() => AweWorldCatalog.Scan(root, CurrentGeneration, token), token)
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
        var source = Volatile.Read(ref _catalog)?.Resolve(entry);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, snapshot.CancellationToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        await using var lease = snapshot.AcquireLease();
        return source switch
        {
            SceneEntry scene => await Task.Run(() => RenderSceneMap(entry, scene, token), token).ConfigureAwait(false),
            Gen4LevelEntry grid => await Task.Run(() => RenderWalkGrid(entry, grid, token), token).ConfigureAwait(false),
            _ => null
        };
    }

    public async ValueTask<WorldScenePresentation?> LoadSceneAsync(WorldEntry entry,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _catalog)?.Resolve(entry) is not LevelEntry level)
        {
            return null;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, snapshot.CancellationToken);
        var token = linked.Token;
        token.ThrowIfCancellationRequested();
        await using var lease = snapshot.AcquireLease();
        return await Task.Run(() => AweWorldLevel.Prepare(entry, level, snapshot, levelOptions, token), token)
            .ConfigureAwait(false);
    }

    private WorldMapPresentation RenderSceneMap(WorldEntry entry, SceneEntry scene, CancellationToken token)
    {
        var rendered = SceneComposition.Compose(scene, root, new SceneCompositorOptions(), token);
        using var source = rendered.Document;
        var preview = new SceneMapPresentation(source, rendered.Composite, snapshot, CurrentGeneration, entry,
            scene.RelativePath);
        token.ThrowIfCancellationRequested();
        return new WorldMapPresentation(entry, preview.Document)
        {
            Inspection = preview,
            Describe = preview.Describe
        };
    }

    private WorldMapPresentation? RenderWalkGrid(WorldEntry entry, Gen4LevelEntry grid, CancellationToken token)
    {
        using var source = File.OpenRead(grid.Path);
        var document = LevelFile.Parse(source, Path.GetFileName(grid.Path), token);
        if (document.WalkGrid.Length != LevelDocument.WalkGridBytes)
        {
            return null;
        }

        var render = Gen4WalkGridRenderer.Render(document, includeObjectMarkers: true, token);
        var preview = new Gen4MapPresentation(document, render, snapshot, CurrentGeneration, entry, grid.RelativePath);
        token.ThrowIfCancellationRequested();
        return new WorldMapPresentation(entry, preview.Document)
        {
            Inspection = preview,
            Describe = preview.Describe
        };
    }
}
