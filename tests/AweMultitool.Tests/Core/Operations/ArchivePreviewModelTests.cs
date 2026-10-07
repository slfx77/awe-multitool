using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks Files model preparation at its portable operation boundary without opening a renderer or media player.</summary>
public sealed class ArchivePreviewModelTests
{
    /// <summary>GLB magic selects an owned model even when its prepared filename and image limits do not describe a model.</summary>
    /// <returns>Completion after model preparation and exclusive reopening of the caller's original input.</returns>
    [Fact]
    public async Task SniffedModelRetainsGeometryOriginalIdentityAndCallerOwnedInput()
    {
        var bytes = NativeGlbDdsFixture.Create(0);
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        const string label = "模型 Ω.glb";
        const string identity = "source-generation:7/archive:models.zip/entry:12";
        var request = new ArchivePreviewRequest(fixture.PreparedPath, 1, RejectMediaInspection,
            maximumImageBytes: 1, displayName: label, sourceIdentity: identity, maximumModelBytes: bytes.Length);

        var result = await AweOperations.PrepareArchivePreviewAsync(request, token);

        var model = Assert.IsType<ModelPreviewPreparation>(result.Model);
        var scene = Assert.IsType<ModelDocument>(model.SharedScene);
        Assert.Null(model.NativeUnsupportedReason);
        Assert.Equal(label, scene.Name);
        Assert.Equal(identity, scene.SourceIdentity);
        Assert.Equal(1, model.Triangles);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(3, primitive.Vertices.Count);
        Assert.Equal(Vector3.Zero, primitive.Vertices[0].Position);
        Assert.Equal(Vector3.UnitX, primitive.Vertices[1].Position);
        Assert.Equal(Vector3.UnitY, primitive.Vertices[2].Position);
        Assert.Equal(Enumerable.Range(0, 3), primitive.Indices);
        Assert.False(result.Wave);
        Assert.Null(result.Image);
        Assert.Null(result.MediaMetadata);
        Assert.Null(result.Mips);
        Assert.Null(result.Frames);
        Assert.Equal(SHA256.HashData(bytes), model.SourceGlbSha256.ToArray());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(fixture.PreparedPath, token));
        AssertReleased(fixture.PreparedPath, bytes.Length);

        // The returned scene and exact original export bytes are independent of the caller's materialized file.
        await File.WriteAllTextAsync(fixture.PreparedPath, "caller replaced the materialization", token);
        Assert.Equal(bytes, model.GetGlb(token).Glb);
        Assert.Equal(bytes, model.GetExportGlb(token).Glb);
        Assert.Same(scene, model.SharedScene);
        Assert.Equal(identity, scene.SourceIdentity);
    }

    /// <summary>Compressed and uncompressed same-name cabinet records retain their original occurrence identities through materialization.</summary>
    /// <returns>Completion after both owned model results remain usable beyond materialized-input retirement.</returns>
    [Fact]
    public async Task DuplicateNamesRetainDistinctSourceOccurrences()
    {
        var bytes = NativeGlbDdsFixture.Create(0);
        using var fixture = new CabinetFixture(("duplicate.glb", bytes, false), ("duplicate.glb", bytes, true));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        var firstEntry = catalog.Catalog[0];
        var secondEntry = catalog.Catalog[1];
        Assert.Equal(firstEntry.OriginalPath, secondEntry.OriginalPath);
        Assert.NotEqual(firstEntry.Reference, secondEntry.Reference);
        Assert.False(firstEntry.IsCompressed);
        Assert.True(secondEntry.IsCompressed);
        var fixtureJson = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        var firstIdentity = JsonSerializer.Serialize(firstEntry.Reference, fixtureJson);
        var secondIdentity = JsonSerializer.Serialize(secondEntry.Reference, fixtureJson);
        await using var firstInput = await ArchiveEntryMaterialization.CreateAsync(catalog, firstEntry.Reference, token);
        await using var secondInput = await ArchiveEntryMaterialization.CreateAsync(catalog, secondEntry.Reference, token);
        Assert.NotEqual(firstInput.FilePath, secondInput.FilePath);
        var first = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(firstInput.FilePath, 1,
            RejectMediaInspection, displayName: firstEntry.OriginalPath, sourceIdentity: firstIdentity), token);
        var second = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(secondInput.FilePath, 1,
            RejectMediaInspection, displayName: secondEntry.OriginalPath, sourceIdentity: secondIdentity), token);

        var firstModel = Assert.IsType<ModelPreviewPreparation>(first.Model);
        var secondModel = Assert.IsType<ModelPreviewPreparation>(second.Model);
        var firstScene = Assert.IsType<ModelDocument>(firstModel.SharedScene);
        var secondScene = Assert.IsType<ModelDocument>(secondModel.SharedScene);
        Assert.Equal("duplicate.glb", firstScene.Name);
        Assert.Equal("duplicate.glb", secondScene.Name);
        Assert.Equal(firstIdentity, firstScene.SourceIdentity);
        Assert.Equal(secondIdentity, secondScene.SourceIdentity);
        Assert.NotSame(firstScene, secondScene);
        Assert.Equal(firstModel.SourceGlbSha256.ToArray(), secondModel.SourceGlbSha256.ToArray());
        AssertReleased(firstInput.FilePath, bytes.Length);
        AssertReleased(secondInput.FilePath, bytes.Length);
        await firstInput.DisposeAsync();
        await secondInput.DisposeAsync();
        Assert.False(File.Exists(firstInput.FilePath));
        Assert.False(File.Exists(secondInput.FilePath));
        Assert.Equal(bytes, firstModel.GetGlb(token).Glb);
        Assert.Equal(bytes, secondModel.GetGlb(token).Glb);
    }

    /// <summary>Recognized but malformed GLB framing or JSON fails instead of reaching unrelated platform media admission.</summary>
    /// <param name="damage">Zero truncates the header, one corrupts its length, and two corrupts the JSON chunk.</param>
    /// <returns>Completion after failure and immediate source-handle retirement.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task MalformedGlbDoesNotFallThroughToMedia(int damage)
    {
        var bytes = NativeGlbDdsFixture.Create(0);
        if (damage == 0) bytes = bytes[..11];
        else if (damage == 1) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), checked((uint)bytes.Length + 1));
        else bytes[20] = (byte)'!';
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, RejectMediaInspection), token));

        AssertReleased(fixture.PreparedPath, bytes.Length);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(fixture.PreparedPath, token));
    }

    /// <summary>Unsupported authored DDS interpretation retains its explicit model diagnostic and original bytes without using a PNG or media fallback.</summary>
    /// <returns>Completion after the original model has been retained for the consumer's capability reporting.</returns>
    [Fact]
    public async Task UnsupportedAuthoredFeatureRetainsModelAndReason()
    {
        // The fixture declares typeless BC7 as the preferred texture and includes a distinct valid PNG fallback.
        var bytes = NativeGlbDdsFixture.Create(97);
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        var result = await AweOperations.PrepareArchivePreviewAsync(new ArchivePreviewRequest(fixture.PreparedPath, 1,
            RejectMediaInspection, displayName: "unsupported authored image", sourceIdentity: "entry:unsupported"), token);

        var model = Assert.IsType<ModelPreviewPreparation>(result.Model);
        Assert.Null(model.SharedScene);
        Assert.False(string.IsNullOrWhiteSpace(model.NativeUnsupportedReason));
        Assert.Null(result.MediaMetadata);
        Assert.Null(result.Image);
        Assert.Equal(bytes, model.GetGlb(token).Glb);
        Assert.Equal(bytes, model.GetExportGlb(token).Glb);
        AssertReleased(fixture.PreparedPath, bytes.Length);
    }

    /// <summary>Model previews cannot be reinterpreted as image-frame or authored DDS-level requests.</summary>
    /// <param name="mipLevel">The selected mip level.</param><param name="frameIndex">The selected image frame.</param>
    /// <returns>Completion after rejecting the incompatible request without media fallback or retained input handles.</returns>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public async Task ModelRejectsImageSelectors(int mipLevel, int frameIndex)
    {
        var bytes = NativeGlbDdsFixture.Create(0);
        using var fixture = new ArchivePreviewFileFixture(bytes);
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<NotSupportedException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, RejectMediaInspection,
                mipLevel: mipLevel, frameIndex: frameIndex), token));
        AssertReleased(fixture.PreparedPath, bytes.Length);
    }

    /// <summary>Default and smaller caller budgets reject a sparse oversized source at encoded admission, before model import.</summary>
    /// <param name="requestedLimit">The caller policy; null retains the default and a larger value cannot bypass Shared admission.</param>
    /// <returns>Completion of byte-limit rejection without retaining a source-sized test payload.</returns>
    [Theory]
    [InlineData(1024L)]
    [InlineData(null)]
    [InlineData(long.MaxValue)]
    public async Task OversizedModelFailsEncodedAdmission(long? requestedLimit)
    {
        var limit = Math.Min(requestedLimit ?? long.MaxValue, 256L * 1024 * 1024);
        var length = limit + 1;
        var prefix = new byte[12];
        "glTF"u8.CopyTo(prefix);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(8), checked((uint)length));
        using var fixture = new ArchivePreviewFileFixture(prefix, length);
        var request = requestedLimit is { } policy
            ? new ArchivePreviewRequest(fixture.PreparedPath, 1, RejectMediaInspection, maximumModelBytes: policy)
            : new ArchivePreviewRequest(fixture.PreparedPath, 1, RejectMediaInspection);
        var token = TestContext.Current.CancellationToken;

        var failure = await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.PrepareArchivePreviewAsync(request, token));

        Assert.Equal("GLB preview exceeds its encoded byte limit.", failure.Message);
        AssertReleased(fixture.PreparedPath, length);
    }

    /// <summary>Pre-cancellation prevents publication and retains the original caller token and file ownership.</summary>
    /// <returns>Completion after the canceled operation has drained.</returns>
    [Fact]
    public async Task CanceledModelDoesNotPublishOrRetainSource()
    {
        var bytes = NativeGlbDdsFixture.Create(0);
        using var fixture = new ArchivePreviewFileFixture(bytes);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.PrepareArchivePreviewAsync(
            new ArchivePreviewRequest(fixture.PreparedPath, 1, RejectMediaInspection), canceled.Token));

        Assert.Equal(canceled.Token, failure.CancellationToken);
        AssertReleased(fixture.PreparedPath, bytes.Length);
    }

    /// <summary>Model byte budgets must be positive before any prepared input is opened.</summary>
    /// <param name="limit">An invalid model-specific byte ceiling.</param>
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void RequestRejectsNonpositiveModelLimit(long limit)
    {
        var failure = Assert.Throws<ArgumentOutOfRangeException>(() => new ArchivePreviewRequest(
            "not-opened.glb", 1, maximumModelBytes: limit));
        Assert.Equal("maximumModelBytes", failure.ParamName);
    }

    /// <summary>Mixed-case original GLB suffixes share the existing model visibility-filter category.</summary>
    [Fact]
    public void OriginalGlbNameUsesModelKindHint()
    {
        Assert.Equal("Model", ArchiveAssetTypeHints.GetKindId("nested/模型.GlB"));
        Assert.Equal("Other", ArchiveAssetTypeHints.GetKindId("temporary-materialization.bin"));
    }

    /// <summary>Fails deterministically if a recognized GLB is accidentally routed to audio/video admission.</summary>
    /// <param name="path">Unexpected borrowed path.</param><param name="cancellationToken">Unexpected media lifetime.</param>
    /// <returns>No metadata; invocation fails the calling test.</returns>
    private static Task<MediaFileMetadata> RejectMediaInspection(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("A recognized GLB must not invoke native media inspection: " + path);
    }

    /// <summary>Requires exact source length and immediate exclusive reopening after any operation result.</summary>
    /// <param name="path">The fixture's exact owned prepared path.</param><param name="length">Expected unchanged logical extent.</param>
    private static void AssertReleased(string path, long length)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(length, input.Length);
    }
}
