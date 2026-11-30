using System.Buffers.Binary;
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks deferred raw GLB copying through the registered operation without interpreting opaque source payloads.</summary>
public sealed class ModelRawGlbExportTests
{
    /// <summary>Raw exports preserve the legacy header-only admission rule and exact bytes across multiple bounded copy requests.</summary>
    /// <param name="bodyLength">Opaque body size, including empty, unaligned and moderately large source files.</param>
    /// <returns>Completion after the registered operation publishes and releases its source and destination.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(16 * 1024 * 1024 + 7)]
    public async Task DeferredCopyPreservesOpaquePayloadAndZeroTriangleCount(int bodyLength)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var source = Path.Combine(directory.Root, "opaque.glb");
        var expectedHash = WriteOpaqueGlb(source, bodyLength, token);
        var output = Path.Combine(directory.Root, "export");
        var request = Request(source, output, "copied");

        var result = await AweOperations.ExportModelAsync(request, token);

        var destination = Path.Combine(output, "copied.glb");
        Assert.Equal(destination, result.OutputPath);
        Assert.Equal(0, result.Triangles);
        Assert.Equal(12L + bodyLength, new FileInfo(destination).Length);
        Assert.Equal(expectedHash, ReadHash(destination));
        Assert.Equal(expectedHash, ReadHash(source));
        Assert.Equal([destination], Directory.GetFiles(output));
        AssertReleased(source);
        AssertReleased(destination);
    }

    /// <summary>A preexisting destination remains unchanged unless replacement was explicitly permitted.</summary>
    /// <param name="overwrite">Whether the atomic publisher may replace the existing output.</param>
    /// <returns>Completion after success or failure has retired all temporary output and source handles.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingDestinationHonorsOverwriteAndRetiresSource(bool overwrite)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var source = Path.Combine(directory.Root, "source.glb");
        var expectedHash = WriteOpaqueGlb(source, 73, token);
        var output = Path.Combine(directory.Root, "export");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, "copied.glb");
        byte[] previous = [9, 7, 5, 3, 1];
        await File.WriteAllBytesAsync(destination, previous, token);
        var request = Request(source, output, "copied", overwrite);

        if (overwrite)
        {
            var result = await AweOperations.ExportModelAsync(request, token);
            Assert.Equal(destination, result.OutputPath);
            Assert.Equal(0, result.Triangles);
            Assert.Equal(expectedHash, ReadHash(destination));
        }
        else
        {
            await Assert.ThrowsAsync<IOException>(() => AweOperations.ExportModelAsync(request, token));
            Assert.Equal(previous, await File.ReadAllBytesAsync(destination, token));
        }

        Assert.Equal(expectedHash, ReadHash(source));
        Assert.Equal([destination], Directory.GetFiles(output));
        AssertReleased(source);
        AssertReleased(destination);
    }

    /// <summary>Exporting back to the source supports atomic replacement while refusal preserves the original file.</summary>
    /// <param name="overwrite">Whether publication may replace the currently open input path.</param>
    /// <returns>Completion after the same-path operation and all owned handles have settled.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SamePathCopyHonorsOverwriteWithoutTruncatingInput(bool overwrite)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var source = Path.Combine(directory.Root, "same.glb");
        var expectedHash = WriteOpaqueGlb(source, 131_077, token);
        var request = Request(source, directory.Root, "same", overwrite);

        if (overwrite)
        {
            var result = await AweOperations.ExportModelAsync(request, token);
            Assert.Equal(source, result.OutputPath);
            Assert.Equal(0, result.Triangles);
        }
        else
            await Assert.ThrowsAsync<IOException>(() => AweOperations.ExportModelAsync(request, token));

        Assert.Equal(131_089L, new FileInfo(source).Length);
        Assert.Equal(expectedHash, ReadHash(source));
        Assert.Equal([source], Directory.GetFiles(directory.Root));
        AssertReleased(source);
    }

    /// <summary>Malformed source headers fail before creating the requested destination tree.</summary>
    /// <param name="defect">One isolated violation of the existing magic, revision or whole-file length contract.</param>
    /// <returns>Completion after rejection and release of the source handle.</returns>
    [Theory]
    [InlineData("empty")]
    [InlineData("short")]
    [InlineData("magic")]
    [InlineData("version")]
    [InlineData("short-declaration")]
    [InlineData("long-declaration")]
    public async Task InvalidHeaderRejectsBeforeCreatingOutput(string defect)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var source = Path.Combine(directory.Root, "invalid.glb");
        WriteOpaqueGlb(source, 19, token);
        var bytes = await File.ReadAllBytesAsync(source, token);
        switch (defect)
        {
            case "empty": bytes = []; break;
            case "short": bytes = bytes[..11]; break;
            case "magic": bytes[0] = 0; break;
            case "version": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 1); break;
            case "short-declaration": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 30); break;
            case "long-declaration": BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 32); break;
            default: throw new ArgumentOutOfRangeException(nameof(defect));
        }
        await File.WriteAllBytesAsync(source, bytes, token);
        var output = Path.Combine(directory.Root, "not-created", "export");

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            AweOperations.ExportModelAsync(Request(source, output, "copy"), token));

        Assert.Equal("invalid.glb is not a valid glTF 2 binary.", failure.Message);
        Assert.False(Directory.Exists(Path.GetDirectoryName(output)));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(source, token));
        Assert.Equal([source], Directory.GetFiles(directory.Root));
        AssertReleased(source);
    }

    /// <summary>Captures the deferred raw-copy request used by selected and batch callers.</summary>
    /// <param name="source">The immutable source path for this operation.</param>
    /// <param name="output">Destination directory, which may be absent.</param>
    /// <param name="stem">The unchanged output filename stem.</param>
    /// <param name="overwrite">Whether replacement of an existing output is allowed.</param>
    /// <returns>A request which explicitly skips native scene preparation.</returns>
    private static ModelExportRequest Request(string source, string output, string stem, bool overwrite = true) =>
        new(new ModelPreviewRequest(ModelSource.Glb, source, "opaque source", PrepareNativeGlb: false),
            null, output, stem)
        { Overwrite = overwrite };

    /// <summary>Writes a valid legacy header and deterministic opaque body with a fixed-size fixture buffer.</summary>
    /// <param name="path">The unique test-owned source path.</param>
    /// <param name="bodyLength">Number of deliberately uninterpreted bytes following the header.</param>
    /// <param name="token">Cancels preparation between bounded writes.</param>
    /// <returns>The SHA-256 of every byte actually written, independently of later file reads.</returns>
    private static byte[] WriteOpaqueGlb(string path, int bodyLength, CancellationToken token)
    {
        using var source = File.Create(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x46546c67);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], checked((uint)(12 + bodyLength)));
        source.Write(header);
        hash.AppendData(header);
        var chunk = new byte[64 * 1024];
        for (var index = 0; index < chunk.Length; index++) chunk[index] = unchecked((byte)(index * 29 + 17));
        for (var offset = 0; offset < bodyLength;)
        {
            token.ThrowIfCancellationRequested();
            var count = Math.Min(chunk.Length, bodyLength - offset);
            source.Write(chunk, 0, count);
            hash.AppendData(chunk.AsSpan(0, count));
            offset += count;
        }
        return hash.GetHashAndReset();
    }

    /// <summary>Hashes a completed file without allocating an array proportional to its payload.</summary>
    /// <param name="path">The test-owned source or committed destination.</param>
    /// <returns>The complete file's SHA-256.</returns>
    private static byte[] ReadHash(string path)
    {
        using var source = File.OpenRead(path);
        return SHA256.HashData(source);
    }

    /// <summary>Checks that operation completion released all readers and writers of the named file.</summary>
    /// <param name="path">The unique test-owned input or output path.</param>
    private static void AssertReleased(string path)
    {
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }
}
