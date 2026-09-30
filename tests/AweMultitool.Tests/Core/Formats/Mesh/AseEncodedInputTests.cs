// SPDX-License-Identifier: 0BSD

using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks actual ASE interpretation and encoded companion ownership through the shared bounded input reader.</summary>
public sealed class AseEncodedInputTests
{
    /// <summary>Sequential primary input preserves geometry, same-read provenance, native detail and exact archive occurrence identity.</summary>
    /// <param name="detail">Whether the reader retains only interpreted metadata or the complete original encoded source.</param>
    [Theory]
    [InlineData(ModelNativeDetail.Metadata)]
    [InlineData(ModelNativeDetail.Full)]
    public async Task ForwardOnlyInputPreservesTheActualReaderDocument(ModelNativeDetail detail)
    {
        var token = TestContext.Current.CancellationToken;
        var text = AseSourceAppearanceFixture.Ase(textured: true, bitmap: "paint.png") +
            "\n*COMMENT \"encoded source, first field\"\n" + new string(' ', 32 * 1024) +
            "\n*COMMENT \"encoded source, second field\"\n" + new string(' ', 32 * 1024);
        var bytes = Encoding.UTF8.GetBytes("\uFEFF" + text);
        var unmarkedBytes = Encoding.UTF8.GetBytes(text);
        byte[] imageBytes = [137, 80, 78, 71, 13, 10, 26, 10, 7, 9];
        await using var source = new AseSourceAppearanceFixture();
        var entry = source.Add("models/__encoded_input__.ase", bytes, "archive:3");
        var duplicate = source.Add(entry.Reference.Path, unmarkedBytes, "archive:7");
        var companion = source.Add("models/paint.png", imageBytes, "archive:11");
        var item = new ModelSourceItem(source, entry);
        var otherItem = new ModelSourceItem(source, duplicate);
        using var seekable = new MemoryStream(bytes, writable: false);
        await using var sequential = new ForwardOnlyModelTestStream(bytes);
        await using var otherInput = new ForwardOnlyModelTestStream(unmarkedBytes);
        await using var expectedCache = new AseModelReadCache();
        await using var cache = new AseModelReadCache();
        await using var otherCache = new AseModelReadCache();
        var reader = new AseModelSourceReader();

        var expected = reader.Read(item, new ModelReadContext(item, seekable, expectedCache, detail,
            purpose: ModelReadPurpose.Inspection), token);
        var actual = reader.Read(item, new ModelReadContext(item, sequential, cache, detail,
            purpose: ModelReadPurpose.Inspection), token);
        var other = reader.Read(otherItem, new ModelReadContext(otherItem, otherInput, otherCache, detail,
            purpose: ModelReadPurpose.Inspection), token);

        Assert.True(seekable.CanRead);
        Assert.Equal(bytes.Length, seekable.Position);
        Assert.False(sequential.Disposed);
        Assert.False(otherInput.Disposed);
        Assert.Equal(bytes.Length, sequential.BytesRead);
        Assert.Equal(unmarkedBytes.Length, otherInput.BytesRead);
        Assert.False(source.Disposed);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), actual.Document.SourceProvenance!.Sha256);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(unmarkedBytes)), other.Document.SourceProvenance!.Sha256);
        Assert.NotEqual(actual.Document.SourceProvenance.Sha256, other.Document.SourceProvenance.Sha256);
        Assert.Equal(entry.Reference.Path, actual.Document.SourceProvenance.RelativePath);
        Assert.Equal(entry.Reference, actual.Coverage.Source);
        Assert.Equal(duplicate.Reference, other.Coverage.Source);
        Assert.Equal(entry.Reference.ToString(), actual.Document.SourceIdentity);
        Assert.Equal(duplicate.Reference.ToString(), other.Document.SourceIdentity);
        Assert.NotEqual(actual.Document.SourceIdentity, other.Document.SourceIdentity);
        var expectedPrimitive = Assert.Single(Assert.Single(expected.Document.Meshes).Primitives);
        var actualPrimitive = Assert.Single(Assert.Single(actual.Document.Meshes).Primitives);
        Assert.Equal(expectedPrimitive.Vertices, actualPrimitive.Vertices);
        Assert.Equal(expectedPrimitive.Indices, actualPrimitive.Indices);
        Assert.Equal(expectedPrimitive.PointIndices!.Values, actualPrimitive.PointIndices!.Values);
        Assert.Equal(expected.Coverage.TotalCount, actual.Coverage.TotalCount);
        Assert.Equal(expected.Coverage.TypedCount, actual.Coverage.TypedCount);
        Assert.Equal(expected.Coverage.DroppedCount, actual.Coverage.DroppedCount);
        Assert.Equal(expected.Document.NativeStates.Select(state => state.PayloadJson),
            actual.Document.NativeStates.Select(state => state.PayloadJson));
        var image = Assert.Single(actual.Document.Images);
        Assert.Equal(imageBytes, image.Source!.Original!.CopyContent());
        Assert.Equal(companion.Reference, image.Source.Location!.AssetReference);
        Assert.Equal(3, source.Opened.Count);
        Assert.All(source.Opened, opened =>
        {
            Assert.Equal(companion.Reference, opened.Reference);
            Assert.False(opened.Stream.CanRead);
        });
        if (detail == ModelNativeDetail.Full)
        {
            var raw = Assert.Single(actual.Document.NativeStates, state => state.Kind == "awt.ase.raw");
            Assert.Equal(bytes, raw.CopyRawContent());
            Assert.Equal(entry.Reference, raw.SourceLocation!.AssetReference);
            var otherRaw = Assert.Single(other.Document.NativeStates, state => state.Kind == "awt.ase.raw");
            Assert.Equal(unmarkedBytes, otherRaw.CopyRawContent());
            Assert.Equal(duplicate.Reference, otherRaw.SourceLocation!.AssetReference);
        }
        else
        {
            Assert.DoesNotContain(actual.Document.NativeStates, state => state.Kind == "awt.ase.raw");
        }
    }

    /// <summary>Cancellation during sequential admission prevents partial interpretation and leaves the original stream with its caller.</summary>
    [Fact]
    public async Task CanceledForwardOnlyReadDoesNotPublishOrDisposeBorrowedInput()
    {
        var bytes = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(textured: true));
        await using var source = new AseSourceAppearanceFixture();
        var item = new ModelSourceItem(source, source.Add("models/__canceled_encoded__.ase", bytes, "archive:5"));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var input = new ForwardOnlyModelTestStream(bytes, canceled.Cancel);
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(item, input, cache, ModelNativeDetail.Full,
            purpose: ModelReadPurpose.Inspection);

        Assert.ThrowsAny<OperationCanceledException>(() => new AseModelSourceReader().Read(item, context, canceled.Token));

        Assert.True(input.BytesRead > 0);
        Assert.False(input.Disposed);
        Assert.True(input.CanRead);
        Assert.False(source.Disposed);
        Assert.Empty(source.Opened);
    }

    /// <summary>The real encoded-image cache owns complete forward-only bytes, reuses an occurrence and enforces its remaining aggregate budget.</summary>
    [Fact]
    public async Task EncodedCompanionCacheReusesBytesAndRejectsOversizedRemainingExtent()
    {
        var token = TestContext.Current.CancellationToken;
        byte[] bytes = [7, 8, 9];
        using var source = new AseTextureStreamingSource();
        var small = new ModelSourceItem(source, source.Add("small.png", bytes, bytes.Length,
            declaredLength: null, seekable: false));
        var oversized = new ModelSourceItem(source, source.Add("too-large.png", [],
            AseModelReadCache.MaximumCompanionBytes - 2L, declaredLength: null));
        await using var cache = new AseModelReadCache();

        var image = cache.ReadImage(small, SceneImageOrigin.SourceReference, token);
        Assert.Same(image, cache.ReadImage(small, SceneImageOrigin.SourceReference, token));
        Assert.Equal(bytes, image.Source!.Original!.CopyContent());
        Assert.Equal(small.Reference, image.Source.Location!.AssetReference);
        Assert.Equal(bytes.Length, Assert.Single(source.Opened).Stream.BytesRead);
        Assert.True(source.Opened[0].Stream.Disposed);

        Assert.Throws<NotSupportedException>(() => cache.ReadImage(oversized, SceneImageOrigin.SourceReference, token));

        Assert.Equal(2, source.Opened.Count);
        Assert.Equal(oversized.Reference, source.Opened[1].Reference);
        Assert.Equal(0, source.Opened[1].Stream.BytesRead);
        Assert.True(source.Opened[1].Stream.Disposed);
        Assert.Same(image, cache.ReadImage(small, SceneImageOrigin.SourceReference, token));
        Assert.Equal(2, source.Opened.Count);
        Assert.False(source.Disposed);
        await cache.DisposeAsync();
        Assert.Equal(bytes, image.Source.Original.CopyContent());
    }
}
