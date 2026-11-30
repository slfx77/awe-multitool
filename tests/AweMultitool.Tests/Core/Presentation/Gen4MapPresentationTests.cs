using System.Numerics;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Presentation.Maps;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Maps;

namespace AweMultitool.Tests.Core.Presentation;

/// <summary>Checks raw grid identity, authored marker occurrences and recovered coordinate mapping.</summary>
public sealed class Gen4MapPresentationTests
{
    /// <summary>All parsed objects remain inspectable through immutable rows, including unpositioned objects and duplicate names/properties.</summary>
    [Fact]
    public void ObjectRowsRetainOriginalOccurrencesThroughFilteringAndOrdering()
    {
        var positioned = Object("same", 0x100);
        var unpositioned = new LevelObject
        {
            Code = "META",
            ClassName = "CGAMEOBJECT",
            Name = "same",
            Offset = 0x20,
            TailLength = 0,
            Properties = [new Gen4Property("key", "first"), new Gen4Property("key", "last")]
        };
        var unnamed = new LevelObject
        {
            Code = "NONE",
            ClassName = "CGAMEOBJECT",
            Name = "",
            Offset = 0x40,
            TailLength = 0,
            Properties = []
        };
        var source = Source(positioned, unpositioned, unnamed);
        var map = new Gen4MapPresentation(source, Gen4WalkGridRenderer.Render(source, true,
            TestContext.Current.CancellationToken), new object(), 1, source, "level");

        Assert.Equal([0x100, 0x20, 0x40], map.Objects.Select(row => row.Offset));
        Assert.Equal([LevelDocument.WalkGridBytes, LevelDocument.WalkGridBytes + 1, LevelDocument.WalkGridBytes + 2],
            map.Objects.Select(row => row.Target.OccurrenceIndex));
        Assert.All(map.Objects, row => Assert.Same(map.Domain, row.Target.Domain));
        Assert.Equal("object 0x40", map.Objects[2].Name);
        Assert.Equal("0x40", map.Objects[2].OffsetLabel);
        Assert.Equal(map.Describe(map.Objects[2].Target).DisplayName, map.Objects[2].Name);
        Assert.Equal("META", map.Objects[1].Code);
        Assert.Equal("CGAMEOBJECT", map.Objects[1].ClassName);
        Assert.Equal(2, map.Objects[1].PropertyCount);
        var details = map.Describe(map.Objects[1].Target);
        Assert.Null(details.Bounds);
        Assert.Equal(["first", "last"], details.Properties.Where(pair => pair.Key == "key").Select(pair => pair.Value));
        var filtered = map.Objects.Where(row => row.Matches("SAME")).OrderBy(row => row.Offset).ToArray();
        Assert.Collection(filtered, row => Assert.Same(map.Objects[1], row), row => Assert.Same(map.Objects[0], row));
        Assert.Equal(LevelDocument.WalkGridBytes + 1, filtered[0].Target.OccurrenceIndex);
        var list = Assert.IsAssignableFrom<IList<Gen4ObjectRow>>(map.Objects);
        Assert.True(list.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));
    }

    /// <summary>Literal searches use source fields and both offset representations, while blank input reveals every row.</summary>
    [Fact]
    public void ObjectRowSearchIsLiteralCaseInsensitiveAndDoesNotSearchProperties()
    {
        var entity = Object(" speaker ", 0x2A);
        var source = Source(entity);
        var map = new Gen4MapPresentation(source, Gen4WalkGridRenderer.Render(source, TestContext.Current.CancellationToken), new object(), 1, source, "level");
        var row = Assert.Single(map.Objects);

        Assert.True(row.Matches(null));
        Assert.True(row.Matches(" \t"));
        Assert.True(row.Matches("SPEAKER"));
        Assert.True(row.Matches("c3dobject"));
        Assert.True(row.Matches("test"));
        Assert.True(row.Matches("0x2a"));
        Assert.True(row.Matches("42"));
        Assert.False(row.Matches("test "));
        Assert.False(row.Matches("speak*"));
        Assert.False(row.Matches("POSITION"));
    }

    /// <summary>Painted marker pixels never replace raw cell values, and duplicate object names remain separately inspectable.</summary>
    [Fact]
    public void MarkerTogglesPreserveCellAndObjectIdentityWithoutReadingPaintedPixels()
    {
        var source = Source(Object("same", 10), Object("same", 20));
        var cellIndex = 64 * LevelDocument.WalkGridSide + 64;
        source.WalkGrid[cellIndex] = 42;
        var identity = new object();
        var entry = new object();
        var grid = Gen4WalkGridRenderer.Render(source, true, TestContext.Current.CancellationToken);
        var initial = new Gen4MapPresentation(source, grid, identity, 7, entry, "level");
        var hits = initial.Query(Context(64.5, 64.5), TestContext.Current.CancellationToken);
        Assert.Equal([LevelDocument.WalkGridBytes + 1, LevelDocument.WalkGridBytes, cellIndex], hits.Select(hit => hit.Target.OccurrenceIndex));
        Assert.Equal(InspectionHitKind.MapMarker, hits[0].Kind);
        Assert.Equal(InspectionHitKind.Bounds, hits[2].Kind);
        Assert.Contains(initial.Describe(hits[2].Target).Properties, pair => pair.Key == "Raw value" && pair.Value == "42 (0x2A)");
        Assert.Equal(255, grid.Image.Rgba[cellIndex * 4]);
        Assert.Equal("same", initial.Describe(hits[0].Target).DisplayName);

        var withoutMarkers = new Gen4MapPresentation(source,
            Gen4WalkGridRenderer.Render(source, false, TestContext.Current.CancellationToken), identity, 7, entry, "level", initial);
        Assert.Same(initial.Domain, withoutMarkers.Domain);
        Assert.Equal(cellIndex, Assert.Single(withoutMarkers.Query(Context(64.5, 64.5), TestContext.Current.CancellationToken)).Target.OccurrenceIndex);
        Assert.Null(withoutMarkers.Describe(hits[0].Target).Bounds);
        Assert.Equal(LevelDocument.WalkGridBytes + 2, withoutMarkers.Domain.TargetCount);
        Assert.Equal(initial.Objects.Select(row => row.Target.OccurrenceIndex),
            withoutMarkers.Objects.Select(row => row.Target.OccurrenceIndex));
        Assert.All(withoutMarkers.Objects, row => Assert.Same(initial.Domain, row.Target.Domain));

        var reparsed = Source(Object("renamed", 10), Object("same", 20));
        var refreshed = new Gen4MapPresentation(reparsed, Gen4WalkGridRenderer.Render(reparsed, TestContext.Current.CancellationToken),
            identity, 7, entry, "level", withoutMarkers);
        Assert.Same(initial.Domain, refreshed.Domain);
        Assert.Equal("renamed", refreshed.Objects[0].Name);
        Assert.Equal("renamed", refreshed.Describe(initial.Objects[0].Target).DisplayName);
        Assert.Equal("same", initial.Objects[0].Name);
    }

    /// <summary>A different source, catalog, generation or original object mapping rejects retained table targets.</summary>
    /// <param name="change">The authority or mapping component replaced independently.</param>
    [Theory]
    [InlineData("source")]
    [InlineData("generation")]
    [InlineData("catalog")]
    [InlineData("offset")]
    [InlineData("class")]
    [InlineData("order")]
    public void ChangedMappingRejectsOldObjectRows(string change)
    {
        var identity = new object();
        var entry = new object();
        var source = Source(Object("same", 10), Object("same", 20));
        var initial = new Gen4MapPresentation(source, Gen4WalkGridRenderer.Render(source, TestContext.Current.CancellationToken), identity, 7, entry, "level");
        var first = Object("same", change == "offset" ? 11 : 10);
        if (change == "class")
            first = new LevelObject
            {
                Code = first.Code,
                ClassName = "CGAMEOBJECT",
                Name = first.Name,
                Offset = first.Offset,
                TailLength = first.TailLength,
                Properties = first.Properties
            };
        var second = Object("same", 20);
        var replacement = change == "order" ? Source(second, first) : Source(first, second);
        var current = new Gen4MapPresentation(replacement, Gen4WalkGridRenderer.Render(replacement, TestContext.Current.CancellationToken),
            change == "source" ? new object() : identity, change == "generation" ? 8 : 7,
            change == "catalog" ? new object() : entry, "level", initial);

        Assert.NotSame(initial.Domain, current.Domain);
        Assert.All(current.Objects, row => Assert.Same(current.Domain, row.Target.Domain));
        Assert.Throws<ArgumentException>(() => current.Describe(initial.Objects[0].Target));
        Assert.Equal("same", current.Describe(current.Objects[0].Target).DisplayName);
    }

    /// <summary>Native map focus follows the existing row/column orientation and 32-unit cell scale, ignoring vertical height.</summary>
    [Fact]
    public void CoordinateContractMatchesExistingWorldToGridIncludingVerticalHeight()
    {
        var source = Source();
        var map = new Gen4MapPresentation(source, Gen4WalkGridRenderer.Render(source, TestContext.Current.CancellationToken), new object(), 1, source, "level");
        Assert.True(map.Document.Coordinates.TryToWorld(new MapPoint(64, 64), out var origin));
        Assert.Equal(Vector3.Zero, origin);
        Assert.True(map.Document.Coordinates.TryToWorld(new MapPoint(63, 65), out var world));
        Assert.Equal(new Vector3(32, 32, 0), world);
        Assert.True(map.Document.Coordinates.TryFromWorld(new Vector3(32, 32, 900), out var grid));
        Assert.Equal(new MapPoint(63, 65), grid);
        Assert.Equal(new Vector2((float)grid.X, (float)grid.Y), Gen4WalkGridRenderer.WorldToGrid(new Vector2(32, 32)));
    }

    /// <summary>Empty cells remain inspectable, while hidden layers, invalid coordinates and retired domains do not leak targets.</summary>
    [Fact]
    public void EmptyCellsAndSourceReplacementHaveExplicitInspectionBehavior()
    {
        var source = Source();
        var grid = Gen4WalkGridRenderer.Render(source, TestContext.Current.CancellationToken);
        var initial = new Gen4MapPresentation(source, grid, new object(), 1, source, "level");
        var empty = Assert.Single(initial.Query(Context(0, 0), TestContext.Current.CancellationToken));
        Assert.Contains(initial.Describe(empty.Target).Properties, pair => pair.Key == "Interpretation" && pair.Value == "empty");
        Assert.Empty(initial.Query(Context(-0.1, 0), TestContext.Current.CancellationToken));
        Assert.Empty(initial.Query(Context(512, 0), TestContext.Current.CancellationToken));
        Assert.Empty(initial.Query(new MapInspectionContext(new MapPoint(0, 0), 0, new HashSet<string>()), TestContext.Current.CancellationToken));
        var replacement = new Gen4MapPresentation(source, grid, new object(), 1, source, "level", initial);
        Assert.NotSame(initial.Domain, replacement.Domain);
        Assert.Throws<ArgumentException>(() => replacement.Describe(empty.Target));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => initial.Query(Context(0, 0), canceled.Token));
    }

    /// <summary>Creates one stored-grid query with the displayed raster visible.</summary>
    private static MapInspectionContext Context(double column, double row) => new(new MapPoint(column, row), 0, new HashSet<string> { Gen4MapPresentation.GridLayerId });

    /// <summary>Creates a positioned production object with an independently selectable record occurrence.</summary>
    private static LevelObject Object(string name, int offset) => new()
    {
        Code = "TEST",
        ClassName = "CGAMEOBJECT_C3DOBJECT",
        Name = name,
        Offset = offset,
        TailLength = 0,
        Properties = [new Gen4Property("POSITION", "0,0,100")]
    };

    /// <summary>Creates a complete stored grid without requiring a private game installation.</summary>
    private static LevelDocument Source(params LevelObject[] objects) => new()
    {
        Name = "synthetic level",
        Version = LevelDocument.FormatVersion,
        Parameters = new float[8],
        Objects = objects,
        WalkGrid = new byte[LevelDocument.WalkGridBytes],
        Length = LevelDocument.WalkGridBytes,
        BytesConsumed = LevelDocument.WalkGridBytes
    };
}
