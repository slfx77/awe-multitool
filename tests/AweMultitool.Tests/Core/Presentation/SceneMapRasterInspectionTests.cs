using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Presentation.Maps;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Maps;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks source-alpha inspection through actual room composition and its shared map adapter.</summary>
public sealed class SceneMapRasterInspectionTests
{
    // Explicit test-only metadata keeps the serializer contract checked when runtime reflection defaults are disabled.
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>Unique masks share one aggregate byte allowance, with cancellation checked before even a cached return.</summary>
    [Fact]
    public void CoverageCacheDeduplicatesAndHonorsAggregateBudget()
    {
        var first = new CanvasImage(4, 4, 32, new byte[64]);
        var second = new CanvasImage(4, 4, 32, new byte[64]);
        var cache = new SceneRasterCoverageCache(4);
        var token = TestContext.Current.CancellationToken;

        var admitted = Assert.IsType<MapRasterCoverage>(cache.Capture(first, token));

        Assert.Equal(4, admitted.StorageBytes);
        Assert.Null(cache.Capture(second, token));
        Assert.Same(admitted, cache.Capture(first, token));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => cache.Capture(first, canceled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => cache.Capture(second, canceled.Token));
    }

    /// <summary>The flattened room is opaque, but source holes and translucent contributors retain their different picking behavior.</summary>
    [Fact]
    public void ActualCompositionUsesOriginalAlphaForHolesBlendingAndOcclusion()
    {
        using var fixture = new SceneMapRasterFixture();
        fixture.WriteTga("back.tga", 3, 2, [255, 255, 255, 255, 255, 255]);
        fixture.WriteTga("front.tga", 3, 2, [0, 128, 255, 255, 0, 128]);
        using var scene = SceneMapRasterFixture.Scene(
            SceneMapRasterFixture.Body(1024, "back.tga", 0, 0, -10),
            SceneMapRasterFixture.Body(2048, "front.tga", 0, 0, 10));
        using var art = fixture.OpenArt();
        var composite = Render(scene, art);
        var map = Present(scene, composite);

        Assert.Equal((3, 2), (composite.Image.Width, composite.Image.Height));
        for (var offset = 3; offset < composite.Image.Rgba.Length; offset += 4)
            Assert.Equal(255, composite.Image.Rgba[offset]);
        var coverage = Assert.IsType<MapRasterCoverage>(composite.Placements[1].Coverage);
        Assert.Equal(RasterPixelCoverage.Transparent, coverage.GetPixel(0, 0));
        Assert.Equal(RasterPixelCoverage.Translucent, coverage.GetPixel(1, 0));
        Assert.Equal(RasterPixelCoverage.Opaque, coverage.GetPixel(2, 0));
        AssertHits(map, 0.5, 0.5, 0);
        AssertHits(map, 1.5, 0.5, 1, 0);
        AssertHits(map, 2.5, 0.5, 1);
        AssertHits(map, 0.5, 1.5, 1);
        AssertHits(map, 1.5, 1.5, 0);
        AssertHits(map, 2.5, 1.5, 1, 0);
        Assert.Equal(0, Assert.Single(map.Query(Context(0.5, 0.5, tolerance: 2),
            TestContext.Current.CancellationToken)).Target.OccurrenceIndex);
    }

    /// <summary>Shared art uses one mask while original body identities survive changed depth order, filtering and later source replacement.</summary>
    [Fact]
    public void DuplicateArtSharesMaskWithoutMergingOccurrencesOrRecompositionIdentity()
    {
        using var fixture = new SceneMapRasterFixture();
        fixture.WriteTga("back.tga", 2, 2, [255, 255, 255, 255]);
        fixture.WriteTga("shared.tga", 2, 2, [128, 128, 128, 128]);
        using var scene = SceneMapRasterFixture.Scene(
            SceneMapRasterFixture.Body(2048, "shared.tga", 0, 0, 20),
            SceneMapRasterFixture.Body(1024, "shared.tga", 0, 0, 10),
            SceneMapRasterFixture.Body(3072, "back.tga", 0, 0, -10));
        using var art = fixture.OpenArt();
        var composite = Render(scene, art);
        var copies = composite.Placements.Where(placement => placement.Body.Art == "shared.tga").ToArray();
        Assert.Equal(2, copies.Length);
        Assert.NotNull(copies[0].Coverage);
        Assert.Same(copies[0].Coverage, copies[1].Coverage);
        var identity = new object();
        var entry = new object();
        var map = new SceneMapPresentation(scene, composite, identity, 7, entry, "room");
        AssertHits(map, 0.5, 0.5, 0, 1, 2);
        var front = new InspectionTarget(map.Domain, 0);

        var filtered = SceneCompositor.Render(scene, art, new SceneCompositorOptions
        {
            IncludedBodyOffsets = new HashSet<int> { 1024, 3072 }
        }, TestContext.Current.CancellationToken);
        var recomposed = new SceneMapPresentation(scene, filtered, identity, 7, entry, "room", map);

        Assert.Same(map.Domain, recomposed.Domain);
        Assert.Equal(3, recomposed.Domain.TargetCount);
        AssertHits(recomposed, 0.5, 0.5, 1, 2);
        Assert.Null(recomposed.Describe(front).Bounds);
        Assert.Contains(recomposed.Describe(front).Properties, item => item.Key == "Visibility" && item.Value == "hidden");
        Assert.Empty(recomposed.Query(new MapInspectionContext(new MapPoint(0.5, 0.5), 0, new HashSet<string>()),
            TestContext.Current.CancellationToken));
        var replacement = new SceneMapPresentation(scene, composite, new object(), 8, entry, "room", recomposed);
        Assert.NotSame(recomposed.Domain, replacement.Domain);
        Assert.Throws<ArgumentException>(() => replacement.Describe(front));
    }

    /// <summary>Clipping an overhang keeps its source-pixel offset rather than stretching the visible portion over the mask.</summary>
    [Fact]
    public void OverhangQueriesKeepOriginalPixelCoordinates()
    {
        using var fixture = new SceneMapRasterFixture();
        fixture.WriteTga("room.tga", 3, 2, [255, 255, 255, 255, 255, 255]);
        fixture.WriteTga("overhang.tga", 4, 1, [255, 0, 128, 255]);
        using var scene = SceneMapRasterFixture.Scene(
            SceneMapRasterFixture.Body(1024, "room.tga", 0, 0, -10),
            SceneMapRasterFixture.Body(2048, "overhang.tga", -2, 0, 10));
        using var art = fixture.OpenArt();
        var composite = Render(scene, art);
        var map = Present(scene, composite);

        Assert.Equal((-2, 4), (composite.Placements[1].X, composite.Placements[1].Width));
        Assert.Equal(new MapRectangle(0, 0, 2, 1), map.Describe(new InspectionTarget(map.Domain, 1)).Bounds);
        AssertHits(map, 0.5, 0.5, 1, 0);
        AssertHits(map, 1.5, 0.5, 1);
        AssertHits(map, 2.5, 0.5, 0);
        Assert.Empty(map.Query(Context(-0.1, 0.5), TestContext.Current.CancellationToken));
        Assert.Empty(map.Query(Context(3, 0.5), TestContext.Current.CancellationToken));
        Assert.Empty(map.Query(Context(0.5, 2), TestContext.Current.CancellationToken));
    }

    /// <summary>Coverage owns its immutable classification independently of decoded colors and released source files.</summary>
    [Fact]
    public void InspectionSurvivesArtDisposalWithoutRetainingMutableColorPixels()
    {
        using var fixture = new SceneMapRasterFixture();
        var path = fixture.WriteTga("sprite.tga", 2, 1, [255, 0]);
        using var scene = SceneMapRasterFixture.Scene(SceneMapRasterFixture.Body(1024, "sprite.tga", 0, 0, 0));
        using var art = fixture.OpenArt();
        var composite = Render(scene, art);
        var map = Present(scene, composite);
        var decoded = Assert.IsType<CanvasImage>(art.Resolve("sprite.tga"));

        Array.Clear(decoded.Rgba);
        art.Dispose();
        scene.Dispose();
        File.Delete(path);

        AssertHits(map, 0.5, 0.5, 0);
        Assert.Empty(map.Query(Context(1.5, 0.5), TestContext.Current.CancellationToken));
        Assert.Equal(255, composite.Image.Rgba[3]);
        Assert.Equal(RasterPixelCoverage.Opaque, composite.Placements[0].Coverage!.GetPixel(0, 0));
        Assert.Throws<ObjectDisposedException>(() => art.Resolve("sprite.tga"));
    }

    /// <summary>An explicitly unavailable mask produces visible bounds evidence without hiding exact contributors behind it.</summary>
    [Fact]
    public void UnavailableCoverageIsAnExplicitNonoccludingBoundsFallback()
    {
        using var fixture = new SceneMapRasterFixture();
        fixture.WriteTga("back.tga", 1, 1, [255]);
        fixture.WriteTga("front.tga", 1, 1, [255]);
        using var scene = SceneMapRasterFixture.Scene(
            SceneMapRasterFixture.Body(1024, "back.tga", 0, 0, -10),
            SceneMapRasterFixture.Body(2048, "front.tga", 0, 0, 10));
        using var art = fixture.OpenArt();
        var composite = Render(scene, art);
        const string reason = "Fixture coverage budget exhausted.";
        var fallback = composite with
        {
            Placements = [composite.Placements[0], composite.Placements[1] with
            {
                Coverage = null, CoverageUnavailableReason = reason
            }]
        };
        var map = Present(scene, fallback);

        var hits = map.Query(Context(0.5, 0.5), TestContext.Current.CancellationToken);

        Assert.Equal([1, 0], hits.Select(hit => hit.Target.OccurrenceIndex));
        Assert.Equal(InspectionHitKind.Bounds, hits[0].Kind);
        Assert.Equal(InspectionHitKind.RasterPixel, hits[1].Kind);
        Assert.Contains(map.Describe(hits[0].Target).Properties,
            property => property.Value.Contains(reason, StringComparison.Ordinal));
    }

    /// <summary>Adding coverage does not change existing placement serialization, even when a fallback reason is present.</summary>
    [Fact]
    public void PlacementJsonKeepsLegacyShape()
    {
        using var fixture = new SceneMapRasterFixture();
        fixture.WriteTga("sprite.tga", 1, 1, [128]);
        using var scene = SceneMapRasterFixture.Scene(SceneMapRasterFixture.Body(1024, "sprite.tga", 0, 0, 0));
        using var art = fixture.OpenArt();
        var placement = Assert.Single(Render(scene, art).Placements);
        Assert.NotNull(placement.Coverage);

        var json = JsonSerializer.Serialize(placement, FixtureJson);
        var withoutMask = JsonSerializer.Serialize(placement with
        {
            Coverage = null,
            CoverageUnavailableReason = "Fixture fallback."
        }, FixtureJson);

        Assert.Equal(json, withoutMask);
        using var parsed = JsonDocument.Parse(json);
        Assert.Equal(["Body", "X", "Y", "Width", "Height", "Resolved"],
            parsed.RootElement.EnumerateObject().Select(property => property.Name));
    }

    /// <summary>Cancellation remains observable at both real composition and shared-provider entry points.</summary>
    [Fact]
    public void CanceledCompositionAndInspectionDoNotPublishWork()
    {
        using var fixture = new SceneMapRasterFixture();
        fixture.WriteTga("sprite.tga", 1, 1, [255]);
        using var scene = SceneMapRasterFixture.Scene(SceneMapRasterFixture.Body(1024, "sprite.tga", 0, 0, 0));
        using var art = fixture.OpenArt();
        var map = Present(scene, Render(scene, art));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        var compositionFailure = Assert.ThrowsAny<OperationCanceledException>(() =>
            SceneCompositor.Render(scene, art, new SceneCompositorOptions(), canceled.Token));
        var queryFailure = Assert.ThrowsAny<OperationCanceledException>(() => map.Query(Context(0.5, 0.5), canceled.Token));

        Assert.Equal(canceled.Token, compositionFailure.CancellationToken);
        Assert.Equal(canceled.Token, queryFailure.CancellationToken);
        AssertHits(map, 0.5, 0.5, 0);
    }

    /// <summary>Renders through the exact production overload used for filtered room previews.</summary>
    /// <param name="scene">The original body mapping.</param><param name="art">The owned source-art resolver.</param>
    /// <returns>Actual composited pixels and source-derived coverage.</returns>
    private static SceneComposite Render(SceneDocument scene, SceneArtLibrary art) =>
        SceneCompositor.Render(scene, art, new SceneCompositorOptions(), TestContext.Current.CancellationToken);

    /// <summary>Adapts the completed composition into a native map with an independent source identity.</summary>
    /// <param name="scene">The original body records.</param><param name="composite">The completed painter-order image.</param>
    /// <returns>The production shared-map inspection adapter.</returns>
    private static SceneMapPresentation Present(SceneDocument scene, SceneComposite composite) =>
        new(scene, composite, new object(), 1, scene, "room");

    /// <summary>Creates a visible composite-layer query with explicit source-pixel coordinates.</summary>
    /// <param name="x">The map column.</param><param name="y">The map row.</param>
    /// <param name="tolerance">Optional fallback-only padding.</param>
    /// <returns>The source-aware shared query context.</returns>
    private static MapInspectionContext Context(double x, double y, double tolerance = 0) =>
        new(new MapPoint(x, y), tolerance, new HashSet<string> { SceneMapPresentation.CompositeLayerId });

    /// <summary>Checks exact source-pixel evidence and its front-to-back original occurrence order.</summary>
    /// <param name="map">The production map adapter.</param><param name="x">The map column.</param>
    /// <param name="y">The map row.</param><param name="occurrences">The independently expected source identities.</param>
    private static void AssertHits(SceneMapPresentation map, double x, double y, params int[] occurrences)
    {
        var hits = map.Query(Context(x, y), TestContext.Current.CancellationToken);
        Assert.Equal(occurrences, hits.Select(hit => hit.Target.OccurrenceIndex));
        Assert.All(hits, hit => Assert.Equal(InspectionHitKind.RasterPixel, hit.Kind));
    }
}
