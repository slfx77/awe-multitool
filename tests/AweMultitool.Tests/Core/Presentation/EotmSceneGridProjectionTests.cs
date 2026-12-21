using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Presentation.Maps;

namespace AweMultitool.Tests.Core.Presentation;

public sealed class EotmSceneGridProjectionTests
{
    [Fact]
    public void ProjectsXMajorCellsAtTheirDistinctAuthoredHeights()
    {
        var source = Scene(Camera(), Grid(274, 20, [1, 0, 1, 1]), Grid(302, 40, [0, 2, 3, 1]));
        var composite = Composite();
        var layers = EotmSceneGridProjection.CreateLayers(source, composite, TestContext.Current.CancellationToken);

        Assert.Equal(["scene.grid.0.walkable", "scene.grid.0.blocked",
            "scene.grid.1.walkable", "scene.grid.1.blocked"], layers.Select(layer => layer.Id));
        Assert.All(layers, layer => Assert.False(layer.Visible));
        var ground = Assert.Single(layers[0].Shapes);
        var elevated = Assert.Single(layers[2].Shapes);
        Assert.Equal(3, layers[1].Shapes.Count);
        Assert.Equal(3, layers[3].Shapes.Count);
        // Stored index 1 advances Z, not X; X=20..30 and Z=100..110 in the walkable cell.
        Assert.Equal(320 + 20d / 100 * 100, ground.Points[0].X, 8);
        Assert.Equal(240 - 20d / 100 * 100, ground.Points[0].Y, 8);
        Assert.Equal(320 + 30d / 100 * 100, ground.Points[1].X, 8);
        // The upper grid's walkable cell is stored at index 0, with Z=90..100.
        Assert.Equal(240 - 40d / 90 * 100, elevated.Points[0].Y, 8);
        Assert.NotEqual(ground.Fill, layers[1].Shapes[0].Fill);

        // Hiding composed background pixels must not change the retained room coordinate space.
        var hiddenArt = EotmSceneGridProjection.CreateLayers(source, composite with { HasBackground = false },
            TestContext.Current.CancellationToken);
        Assert.Equal(layers.Select(layer => layer.Id), hiddenArt.Select(layer => layer.Id));
    }

    [Fact]
    public void RejectsUnregisteredBackgroundsAndClipsAtViewportEdges()
    {
        var source = Scene(Camera(), Grid(274, 20, [0, 1, 1, 1], x: 290),
            Grid(302, 40, [0, 1, 1, 1]));
        var token = TestContext.Current.CancellationToken;
        var composite = Composite();
        Assert.Empty(EotmSceneGridProjection.CreateLayers(source,
            composite with { HasUniquePrimaryBackground = false }, token));
        var layers = EotmSceneGridProjection.CreateLayers(source, composite, token);
        Assert.NotEmpty(layers);
        Assert.All(layers.SelectMany(layer => layer.Shapes).SelectMany(shape => shape.Points), point =>
        {
            Assert.InRange(point.X, 0d, 640d);
            Assert.InRange(point.Y, 0d, 480d);
        });
        Assert.Contains(layers.SelectMany(layer => layer.Shapes).SelectMany(shape => shape.Points),
            point => point.X == 640);
    }

    [Fact]
    public void ClipsCellsCrossingTheNearPlaneBeforePerspectiveDivision()
    {
        var source = Scene(Camera(), Grid(274, 2, [0, 1, 1, 1], x: 0, z: 12),
            Grid(302, 40, [0, 1, 1, 1]));
        var layers = EotmSceneGridProjection.CreateLayers(source, Composite(),
            TestContext.Current.CancellationToken);
        var shape = Assert.Single(Assert.Single(layers.Where(layer => layer.Id == "scene.grid.0.walkable")).Shapes);
        Assert.All(shape.Points, point =>
        {
            Assert.True(double.IsFinite(point.X));
            Assert.True(double.IsFinite(point.Y));
            Assert.InRange(point.X, 0d, 640d);
            Assert.InRange(point.Y, 0d, 480d);
        });
        Assert.Contains(shape.Points, point => Math.Abs(point.Y - 220) < 1e-6);
    }

    [Theory]
    [InlineData("c1l5s9.scn", 502, 0, true)]
    [InlineData("c2l5s4.scn", 480, 1, true)]
    [InlineData("c2l4s0.scn", 480, 0, false)]
    [InlineData("c4l4s9.scn", 480, 0, false)]
    [InlineData("unknown.scn", 502, 0, false)]
    [InlineData("unknown.scn", 480, 1, false)]
    public void RegistersOnlyQualifiedStaticViewportVariants(string name, int height, int alternateCount, bool admitted)
    {
        var source = Scene(name, Camera(), Grid(274, 20, [0, 1, 1, 1]), Grid(302, 40, [0, 1, 1, 1]));
        var layers = EotmSceneGridProjection.CreateLayers(source, Composite(height, alternateCount),
            TestContext.Current.CancellationToken);
        if (!admitted)
        {
            Assert.Empty(layers);
            return;
        }
        Assert.NotEmpty(layers);
        Assert.All(layers.SelectMany(layer => layer.Shapes).SelectMany(shape => shape.Points), point =>
            Assert.InRange(point.Y, 0d, 480d));
    }

    private static SceneDocument Scene(params SceneRecord[] records) => Scene("room", records);

    private static SceneDocument Scene(string name, params SceneRecord[] records) => new()
    {
        Name = name,
        Generation = SceneGeneration.Generation2,
        SelfPath = "",
        Records = records,
        HasTerminator = false,
        BytesConsumed = records.Sum(record => record.Length),
        Length = records.Sum(record => record.Length)
    };

    private static SceneComposite Composite(int height = 480, int alternateCount = 0) => new()
    {
        Image = new CanvasImage(640, height, 32, new byte[640 * height * 4]),
        Placements = [],
        HasBackground = true,
        HasUniquePrimaryBackground = true,
        AlternateBackgroundCount = alternateCount
    };

    private static SceneRecord Camera()
    {
        var data = new byte[274];
        Encoding.ASCII.GetBytes("RMAC").CopyTo(data, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 23);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(24), 100);
        return Record("CAMR", 23, 0, data);
    }

    private static SceneRecord Grid(int offset, float height, byte[] cells, float x = 30, float z = 100)
    {
        var data = new byte[24 + cells.Length];
        Encoding.ASCII.GetBytes("DIRG").CopyTo(data, 0);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(4), 1);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(8), 10);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(12), x);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(16), height);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(20), z);
        cells.CopyTo(data, 24);
        return Record("GRID", 0, offset, data);
    }

    private static SceneRecord Record(string code, int version, int offset, byte[] data) => new()
    {
        Code = code,
        Version = version,
        Offset = offset,
        Length = data.Length,
        ExtraBlocks = 0,
        Data = data
    };
}
