using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Presentation.Maps;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Maps;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Exercises original room occurrences, filtered placement bounds and source retirement without native UI.</summary>
public sealed class SceneMapPresentationTests
{
    /// <summary>Repeated art names remain distinct and hidden placements do not renumber retained selections.</summary>
    [Fact]
    public void RecompositionPreservesAllBodyOrdinalsAndRanksVisibleBoundsFrontFirst()
    {
        var source = Source(Body(64, "same", 1, 1), Body(128, "same", 1, 1));
        var bodies = SceneBody.InDrawOrder(source);
        var identity = new object();
        var entry = new object();
        var initial = new SceneMapPresentation(source, Composite(Placement(bodies[0]), Placement(bodies[1])), identity, 4, entry, "room");
        var hits = initial.Query(Context(2, 2), TestContext.Current.CancellationToken);
        Assert.Equal([1, 0], hits.Select(hit => hit.Target.OccurrenceIndex));
        Assert.All(hits, hit => Assert.Equal(InspectionHitKind.Bounds, hit.Kind));
        Assert.Equal("same", initial.Describe(hits[0].Target).DisplayName);
        Assert.Contains(initial.Describe(hits[0].Target).Properties, pair => pair.Key == "Record" && pair.Value.Contains("0x80", StringComparison.Ordinal));

        var filtered = new SceneMapPresentation(source, Composite(Placement(bodies[0])), identity, 4, entry, "room", initial);
        Assert.Same(initial.Domain, filtered.Domain);
        Assert.Equal(2, filtered.Domain.TargetCount);
        Assert.Equal(0, Assert.Single(filtered.Query(Context(2, 2), TestContext.Current.CancellationToken)).Target.OccurrenceIndex);
        Assert.Null(filtered.Describe(hits[0].Target).Bounds);
        Assert.Contains(filtered.Describe(hits[0].Target).Properties, pair => pair.Key == "Visibility" && pair.Value == "hidden");
        Assert.False(filtered.Document.Coordinates.TryToWorld(new MapPoint(2, 2), out _));
    }

    /// <summary>Missing art, hidden shared layers, and the clipped part of an overhanging placement do not produce hits.</summary>
    [Fact]
    public void PickingUsesOnlyResolvedClippedBoundsAndRespectsCancellation()
    {
        var source = Source(Body(64, "overhang", -2, 1), Body(128, "missing", 1, 1));
        var bodies = SceneBody.InDrawOrder(source);
        var image = Composite(Placement(bodies[0]), Placement(bodies[1]) with { Resolved = false });
        var map = new SceneMapPresentation(source, image, new object(), 1, source, "room");
        Assert.Empty(map.Query(Context(-0.1, 2), TestContext.Current.CancellationToken));
        var hit = Assert.Single(map.Query(Context(0.5, 2), TestContext.Current.CancellationToken));
        Assert.Equal(new MapRectangle(0, 1, 2, 4), map.Describe(hit.Target).Bounds);
        Assert.Empty(map.Query(new MapInspectionContext(new MapPoint(0.5, 2), 0, new HashSet<string>()), TestContext.Current.CancellationToken));
        Assert.True(image.Image.Rgba.AsSpan().SequenceEqual(map.Document.Layers[0].Rasters[0].Image.Pixels.Span));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => map.Query(Context(0.5, 2), canceled.Token));
    }

    /// <summary>A new source snapshot rejects old selections even with matching paths, offsets and generation values.</summary>
    [Fact]
    public void ReplacementSourceCannotReuseThePreviousInspectionDomain()
    {
        var source = Source(Body(64, "art", 1, 1));
        var entry = new object();
        var composite = Composite(Placement(SceneBody.InDrawOrder(source)[0]));
        var first = new SceneMapPresentation(source, composite, new object(), 1, entry, "room");
        var replacement = new SceneMapPresentation(source, composite, new object(), 1, entry, "room", first);
        Assert.NotSame(first.Domain, replacement.Domain);
        Assert.Throws<ArgumentException>(() => replacement.Describe(new InspectionTarget(first.Domain, 0)));
    }

    /// <summary>Creates an exact room query with its composed display layer visible.</summary>
    private static MapInspectionContext Context(double x, double y) => new(new MapPoint(x, y), 0, new HashSet<string> { SceneMapPresentation.CompositeLayerId });

    /// <summary>Creates the short generation-two body layout consumed by the existing production reader.</summary>
    private static SceneRecord Body(int offset, string name, float x, float y)
    {
        var bytes = new byte[50];
        Encoding.ASCII.GetBytes(name).CopyTo(bytes, 6);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(38), x);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(42), y);
        return new SceneRecord { Code = "2DOB", Version = 17, Offset = offset, Length = bytes.Length, ExtraBlocks = 0, Data = bytes };
    }

    /// <summary>Preserves supplied file order independently of compositor drawing order.</summary>
    private static SceneDocument Source(params SceneRecord[] records) => new()
    {
        Name = "synthetic room",
        Generation = SceneGeneration.Generation2,
        SelfPath = "",
        Records = records,
        HasTerminator = false,
        BytesConsumed = 0,
        Length = 0
    };

    /// <summary>Creates a resolved art footprint using the same top-left convention as the compositor.</summary>
    private static ScenePlacement Placement(SceneBody body) => new()
    {
        Body = body,
        X = (int)body.X,
        Y = (int)body.Y,
        Width = 4,
        Height = 4,
        Resolved = true
    };

    /// <summary>Creates managed room pixels and a specified included drawing order without a corpus dependency.</summary>
    private static SceneComposite Composite(params ScenePlacement[] placements) => new()
    {
        Image = new CanvasImage(10, 10, 32, new byte[400]),
        Placements = placements,
        HasBackground = false
    };
}
