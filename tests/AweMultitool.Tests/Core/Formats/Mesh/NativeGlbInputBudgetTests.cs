using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Media.IO;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks native file admission before allocation and the retained bytes used for thumbnail identity and export.</summary>
public sealed class NativeGlbInputBudgetTests
{
    /// <summary>Native previews and thumbnails reject oversized file lengths without retaining the declared payload.</summary>
    /// <param name="thumbnail">Whether preparation passes through the thumbnail entry point.</param>
    /// <param name="requestedNative">The caller's preference, which thumbnails override to require native preparation.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void NativePreparationRejectsOversizedFilesBeforeRetainingPayload(bool thumbnail, bool requestedNative)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "oversized.glb");
        var length = (long)new SceneGlbImportLimits().MaximumInputBytes + 1;
        using (var source = File.Create(path))
        {
            // Only the header is written; the logical tail requires no large test-side byte array.
            source.SetLength(length);
            Span<byte> header = stackalloc byte[12];
            BinaryPrimitives.WriteUInt32LittleEndian(header, 0x46546c67);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 2);
            BinaryPrimitives.WriteUInt32LittleEndian(header[8..], checked((uint)length));
            source.Write(header);
        }
        var request = new ModelPreviewRequest(ModelSource.Glb, path, "oversized", PrepareNativeGlb: requestedNative);
        var token = TestContext.Current.CancellationToken;
        Action prepare = thumbnail
            ? () => ModelPreviewBuilder.PrepareThumbnail(request, null, token)
            : () => ModelPreviewBuilder.Prepare(request, cancellationToken: token);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var failure = Record.Exception(prepare);
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal("GLB input exceeds its byte limit.", Assert.IsType<InvalidDataException>(failure).Message);
        Assert.InRange(allocatedBytes, 0L, 16L * 1024 * 1024);
        // Rejection also relinquishes the read handle, including the thumbnail's fingerprint lifetime.
        using var released = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(length, released.Length);
    }

    /// <summary>The thumbnail digest records the exact read, and replacing its source cannot alter native or fallback export bytes.</summary>
    /// <param name="unsupportedExtension">Whether a required unknown extension forces an explicit native fallback.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThumbnailRetainsExactReadIdentityAndExportAfterSourceReplacement(bool unsupportedExtension)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "model's Ω.glb");
        var original = Fixture(unsupportedExtension);
        File.WriteAllBytes(path, original);
        var token = TestContext.Current.CancellationToken;
        using var expectedReads = new SourceReadFingerprint(token);
        expectedReads.Record(Path.GetFullPath(path), original);
        var expectedHash = expectedReads.Complete();
        Assert.NotNull(expectedHash);

        var request = new ModelPreviewRequest(ModelSource.Glb, path, "retained triangle", PrepareNativeGlb: false);
        var thumbnail = ModelPreviewBuilder.PrepareThumbnail(request, null, token);
        var prepared = thumbnail.Model;
        if (unsupportedExtension)
        {
            Assert.Null(prepared.SharedScene);
            Assert.Contains("MULTITOOL_unknown_required", prepared.NativeUnsupportedReason!, StringComparison.Ordinal);
        }
        else
        {
            Assert.NotNull(prepared.SharedScene);
            Assert.Null(prepared.NativeUnsupportedReason);
            Assert.Equal(1, prepared.Triangles);
        }

        File.WriteAllText(path, "replaced after thumbnail preparation");

        Assert.Equal(expectedHash, thumbnail.ContentHash);
        Assert.Equal(SHA256.HashData(original), prepared.SourceGlbSha256.ToArray());
        Assert.Equal(original, prepared.GetGlb(token).Glb);
        Assert.Equal(original, prepared.GetExportGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Loads one retained legacy triangle, optionally adding an unknown required extension without changing binary data.</summary>
    /// <param name="unsupportedExtension">Whether to exercise explicit native fallback rather than ordinary import.</param>
    /// <returns>A small, valid GLB container with its original binary views and padding.</returns>
    private static byte[] Fixture(bool unsupportedExtension)
    {
        const string filename = "00cbc848f8267177b9fec0475d9817f3a86a52b10398bff4d0aa78e35f490214.glb";
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "LegacyGltf", filename));
        if (!unsupportedExtension) return bytes;
        var previousLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12)));
        var json = JsonNode.Parse(Encoding.UTF8.GetString(bytes, 20, previousLength))!.AsObject();
        json["extensionsUsed"]!.AsArray().Add((JsonNode)JsonValue.Create("MULTITOOL_unknown_required")!);
        json["extensionsRequired"] = new JsonArray(JsonValue.Create("MULTITOOL_unknown_required"));
        json["extensions"] = new JsonObject { ["MULTITOOL_unknown_required"] = new JsonObject() };
        var encoded = Encoding.UTF8.GetBytes(json.ToJsonString());
        var alignedLength = (encoded.Length + 3) & ~3;
        var result = new byte[bytes.Length - previousLength + alignedLength];
        bytes.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), (uint)alignedLength);
        encoded.CopyTo(result.AsSpan(20));
        result.AsSpan(20 + encoded.Length, alignedLength - encoded.Length).Fill(0x20);
        bytes.AsSpan(20 + previousLength).CopyTo(result.AsSpan(20 + alignedLength));
        return result;
    }
}
