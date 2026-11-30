using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks recovered Shape geometry and original-range ownership without opening a renderer.</summary>
public sealed class CarvedShapePreviewOperationTests
{
    /// <summary>Missing material links retain the authored triangle and UVs through the existing presentation conversion.</summary>
    /// <param name="materialId">An unresolved database material identity or an absent material link.</param>
    /// <returns>Completion after checking independent geometry and unchanged source bytes.</returns>
    [Theory]
    [InlineData(73)]
    [InlineData(-1)]
    public async Task TriangleRetainsGeometryWithoutMaterialCompanions(int materialId)
    {
        using var directory = new ModelExportTestDirectory();
        var shape = Triangle(materialId);
        var path = await WriteSourceAsync(directory.Root, shape);
        using var source = File.OpenRead(path);
        source.Position = 7;
        const string identity = "original scan:Ω/occurrence:4";
        var asset = Asset(shape.Length);

        var scene = await AweOperations.PrepareCarvedShapeAsync(
            new CarvedShapePreviewRequest(source.SafeFileHandle, asset, identity), TestContext.Current.CancellationToken);

        Assert.Equal(asset.SuggestedName, scene.Name);
        Assert.Equal("OMT recovery", scene.SourceFormat);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture,
            $"{identity}\0recovered-shape:{asset.Offset}:{asset.Length}"), scene.SourceIdentity);
        using var metadata = JsonDocument.Parse(scene.ExtrasJson!);
        var evidence = metadata.RootElement.GetProperty("aweRecoveredShape");
        Assert.Equal(identity, evidence.GetProperty("sourceIdentity").GetString());
        Assert.Equal(128, evidence.GetProperty("offset").GetInt32());
        Assert.Equal(shape.Length, evidence.GetProperty("length").GetInt32());
        Assert.Equal(nameof(CarvedOrigin.UnreferencedGap), evidence.GetProperty("origin").GetString());
        Assert.Equal("unresolved-companions", evidence.GetProperty("materialPolicy").GetString());
        Assert.Equal(materialId, Assert.Single(evidence.GetProperty("materialChunkIds").EnumerateArray()).GetInt32());
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(Enumerable.Range(0, 3), primitive.Indices);
        Vector3[] positions = [new(0, 0, -2), new(2, 0, -2), new(0, 3, -2)];
        Vector2[] coordinates = [new(0, .75f), new(.25f, .5f), new(.5f, .25f)];
        Assert.Equal(positions, primitive.Vertices.Select(vertex => vertex.Position));
        Assert.Equal(coordinates, primitive.Vertices.Select(vertex => vertex.TexCoord));
        Assert.All(primitive.Vertices, vertex =>
        {
            Assert.Equal(Vector3.UnitZ, vertex.Normal);
            Assert.Equal(Vector4.One, vertex.Color);
        });
        var material = Assert.Single(scene.Materials);
        Assert.Null(material.Texture);
        Assert.True(material.DoubleSided);
        Assert.False(material.Unlit);
        Assert.Empty(scene.Images);
        Assert.Empty(scene.Samplers);
        Assert.Empty(scene.Animations);
        Assert.Empty(scene.Skins);
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
        Assert.Equal(StreamingOmtCarverFixture.Container([(128, shape, false)]),
            await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(directory.Root));
        Assert.Empty(Directory.GetDirectories(directory.Root));
    }

    /// <summary>A real scanned occurrence previews and exports from the original handle after pathname replacement.</summary>
    /// <returns>Completion after independent native geometry and exact raw export checks.</returns>
    [Fact]
    public async Task ScannedShapeRetainsOriginalHandleAndRawExportAfterPathReplacement()
    {
        using var directory = new ModelExportTestDirectory();
        var shape = Triangle(73);
        var path = await WriteSourceAsync(directory.Root, shape);
        await using var scan = await AweOperations.ScanCarvedAsync(new CarveScanRequest(path),
            TestContext.Current.CancellationToken);
        Assert.Empty(scan.Failures);
        var source = Assert.Single(scan.Sources);
        var asset = Assert.Single(source.Assets);
        Assert.Equal(CarvedKind.Shape, asset.Kind);
        Assert.Equal(128, asset.Offset);
        Assert.Equal(shape.Length, asset.Length);
        File.Move(path, Path.Combine(directory.Root, "original.omt"));
        await File.WriteAllBytesAsync(path, "unrelated replacement"u8.ToArray(), TestContext.Current.CancellationToken);

        var scene = await AweOperations.PrepareCarvedShapeAsync(
            new CarvedShapePreviewRequest(source.SourceHandle, asset, path), TestContext.Current.CancellationToken);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(new Vector3(2, 0, -2), primitive.Vertices[1].Position);
        var output = Path.Combine(directory.Root, "output");
        Assert.True(await AweOperations.ExportCarvedAsync(new CarvedAssetExportRequest(source.SourceHandle, asset, output),
            TestContext.Current.CancellationToken));

        Assert.Equal(".bin", asset.Extension);
        Assert.Equal(shape, await File.ReadAllBytesAsync(Path.Combine(output, asset.SuggestedName + ".bin"),
            TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(output));
        Assert.False(source.SourceHandle.IsClosed);
        await scan.DisposeAsync();
        Assert.True(source.SourceHandle.IsClosed);
        Assert.Equal(new Vector3(2, 0, -2), primitive.Vertices[1].Position);
    }

    /// <summary>Wrong kinds, truncated ranges and unsupported revisions fail without advancing or closing the scan.</summary>
    /// <returns>Completion after checking each preview-only refusal and successful raw-byte publication.</returns>
    [Fact]
    public async Task InvalidKindsExtentsAndRevisionPreserveSourceAndRawExport()
    {
        using var directory = new ModelExportTestDirectory();
        var shape = Triangle(-1);
        var path = await WriteSourceAsync(directory.Root, shape);
        using var source = File.OpenRead(path);
        source.Position = 7;
        var request = new CarvedShapePreviewRequest(source.SafeFileHandle, Asset(shape.Length), path);
        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.PrepareCarvedShapeAsync(
            request with { Asset = request.Asset with { Kind = CarvedKind.Canvas } }, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareCarvedShapeAsync(
            request with { Asset = request.Asset with { Length = shape.Length - 1 } }, TestContext.Current.CancellationToken));
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);

        BinaryPrimitives.WriteInt32BigEndian(shape.AsSpan(4), 3);
        var unsupportedPath = Path.Combine(directory.Root, "unsupported.omt");
        await File.WriteAllBytesAsync(unsupportedPath, StreamingOmtCarverFixture.Container([(128, shape, false)]),
            TestContext.Current.CancellationToken);
        using var unsupported = File.OpenRead(unsupportedPath);
        unsupported.Position = 7;
        var unsupportedRequest = new CarvedShapePreviewRequest(unsupported.SafeFileHandle, Asset(shape.Length), unsupportedPath);
        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareCarvedShapeAsync(unsupportedRequest,
            TestContext.Current.CancellationToken));
        Assert.Equal(7, unsupported.Position);
        Assert.False(unsupported.SafeFileHandle.IsClosed);
        var output = Path.Combine(directory.Root, "raw");
        Assert.True(await AweOperations.ExportCarvedAsync(new CarvedAssetExportRequest(unsupported.SafeFileHandle,
            unsupportedRequest.Asset, output), TestContext.Current.CancellationToken));
        Assert.Equal(shape, await File.ReadAllBytesAsync(Path.Combine(output, unsupportedRequest.Asset.SuggestedName + ".bin"),
            TestContext.Current.CancellationToken));
    }

    /// <summary>The encoded-byte ceiling rejects a false large extent before touching the small original source.</summary>
    /// <returns>Completion after explicit policy rejection without creating any preview output.</returns>
    [Fact]
    public async Task EncodedLimitPrecedesRangeAdmissionAndRetainsTheHandle()
    {
        using var directory = new ModelExportTestDirectory();
        var path = await WriteSourceAsync(directory.Root, Triangle(-1));
        using var source = File.OpenRead(path);
        source.Position = 7;
        var error = await Assert.ThrowsAsync<LocalizedPreviewException>(() => AweOperations.PrepareCarvedShapeAsync(
            new CarvedShapePreviewRequest(source.SafeFileHandle, Asset(OmShapeFile.MaximumSourceBytes + 1), path),
            TestContext.Current.CancellationToken));
        Assert.Equal("Recovery.Preview.ShapeLimit", error.ResourceKey);
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
        Assert.Single(Directory.GetFiles(directory.Root));
        Assert.Empty(Directory.GetDirectories(directory.Root));
    }

    /// <summary>Pre-cancellation preserves the original request token and permits a later preview on the same source.</summary>
    /// <returns>Completion after cancellation and a successful retry with independent scene ownership.</returns>
    [Fact]
    public async Task CancellationDoesNotRetireTheSourceOrPreventRetry()
    {
        using var directory = new ModelExportTestDirectory();
        var shape = Triangle(-1);
        var path = await WriteSourceAsync(directory.Root, shape);
        using var source = File.OpenRead(path);
        source.Position = 7;
        var request = new CarvedShapePreviewRequest(source.SafeFileHandle, Asset(shape.Length), path);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.PrepareCarvedShapeAsync(request, canceled.Token));
        Assert.Equal(canceled.Token, error.CancellationToken);
        Assert.Equal(7, source.Position);
        Assert.False(source.SafeFileHandle.IsClosed);
        var scene = await AweOperations.PrepareCarvedShapeAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(3, Assert.Single(Assert.Single(scene.Meshes).Primitives).Vertices.Count);
    }

    /// <summary>Authors a strict revision-two triangle with finite normals, distinct UVs and an optional material link.</summary>
    /// <param name="materialId">The unresolved chunk identity, or negative for an absent link.</param>
    /// <returns>The exact consumed shape bytes, independent of production serializers.</returns>
    private static byte[] Triangle(int materialId)
    {
        var tail = materialId >= 0 ? 184 : 174;
        var bytes = new byte[tail + 20];
        "3DSP"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(46), 3);
        Vector3[] vertices = [new(0, 0, 2), new(2, 0, 2), new(0, 3, 2)];
        for (var index = 0; index < vertices.Length; index++)
        {
            var offset = 50 + index * 12;
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset), vertices[index].X);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset + 4), vertices[index].Y);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset + 8), vertices[index].Z);
        }
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(86), 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(90), 1);
        BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(110), 3);
        for (var index = 0; index < 3; index++)
        {
            var offset = 112 + index * 16;
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset), index);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset + 4), index / 4f);
            BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset + 8), -(index + 1) / 4f);
        }
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(168), -1);
        if (materialId >= 0)
        {
            BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(172), 1);
            BinaryPrimitives.WriteInt16BigEndian(bytes.AsSpan(174), 1);
            "3DMa"u8.CopyTo(bytes.AsSpan(176));
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(180), materialId);
        }
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(tail + 4), 1);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(tail + 16), -1);
        return bytes;
    }

    /// <summary>Writes the independently authored shape inside unrelated container bytes at offset 128.</summary>
    /// <param name="root">The isolated directory owned by this test.</param>
    /// <param name="shape">The exact shape payload.</param>
    /// <returns>The pathname used only to acquire the original retained handle.</returns>
    private static async Task<string> WriteSourceAsync(string root, byte[] shape)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "shape.omt");
        await File.WriteAllBytesAsync(path, StreamingOmtCarverFixture.Container([(128, shape, false)]),
            TestContext.Current.CancellationToken);
        return path;
    }

    /// <summary>Captures the independent source occurrence without adding directory identities or acquiring ownership.</summary>
    /// <param name="length">The exact or deliberately invalid declared shape extent.</param>
    /// <returns>The recovered Shape at the fixture offset.</returns>
    private static CarvedAsset Asset(int length) => new()
    {
        Kind = CarvedKind.Shape,
        Origin = CarvedOrigin.UnreferencedGap,
        Offset = 128,
        Length = length,
        Description = "authored recovered triangle"
    };
}
