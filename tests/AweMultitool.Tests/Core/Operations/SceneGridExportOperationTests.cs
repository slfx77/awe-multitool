// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks authored grid output, retained ownership, cancellation, and partial publication.</summary>
public sealed class SceneGridExportOperationTests
{
    /// <summary>Skips malformed/default grids, retains authored numbering, and preserves unknown-value pixels.</summary>
    /// <returns>Completion after the real registered operation writes both authored grids.</returns>
    [Fact]
    public async Task AuthoredGridsKeepNumberingPaletteAndOccurrenceIdentity()
    {
        using var directory = new ModelExportTestDirectory();
        using var scene = SceneGridExportFixture.Scene([
            SceneGridExportFixture.Record("GRID", 0, 0, new byte[12]),
            SceneGridExportFixture.Grid(12, 4, []),
            SceneGridExportFixture.Grid(52, 2, [1, 2, 0, 255]),
            SceneGridExportFixture.Grid(80, 2, [3, 4])
        ]);
        var result = await AweOperations.ExportSceneGridsAsync(new(scene, directory.Root, "room"),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, result.WalkGridCount);
        Assert.Equal(0, result.TileMapCount);
        Assert.Equal([52, 80], result.Outputs.Select(output => output.RecordOffset));
        Assert.All(result.Outputs, output => Assert.Equal(SceneGridExportKind.WalkGrid, output.Kind));
        Assert.Equal(["room.grid0.png", "room.grid1.png"],
            result.Outputs.Select(output => Path.GetFileName(output.Destination)));
        using var first = await Image.LoadAsync<Rgba32>(result.Outputs[0].Destination, TestContext.Current.CancellationToken);
        Assert.Equal(new Rgba32(0x4c, 0xaf, 0x50, 255), first[0, 0]);
        Assert.Equal(new Rgba32(0xff, 0xc1, 0x07, 255), first[1, 0]);
        Assert.Equal(new Rgba32(0, 0, 0, 0), first[0, 1]);
        Assert.Equal(new Rgba32(0, 0, 0, 255), first[1, 1]);
        using var second = await Image.LoadAsync<Rgba32>(result.Outputs[1].Destination, TestContext.Current.CancellationToken);
        Assert.Equal(new Rgba32(0xf4, 0x43, 0x36, 255), second[0, 0]);
        Assert.Equal(new Rgba32(0x21, 0x96, 0xf3, 255), second[1, 0]);
    }

    /// <summary>Preserves source-record ordering and the established shared tile-map filename.</summary>
    /// <returns>Completion after the second map replaces the first without losing occurrence accounting.</returns>
    [Fact]
    public async Task RepeatedTileMapsRetainOrderedOverwriteAndCounts()
    {
        using var directory = new ModelExportTestDirectory();
        using var scene = SceneGridExportFixture.Scene([
            SceneGridExportFixture.TileMap(0, 1, 2),
            SceneGridExportFixture.Grid(5000, 2, [1]),
            SceneGridExportFixture.TileMap(5028, 4, 255)
        ]);
        var result = await AweOperations.ExportSceneGridsAsync(new(scene, directory.Root, "room"),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, result.WalkGridCount);
        Assert.Equal(2, result.TileMapCount);
        Assert.Equal([0, 5000, 5028], result.Outputs.Select(output => output.RecordOffset));
        Assert.Equal(result.Outputs[0].Destination, result.Outputs[2].Destination);
        Assert.Equal(2, Directory.GetFiles(directory.Root).Length);
        using var map = await Image.LoadAsync<Rgba32>(result.Outputs[2].Destination, TestContext.Current.CancellationToken);
        Assert.Equal((2, 1), (map.Width, map.Height));
        Assert.Equal(new Rgba32(0x21, 0x96, 0xf3, 255), map[0, 0]);
        Assert.Equal(new Rgba32(0, 0, 0, 255), map[1, 0]);
    }

    /// <summary>No authored grids produce no directory or placeholder output.</summary>
    /// <returns>Completion after the empty outcome preserves the absent destination.</returns>
    [Fact]
    public async Task DefaultAndMalformedGridsHaveAnEmptyOutcome()
    {
        using var directory = new ModelExportTestDirectory();
        using var scene = SceneGridExportFixture.Scene([
            SceneGridExportFixture.Record("GRID", 0, 0, new byte[12]),
            SceneGridExportFixture.Grid(12, 4, [])
        ]);
        var result = await AweOperations.ExportSceneGridsAsync(new(scene, directory.Root, "room"),
            TestContext.Current.CancellationToken);
        Assert.Empty(result.Outputs);
        Assert.Equal(0, result.WalkGridCount);
        Assert.Equal(0, result.TileMapCount);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Exports zero-flag grids that carry authored geometry instead of discarding them as defaults.</summary>
    [Theory]
    [InlineData(40f, 0f, 0f, 400f)]
    [InlineData(40f, -20f, 0f, 280f)]
    [InlineData(40f, 0f, -90f, 0f)]
    [InlineData(50f, 0f, 0f, 0f)]
    public async Task EmptyCellsWithAuthoredGeometryStillExport(float cellSize, float x, float y, float z)
    {
        using var directory = new ModelExportTestDirectory();
        var authored = SceneGridExportFixture.Grid(40, 4, [], cellSize, new Vector3(x, y, z));
        using var scene = SceneGridExportFixture.Scene([SceneGridExportFixture.Grid(0, 4, []), authored]);
        Assert.True(SceneWalkGrid.Parse(scene.Records[0]).IsDefault);
        Assert.False(SceneWalkGrid.Parse(authored).IsDefault);

        var token = TestContext.Current.CancellationToken;
        var result = await AweOperations.ExportSceneGridsAsync(new(scene, directory.Root, "room"), token);
        var output = Assert.Single(result.Outputs);
        Assert.Equal(40, output.RecordOffset);
        Assert.Equal("room.grid0.png", Path.GetFileName(output.Destination));
        using var image = await Image.LoadAsync<Rgba32>(output.Destination, token);
        Assert.Equal((4, 4), (image.Width, image.Height));
        Assert.Equal(new Rgba32(0, 0, 0, 0), image[0, 0]);
        Assert.Equal(new Rgba32(0, 0, 0, 0), image[3, 3]);
    }

    /// <summary>Borrowed documents remain readable, while source-bound factory documents retire after publication.</summary>
    /// <param name="owned">Whether successful opening transfers document ownership to the operation.</param>
    /// <returns>Completion after checking the original retained source rather than a reopened pathname.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DocumentOwnershipIsExplicit(bool owned)
    {
        using var directory = new ModelExportTestDirectory();
        using var source = new RetainedReadOnlySource(SceneGridExportFixture.SourceBytes());
        using var scene = SceneFile.OpenSource(source, "asset://scene", TestContext.Current.CancellationToken);
        var request = owned
            ? SceneGridExportRequest.FromSource(_ => ValueTask.FromResult(scene), directory.Root, "room")
            : new SceneGridExportRequest(scene, directory.Root, "room");
        var result = await AweOperations.ExportSceneGridsAsync(request, TestContext.Current.CancellationToken);
        Assert.Single(result.Outputs);
        if (owned)
            Assert.Throws<ObjectDisposedException>(() => source.OpenRead(0, source.Length, TestContext.Current.CancellationToken));
        else
        {
            using var cursor = source.OpenRead(0, source.Length, TestContext.Current.CancellationToken);
            Assert.Equal(source.Length, cursor.Length);
        }
    }

    /// <summary>A later blocked destination does not erase the preceding complete PNG or alter the original error.</summary>
    /// <returns>Completion after verifying partial success and unchanged blocked output.</returns>
    [Fact]
    public async Task LaterPublicationFailurePreservesEarlierOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var blocked = Path.Combine(directory.Root, "room.grid1.png");
        Directory.CreateDirectory(blocked);
        var sentinel = Path.Combine(blocked, "keep");
        await File.WriteAllTextAsync(sentinel, "unchanged", TestContext.Current.CancellationToken);
        using var scene = SceneGridExportFixture.Scene([
            SceneGridExportFixture.Grid(0, 2, [1]),
            SceneGridExportFixture.Grid(28, 2, [2])
        ]);

        var attempts = new List<SceneGridExportKind>();
        var error = await Record.ExceptionAsync(() => AweOperations.ExportSceneGridsAsync(
            new(scene, directory.Root, "room") { Attempting = attempts.Add }, TestContext.Current.CancellationToken));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal([SceneGridExportKind.WalkGrid, SceneGridExportKind.WalkGrid], attempts);
        using var first = await Image.LoadAsync<Rgba32>(Path.Combine(directory.Root, "room.grid0.png"), TestContext.Current.CancellationToken);
        Assert.Equal(new Rgba32(0x4c, 0xaf, 0x50, 255), first[0, 0]);
        Assert.Equal("unchanged", await File.ReadAllTextAsync(sentinel, TestContext.Current.CancellationToken));
        Assert.Equal(2, Directory.GetFileSystemEntries(directory.Root).Length);
    }

    /// <summary>Cancellation after one confirmed publication stops later records without deleting that output.</summary>
    /// <returns>Completion after deterministic cancellation at the next source-record boundary.</returns>
    [Fact]
    public async Task CancellationKeepsCommittedOutputAndStopsTheNextRecord()
    {
        using var directory = new ModelExportTestDirectory();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var scene = SceneGridExportFixture.Scene(new SceneGridCancellationRecords(
            SceneGridExportFixture.Grid(0, 2, [1]),
            SceneGridExportFixture.Grid(28, 2, [2]), cancellation));
        var attempts = new List<SceneGridExportKind>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportSceneGridsAsync(
            new(scene, directory.Root, "room") { Attempting = attempts.Add }, cancellation.Token));
        Assert.Equal(SceneGridExportKind.WalkGrid, Assert.Single(attempts));
        Assert.Equal("room.grid0.png", Path.GetFileName(Assert.Single(Directory.GetFiles(directory.Root))));
        using var first = await Image.LoadAsync<Rgba32>(Path.Combine(directory.Root, "room.grid0.png"), TestContext.Current.CancellationToken);
        Assert.Equal(new Rgba32(0x4c, 0xaf, 0x50, 255), first[0, 0]);
    }

    /// <summary>A factory result is retired even when cancellation arrives before its first record is processed.</summary>
    /// <returns>Completion after confirming no output and no retained source owner.</returns>
    [Fact]
    public async Task CancellationAfterOpeningRetiresOwnedDocument()
    {
        using var directory = new ModelExportTestDirectory();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var source = new RetainedReadOnlySource(SceneGridExportFixture.SourceBytes());
        var request = SceneGridExportRequest.FromSource(token =>
        {
            var scene = SceneFile.OpenSource(source, "asset://scene", token);
            cancellation.Cancel();
            return ValueTask.FromResult(scene);
        }, directory.Root, "room");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportSceneGridsAsync(request, cancellation.Token));
        Assert.Throws<ObjectDisposedException>(() => source.OpenRead(0, source.Length, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Canceled admission never opens the captured source.</summary>
    /// <returns>Completion after cancellation leaves both input factory and destination untouched.</returns>
    [Fact]
    public async Task CanceledAdmissionDoesNotOpenTheSource()
    {
        using var directory = new ModelExportTestDirectory();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var opened = false;
        var request = SceneGridExportRequest.FromSource(_ =>
        {
            opened = true;
            return ValueTask.FromResult(SceneGridExportFixture.Scene([]));
        }, directory.Root, "room");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportSceneGridsAsync(request, cancellation.Token));
        Assert.False(opened);
        Assert.False(Directory.Exists(directory.Root));
    }

}
