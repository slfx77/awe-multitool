using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Mesh;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks real level assembly, original occurrence selection and staged publication through the registered operation.</summary>
public sealed class LevelExportOperationTests
{
    /// <summary>Owned and borrowed sources produce the same authored geometry without closing a caller's reader.</summary>
    /// <param name="borrow">Whether the command retains an already-open OMT source.</param>
    /// <param name="preserveScene">Whether file output retains the native composed scene.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task RegisteredExportRetainsGeometryAndReaderOwnership(bool borrow, bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory);
        var output = Path.Combine(directory.Root, "export");
        var token = TestContext.Current.CancellationToken;
        using var source = borrow ? OmSceneSource.Open(input, cancellationToken: token) : null;
        LevelExportSummary? observed = null;
        var request = new LevelExportRequest(input, null, new() { IncludeSky = false }, output, "level",
            BorrowedSource: source)
        {
            PreserveScene = preserveScene,
            Assembled = summary =>
            {
                Assert.False(Directory.Exists(output));
                observed = summary;
            }
        };

        var result = await AweOperations.ExportLevelAsync(request, token);

        Assert.Same(observed, result.Summary);
        Assert.Equal(4, result.Summary.ShapeCount);
        Assert.Equal(2, result.Triangles);
        Assert.Equal(Path.Combine(output, "level.glb"), result.OutputPath);
        var graph = ModelRoot.Load(result.OutputPath!);
        var primitives = graph.LogicalMeshes.SelectMany(static mesh => mesh.Primitives).ToArray();
        Assert.Equal(2, primitives.Sum(static primitive => primitive.GetTriangleIndices().Count()));
        Assert.All(primitives, primitive => Assert.Equal(new Vector3(1, 2, -6),
            primitive.GetVertexAccessor("POSITION").AsVector3Array()[0]));
        if (source is not null)
        {
            using var cursor = source.OpenRead(source.Entries[0], token);
            Assert.NotEqual(-1, cursor.ReadByte());
        }
        if (source is not null) await source.DisposeAsync();
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Collision-only prop selection retains its original empty-output behavior and explicit inclusion option.</summary>
    /// <param name="includeCollision">Whether the selected invisible source shape is exported.</param>
    /// <param name="preserveScene">Whether file output retains direct prop preparation.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CollisionOptionAndEmptyOutputArePreserved(bool includeCollision, bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory);
        var output = Path.Combine(directory.Root, "export");
        var result = await AweOperations.ExportLevelAsync(new(input, null,
            new() { IncludeCollision = includeCollision }, output, "collision", ShapeId: 3)
        { PreserveScene = preserveScene },
            TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Summary.ShapeCount);
        Assert.Equal(includeCollision ? 1 : 0, result.Triangles);
        Assert.Equal(includeCollision, Directory.Exists(output));
        if (includeCollision)
            Assert.Single(Assert.Single(Assert.Single(ModelRoot.Load(result.OutputPath!).LogicalMeshes).Primitives).GetTriangleIndices());
        else Assert.Null(result.OutputPath);
    }

    /// <summary>A duplicate chunk ID is resolved only by its exact directory occurrence, retaining that occurrence's geometry.</summary>
    /// <param name="preserveScene">Whether file output retains direct prop preparation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExactPropOrdinalDoesNotFallBackToTheFirstDuplicate(bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var bytes = OmtNativePreviewAdmissionTests.Container([]);
        var token = TestContext.Current.CancellationToken;
        var second = OmtFile.ReadStrict(bytes, token).SourceEntries[1];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(second.RecordOffset), 1);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(second.Offset + 50), 9f);
        var input = await WriteSourceAsync(directory, bytes);
        var output = Path.Combine(directory.Root, "export");

        var result = await AweOperations.ExportLevelAsync(new(input, null, new(), output, "selected",
            ShapeId: 1, ShapeOrdinal: 1)
        { PreserveScene = preserveScene }, token);
        var primitive = Assert.Single(Assert.Single(ModelRoot.Load(result.OutputPath!).LogicalMeshes).Primitives);
        Assert.Equal(new Vector3(9, 2, -6), primitive.GetVertexAccessor("POSITION").AsVector3Array()[0]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AweOperations.ExportLevelAsync(
            new(input, null, new(), output, "ambiguous", ShapeId: 1) { PreserveScene = preserveScene }, token));
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.ExportLevelAsync(
            new(input, null, new(), output, "mismatched", ShapeId: 2, ShapeOrdinal: 1) { PreserveScene = preserveScene }, token));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>Unchecked replacement leaves an existing output intact; explicit replacement publishes a complete model.</summary>
    /// <param name="preserveScene">Whether file output retains the native composed scene.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingOutputRequiresExplicitReplacement(bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory);
        var output = Path.Combine(directory.Root, "export");
        Directory.CreateDirectory(output);
        var target = Path.Combine(output, "level.glb");
        byte[] original = [7, 3, 1, 9];
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(target, original, token);

        await Assert.ThrowsAsync<IOException>(() => AweOperations.ExportLevelAsync(
            new(input, null, new(), output, "level", Overwrite: false) { PreserveScene = preserveScene }, token));
        Assert.Equal(original, await File.ReadAllBytesAsync(target, token));
        Assert.Single(Directory.GetFiles(output));
        var result = await AweOperations.ExportLevelAsync(new(input, null, new(), output, "level", Overwrite: true)
        { PreserveScene = preserveScene }, token);
        Assert.Equal(target, result.OutputPath);
        Assert.Equal(2, ModelRoot.Load(target).LogicalMeshes.Sum(static mesh =>
            mesh.Primitives.Sum(static primitive => primitive.GetTriangleIndices().Count())));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>Cancellation after assembly preserves existing output and retires the operation-owned input.</summary>
    /// <param name="preserveScene">Whether the completed assembly is a native composed scene.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterAssemblyCannotReplaceDestination(bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory);
        var target = Path.Combine(directory.Root, "level.glb");
        var token = TestContext.Current.CancellationToken;
        byte[] original = [4, 2];
        await File.WriteAllBytesAsync(target, original, token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var observed = false;
        var request = new LevelExportRequest(input, null, new(), directory.Root, "level")
        {
            PreserveScene = preserveScene,
            Assembled = _ => { observed = true; cancellation.Cancel(); }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportLevelAsync(request, cancellation.Token));
        Assert.True(observed);
        Assert.Equal(original, await File.ReadAllBytesAsync(target, token));
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>A failed synchronous observer is not hidden and no output is published afterward.</summary>
    /// <param name="preserveScene">Whether the completed assembly is a native composed scene.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ObserverFailurePropagatesAndReleasesOwnedSource(bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory);
        var output = Path.Combine(directory.Root, "export");
        var expected = new InvalidOperationException("observer failed");
        var request = new LevelExportRequest(input, null, new(), output, "level")
        { PreserveScene = preserveScene, Assembled = _ => throw expected };

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            AweOperations.ExportLevelAsync(request, TestContext.Current.CancellationToken));
        Assert.Same(expected, actual);
        Assert.False(Directory.Exists(output));
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>A borrowed reader cannot silently substitute a different input path.</summary>
    /// <param name="preserveScene">Whether file output requests native scene preservation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MismatchedBorrowedSourceIsRejectedWithoutRetirement(bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory);
        var token = TestContext.Current.CancellationToken;
        using var source = OmSceneSource.Open(input, cancellationToken: token);
        var output = Path.Combine(directory.Root, "export");
        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.ExportLevelAsync(new(
            Path.Combine(directory.Root, "other.omt"), null, new(), output, "level", BorrowedSource: source)
        { PreserveScene = preserveScene }, token));
        Assert.False(Directory.Exists(output));
        using var cursor = source.OpenRead(source.Entries[0], token);
        Assert.NotEqual(-1, cursor.ReadByte());
    }

    /// <summary>Pre-cancellation wins before opening a nonexistent source or creating output.</summary>
    /// <param name="preserveScene">Whether file output requests native scene preservation.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreCancellationLeavesInputAndDestinationUntouched(bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportLevelAsync(
            new(Path.Combine(directory.Root, "missing.omt"), null, new(), directory.Root, "level")
            { PreserveScene = preserveScene }, canceled.Token));
        Assert.Equal(canceled.Token, error.CancellationToken);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Writes only the authored OMT fixture within the test-owned temporary directory.</summary>
    /// <param name="directory">The existing bounded cleanup owner.</param>
    /// <param name="bytes">Optional independently modified source bytes.</param>
    /// <returns>The exact source path used by the operation.</returns>
    private static async Task<string> WriteSourceAsync(ModelExportTestDirectory directory, byte[]? bytes = null)
    {
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "fixture.omt");
        await File.WriteAllBytesAsync(path, bytes ?? OmtNativePreviewAdmissionTests.Container([]), TestContext.Current.CancellationToken);
        return path;
    }
}
