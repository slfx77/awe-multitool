using System.Numerics;
using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Tests.Core.Formats.Gen4;

public sealed class Gen4WalkGridRendererTests
{
    [Fact]
    public void RendersKnownValuesAndMeasuresTheMarkedBounds()
    {
        var cells = new byte[LevelDocument.WalkGridBytes];
        Set(cells, 10, 20, 1);
        Set(cells, 12, 25, 2);
        Set(cells, 11, 23, 3);
        Set(cells, 10, 24, 4);
        Set(cells, 12, 20, byte.MaxValue);

        var render = Gen4WalkGridRenderer.Render(cells, TestContext.Current.CancellationToken);

        Assert.Equal(LevelDocument.WalkGridSide, render.Image.Width);
        Assert.Equal(LevelDocument.WalkGridSide, render.Image.Height);
        Assert.Equal(32, render.Image.Depth);
        Assert.Equal(5, render.MarkedCells);
        Assert.Equal(1, render.UnknownCells);
        Assert.Equal(new Gen4WalkGridBounds(10, 20, 3, 6), render.MarkedBounds);
        Assert.Equal(LevelDocument.WalkGridBytes - 5, render.CellCounts[0]);

        AssertPixel(render.Image.Rgba, 0, 0, (0x00, 0x00, 0x00, 0x00));
        AssertPixel(render.Image.Rgba, 10, 20, (0x4C, 0xAF, 0x50, 0xFF));
        AssertPixel(render.Image.Rgba, 12, 25, (0xFF, 0xC1, 0x07, 0xFF));
        AssertPixel(render.Image.Rgba, 11, 23, (0xF4, 0x43, 0x36, 0xFF));
        AssertPixel(render.Image.Rgba, 10, 24, (0x21, 0x96, 0xF3, 0xFF));
        AssertPixel(render.Image.Rgba, 12, 20, (0x9C, 0x27, 0xB0, 0xFF));
    }

    [Fact]
    public void EmptyGridIsFullyTransparentAndHasNoBounds()
    {
        var render = Gen4WalkGridRenderer.Render(
            new byte[LevelDocument.WalkGridBytes], TestContext.Current.CancellationToken);

        Assert.Equal(0, render.MarkedCells);
        Assert.Equal(0, render.UnknownCells);
        Assert.Null(render.MarkedBounds);
        Assert.Equal(LevelDocument.WalkGridBytes, render.CellCounts[0]);
        Assert.All(render.Image.Rgba, value => Assert.Equal(0, value));
    }

    [Fact]
    public void WorldAndGridAxesUseTheEngineOrientation()
    {
        Assert.Equal(new Vector2(64, 64), Gen4WalkGridRenderer.WorldToGrid(Vector2.Zero));
        Assert.Equal(new Gen4GridCell(64, 64), Gen4WalkGridRenderer.WorldToCell(Vector2.Zero));
        Assert.Equal(new Gen4GridCell(64, 65),
            Gen4WalkGridRenderer.WorldToCell(new Vector2(32, 0)));
        Assert.Equal(new Gen4GridCell(63, 64),
            Gen4WalkGridRenderer.WorldToCell(new Vector2(0, 32)));
        Assert.Equal(new Gen4GridCell(0, 0),
            Gen4WalkGridRenderer.WorldToCell(new Vector2(-2048.5f, 2048.5f)));
        Assert.Equal(new Gen4GridCell(64, 32),
            Gen4WalkGridRenderer.WorldToCell(new Vector2(-992.00006f, 0)));

        var world = new Vector2(2376.799316f, -2254.684814f);
        var grid = Gen4WalkGridRenderer.WorldToGrid(world);
        Assert.Equal(new Gen4GridCell(134, 138), Gen4WalkGridRenderer.WorldToCell(world));
        Assert.True(Vector2.Distance(world, Gen4WalkGridRenderer.GridToWorld(grid)) < 0.001f);
    }

    [Fact]
    public void ObjectOverlayMarksOnlyPositioned3DObjects()
    {
        var level = new LevelDocument
        {
            Name = "synthetic",
            Version = LevelDocument.FormatVersion,
            Parameters = new float[8],
            Objects =
            [
                Object("3d", "CGAMEOBJECT_C3DOBJECT_C3DAI", "32,-64,500"),
                Object("2d", "CGAMEOBJECT_C2DSPRITE", "32,-64,500"),
                Object("invalid", "CGAMEOBJECT_C3DOBJECT", "not-a-vector")
            ],
            WalkGrid = new byte[LevelDocument.WalkGridBytes],
            Length = LevelDocument.WalkGridBytes,
            BytesConsumed = LevelDocument.WalkGridBytes
        };

        var raw = Gen4WalkGridRenderer.Render(level, TestContext.Current.CancellationToken);
        Assert.Empty(raw.ObjectMarkers);

        var render = Gen4WalkGridRenderer.Render(
            level, true, TestContext.Current.CancellationToken);

        var marker = Assert.Single(render.ObjectMarkers);
        Assert.Equal("3d", marker.Entity.Name);
        Assert.Equal(new Gen4GridCell(66, 65), marker.Cell);
        AssertPixel(render.Image.Rgba, 66, 65, (0xFF, 0xFF, 0xFF, 0xFF));
        AssertPixel(render.Image.Rgba, 65, 65, (0x18, 0x18, 0x18, 0xFF));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void RequiresOneExactGrid(int lengthDelta)
    {
        var cells = new byte[LevelDocument.WalkGridBytes + lengthDelta];

        var error = Assert.Throws<ArgumentException>(() =>
            Gen4WalkGridRenderer.Render(cells, TestContext.Current.CancellationToken));

        Assert.Equal("cells", error.ParamName);
    }

    private static void Set(byte[] cells, int x, int y, byte value)
    {
        cells[y * LevelDocument.WalkGridSide + x] = value;
    }

    private static LevelObject Object(string name, string className, string position)
    {
        return new LevelObject
        {
            Code = "TEST",
            ClassName = className,
            Name = name,
            Offset = 0,
            TailLength = 0,
            Properties = [new Gen4Property("POSITION", position)]
        };
    }

    private static void AssertPixel(
        byte[] rgba, int x, int y, (byte R, byte G, byte B, byte A) expected)
    {
        var offset = (y * LevelDocument.WalkGridSide + x) * 4;
        Assert.Equal(expected.R, rgba[offset]);
        Assert.Equal(expected.G, rgba[offset + 1]);
        Assert.Equal(expected.B, rgba[offset + 2]);
        Assert.Equal(expected.A, rgba[offset + 3]);
    }
}