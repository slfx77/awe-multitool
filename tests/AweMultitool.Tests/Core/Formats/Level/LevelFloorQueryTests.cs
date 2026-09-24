// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Checks lazy floor lookup against real synthetic OMT shapes in unchanged engine coordinates.</summary>
public sealed class LevelFloorQueryTests
{
    /// <summary>The highest eligible floor includes invisible collision and dangling-material shapes, inclusive edges and the one-unit upper tolerance.</summary>
    [Fact]
    public void StackedFloorsIncludeCollisionAndRetainEngineCoordinates()
    {
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory, Floors());
        using var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken);
        var query = new LevelFloorQuery(source, TestContext.Current.CancellationToken);

        Assert.Equal(9f, query.FindFloorBelow(new(1, 20, 11)));
        Assert.Equal(7f, query.FindFloorBelow(new(1, 7, 11)));
        Assert.Equal(5f, query.FindFloorBelow(new(1, 4, 11)));
        Assert.Equal(2f, query.FindFloorBelow(new(1, 3.99f, 11)));
        Assert.Equal(2f, query.FindFloorBelow(new(1, 1, 11)));
        Assert.Null(query.FindFloorBelow(new(1, 0.99f, 11)));
        Assert.Equal(9f, query.FindFloorBelow(new(0, 20, 10)));
        Assert.Equal(9f, query.FindFloorBelow(new(2, 20, 12)));
        Assert.Null(query.FindFloorBelow(new(3, 20, 13)));
        Assert.Null(query.FindFloorBelow(new(1, 20, -11)));

        // The two highest floors are deliberately absent from ordinary drawable-material selection.
        using var collision = source.OpenRead(source.Entries[2], TestContext.Current.CancellationToken);
        using var dangling = source.OpenRead(source.Entries[3], TestContext.Current.CancellationToken);
        Assert.Equal(-1, Assert.Single(OmShapeFile.Parse(collision, cancellationToken: TestContext.Current.CancellationToken).Polygons).MaterialChunkId);
        Assert.Equal(99, Assert.Single(OmShapeFile.Parse(dangling, cancellationToken: TestContext.Current.CancellationToken).Polygons).MaterialChunkId);
        Assert.DoesNotContain(source.Entries, entry => entry.Directory == OmtFile.MaterialType && entry.Id == 99);
    }

    /// <summary>Barycentric interpolation preserves a slope while vertical, collinear and tiny-area horizontal projections cannot supply a floor.</summary>
    [Fact]
    public void SlopedEdgesAndDegenerateProjectionsUseTheOriginalTriangleRule()
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = Floors();
        Triangle(bytes, 0, new(0, 2, 10), new(4, 6, 10), new(0, 10, 14));
        Triangle(bytes, 1, new(0, 100, 10), new(1e-10f, 100, 10), new(0, 100, 11));
        Triangle(bytes, 2, new(0, 100, 10), new(0, 102, 10), new(0, 100, 14));
        Triangle(bytes, 3, new(0, 100, 10), new(2, 100, 12), new(4, 100, 14));
        using var source = OmSceneSource.Open(Write(directory, bytes), cancellationToken: TestContext.Current.CancellationToken);
        var query = new LevelFloorQuery(source, TestContext.Current.CancellationToken);

        Assert.Equal(5f, query.FindFloorBelow(new(1, 200, 11)));
        Assert.Equal(8f, query.FindFloorBelow(new(2, 200, 12)));
        Assert.Equal(2f, query.FindFloorBelow(new(0, 200, 10)));
        Assert.Equal(5f, query.FindFloorBelow(new(1, 4, 11)));
        Assert.Null(query.FindFloorBelow(new(1, 3.99f, 11)));
        Assert.Null(query.FindFloorBelow(new(3, 200, 13)));
    }

    /// <summary>A later malformed shape retains previously prepared triangles and does not continue through the failed legacy scan.</summary>
    [Fact]
    public void MalformedLaterShapeRetainsEarlierValidFloorTriangles()
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = Floors();
        var second = OmtFile.GetFileList(bytes).Where(entry => entry.Directory == OmtFile.ShapeType).ElementAt(1);
        bytes[checked((int)second.Offset)] = 0;
        using var source = OmSceneSource.Open(Write(directory, bytes), cancellationToken: TestContext.Current.CancellationToken);
        var query = new LevelFloorQuery(source, TestContext.Current.CancellationToken);

        Assert.Equal(2f, query.FindFloorBelow(new(1, 20, 11)));
        source.Dispose();
        Assert.Equal(2f, query.FindFloorBelow(new(2, 20, 12)));
        Assert.Null(query.FindFloorBelow(new(3, 20, 13)));
    }

    /// <summary>Completed lookup retains only triangle positions and never reopens input after the caller retires and removes its source.</summary>
    [Fact]
    public void RepeatedCachedQueriesSurviveCallerSourceRetirement()
    {
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory, Floors());
        using var source = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken);
        var query = new LevelFloorQuery(source, TestContext.Current.CancellationToken);
        Assert.Equal(9f, query.FindFloorBelow(new(1, 20, 11)));
        // Preparation borrows the source; the caller can still admit another independent leaf.
        using (var leaf = source.OpenRead(source.Entries[0], TestContext.Current.CancellationToken))
            Assert.True(leaf.CanRead);

        source.Dispose();
        Assert.Throws<ObjectDisposedException>(() => source.OpenRead(source.Entries[0], TestContext.Current.CancellationToken));
        using (var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.True(exclusive.CanWrite);
        File.Delete(path);

        Assert.Equal(9f, query.FindFloorBelow(new(1, 20, 11)));
        Assert.Equal(7f, query.FindFloorBelow(new(1, 7, 11)));
        Assert.Equal(2f, query.FindFloorBelow(new(1, 1, 11)));
        Assert.Null(query.FindFloorBelow(new(20, 20, 20)));
        Assert.False(File.Exists(path));
    }

    /// <summary>Initial preparation and already cached queries honor cancellation without returning or caching a successful empty floor result.</summary>
    /// <param name="prepareFirst">Whether valid triangles were already prepared before cancellation.</param>
    /// <param name="cancelSource">Whether cancellation comes from the borrowed source rather than the assembly query.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CancellationInterruptsInitialAndCachedQueries(bool prepareFirst, bool cancelSource)
    {
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory, Floors());
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var source = OmSceneSource.Open(path,
            cancellationToken: cancelSource ? cancellation.Token : TestContext.Current.CancellationToken);
        var query = new LevelFloorQuery(source, cancelSource ? TestContext.Current.CancellationToken : cancellation.Token);
        if (prepareFirst) Assert.Equal(9f, query.FindFloorBelow(new(1, 20, 11)));
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => query.FindFloorBelow(new(1, 20, 11)));
        Assert.ThrowsAny<OperationCanceledException>(() => query.FindFloorBelow(new(1, 20, 11)));

        if (cancelSource)
            Assert.ThrowsAny<OperationCanceledException>(() => source.OpenRead(source.Entries[0], TestContext.Current.CancellationToken));
        else
        {
            using var leaf = source.OpenRead(source.Entries[0], TestContext.Current.CancellationToken);
            Assert.True(leaf.CanRead);
        }
        using var retrySource = OmSceneSource.Open(path, cancellationToken: TestContext.Current.CancellationToken);
        var retry = new LevelFloorQuery(retrySource, TestContext.Current.CancellationToken);
        Assert.Equal(9f, retry.FindFloorBelow(new(1, 20, 11)));
    }

    /// <summary>Exceeding a tiny explicit ceiling fails repeatedly instead of publishing a truncated floor cache as success.</summary>
    [Fact]
    public void TriangleBudgetFailureDoesNotPublishPartialCache()
    {
        using var directory = new ModelExportTestDirectory();
        using var source = OmSceneSource.Open(Write(directory, Floors()), cancellationToken: TestContext.Current.CancellationToken);
        var query = new LevelFloorQuery(source, maximumTriangles: 1, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Throws<NotSupportedException>(() => query.FindFloorBelow(new(1, 20, 11)));
        Assert.Throws<NotSupportedException>(() => query.FindFloorBelow(new(1, 20, 11)));

        using (var leaf = source.OpenRead(source.Entries[0], TestContext.Current.CancellationToken))
            Assert.True(leaf.CanRead);
        var retry = new LevelFloorQuery(source, TestContext.Current.CancellationToken);
        Assert.Equal(9f, retry.FindFloorBelow(new(1, 20, 11)));
    }

    /// <summary>Reuses the established complete OMT fixture and changes only its four triangles' raw positions.</summary>
    /// <returns>A tiny real-format container with floors at two, five, seven and nine engine units.</returns>
    private static byte[] Floors()
    {
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        float[] heights = [2, 5, 7, 9];
        for (var index = 0; index < heights.Length; index++)
            Triangle(bytes, index, new(0, heights[index], 10), new(4, heights[index], 10), new(0, heights[index], 14));
        return bytes;
    }

    /// <summary>Updates three vertex tuples at the existing fixture's revision-two geometry offset without changing its header, links or directory.</summary>
    /// <param name="bytes">The complete container from the existing fixture builder.</param>
    /// <param name="shapeOrdinal">The zero-based shape occurrence among its four shape entries.</param>
    /// <param name="first">The first engine-space point.</param>
    /// <param name="second">The second engine-space point.</param>
    /// <param name="third">The third engine-space point.</param>
    private static void Triangle(byte[] bytes, int shapeOrdinal, Vector3 first, Vector3 second, Vector3 third)
    {
        var entry = OmtFile.GetFileList(bytes).Where(entry => entry.Directory == OmtFile.ShapeType).ElementAt(shapeOrdinal);
        var start = checked((int)entry.Offset + 50);
        Vector3[] points = [first, second, third];
        for (var index = 0; index < points.Length; index++)
        {
            var offset = start + index * 12;
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset, 4), points[index].X);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset + 4, 4), points[index].Y);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset + 8, 4), points[index].Z);
        }
    }

    /// <summary>Writes one complete small fixture inside the existing bounded temporary-directory owner.</summary>
    /// <param name="directory">The owner responsible for removing only its own fixture root.</param>
    /// <param name="bytes">The prepared synthetic OMT bytes.</param>
    /// <returns>The existing absolute input path.</returns>
    private static string Write(ModelExportTestDirectory directory, byte[] bytes)
    {
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "floors.omt");
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
