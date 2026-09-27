// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks sequential input admission without weakening OMT semantics or taking borrowed ownership.</summary>
public sealed class OmtSequentialModelReaderTests
{
    /// <summary>Staging retains the selected occurrence, geometry, encoded images, complete hash and native-detail policy.</summary>
    /// <param name="purpose">Whether the actual reader prepares conversion or pixel-free inspection.</param>
    /// <param name="detail">Whether the complete original container is explicitly retained.</param>
    [Theory]
    [InlineData(ModelReadPurpose.Inspection, ModelNativeDetail.Metadata)]
    [InlineData(ModelReadPurpose.Inspection, ModelNativeDetail.Full)]
    [InlineData(ModelReadPurpose.Conversion, ModelNativeDetail.Metadata)]
    [InlineData(ModelReadPurpose.Conversion, ModelNativeDetail.Full)]
    public async Task SequentialAndSeekableInputsPreserveTheSameDocument(ModelReadPurpose purpose, ModelNativeDetail detail)
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        await using var source = new FolderAssetSource(fixture.Root);
        var item = Item(source, bytes.Length);
        using var seekable = new MemoryStream(bytes, writable: false);
        await using var sequential = new ForwardOnlyModelTestStream(bytes);
        await using var cache = new AseModelReadCache();
        await using var expectedCache = new AseModelReadCache();
        var reader = new OmtModelSourceReader();
        var options = new Dictionary<string, string> { [OmtModelSelection.OptionName] = "1" };
        if (purpose == ModelReadPurpose.Conversion) options.Add(AseModelUnits.OptionName, "0.01");

        var expected = reader.Read(item, new ModelReadContext(item, seekable, expectedCache, detail, options,
            purpose: purpose), token);
        var actual = reader.Read(item, new ModelReadContext(item, sequential, cache, detail, options,
            purpose: purpose), token);

        Assert.True(seekable.CanRead);
        Assert.Equal(0, seekable.Position);
        Assert.True(sequential.CanRead);
        Assert.False(sequential.Disposed);
        Assert.Equal(bytes.Length, sequential.BytesRead);
        Assert.Equal(expected.Document.SourceIdentity, actual.Document.SourceIdentity);
        Assert.Equal(expected.Document.SourceProvenance!.Sha256, actual.Document.SourceProvenance!.Sha256);
        Assert.Equal(expected.Document.SourceProvenance.RelativePath, actual.Document.SourceProvenance.RelativePath);
        var expectedMesh = Assert.Single(Assert.Single(expected.Document.Meshes).Primitives);
        var actualMesh = Assert.Single(Assert.Single(actual.Document.Meshes).Primitives);
        Assert.Equal(expectedMesh.Vertices, actualMesh.Vertices);
        Assert.Equal(expectedMesh.Indices, actualMesh.Indices);
        var expectedImage = Assert.Single(expected.Document.Images);
        var actualImage = Assert.Single(actual.Document.Images);
        Assert.Equal(expectedImage.Source!.Original!.CopyContent(), actualImage.Source!.Original!.CopyContent());
        Assert.Equal(expectedImage.Source.Location!.AssetReference, actualImage.Source.Location!.AssetReference);
        if (purpose == ModelReadPurpose.Inspection) Assert.Null(actualImage.Source.Derivation);
        else Assert.Equal(expectedImage.Source.Derivation!.Payload!.CopyContent(), actualImage.Source.Derivation!.Payload!.CopyContent());
        Assert.Equal(expected.Document.NativeStates.Select(row => row.PayloadJson), actual.Document.NativeStates.Select(row => row.PayloadJson));
        Assert.Equal(expected.Document.NativeStates.SelectMany(row => row.CopyRawContent()),
            actual.Document.NativeStates.SelectMany(row => row.CopyRawContent()));
        Assert.Equal(expected.Coverage.TotalCount, actual.Coverage.TotalCount);
        Assert.Equal(expected.Coverage.TypedCount, actual.Coverage.TypedCount);
        Assert.Equal(expected.Coverage.DroppedCount, actual.Coverage.DroppedCount);
        Assert.Equal(expected.Document.Diagnostics.Select(row => row.Code), actual.Document.Diagnostics.Select(row => row.Code));
    }

    /// <summary>Missing or impossible metadata extents reject before reading and never query an unsupported stream position.</summary>
    /// <param name="declaredLength">The absent, too-short or too-large complete container size.</param>
    [Theory]
    [InlineData(null)]
    [InlineData(7L)]
    [InlineData(2147483648L)]
    public async Task UnsupportedExtentsDoNotReadOrDisposeInput(long? declaredLength)
    {
        using var fixture = new OmtThumbnailFixture();
        await using var source = new FolderAssetSource(fixture.Root);
        var item = Item(source, declaredLength);
        await using var input = new ForwardOnlyModelTestStream(fixture.Payload);
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(item, input, cache);
        var reader = new OmtModelSourceReader();

        if (declaredLength is null)
            Assert.Throws<NotSupportedException>(() => reader.Read(item, context, TestContext.Current.CancellationToken));
        else
            Assert.Throws<InvalidDataException>(() => reader.Read(item, context, TestContext.Current.CancellationToken));

        Assert.Equal(0, input.BytesRead);
        Assert.False(input.Disposed);
    }

    /// <summary>Length mismatches and invalid headers retain their actual failure instead of a masked seek error.</summary>
    /// <param name="lengthDifference">Positive expects missing bytes, negative expects extra bytes, zero corrupts the signature.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task FailedReadsKeepBorrowedInputOpen(int lengthDifference)
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        if (lengthDifference == 0) bytes[0] = (byte)'!';
        await using var source = new FolderAssetSource(fixture.Root);
        var item = Item(source, bytes.Length + lengthDifference);
        await using var input = new ForwardOnlyModelTestStream(bytes);
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(item, input, cache);
        var reader = new OmtModelSourceReader();

        if (lengthDifference > 0)
            Assert.Throws<EndOfStreamException>(() => reader.Read(item, context, TestContext.Current.CancellationToken));
        else
            Assert.Throws<InvalidDataException>(() => reader.Read(item, context, TestContext.Current.CancellationToken));

        Assert.False(input.Disposed);
        Assert.True(input.CanRead);
    }

    /// <summary>Cancellation before admission or during staging leaves the operation's original input for its caller to retire.</summary>
    /// <param name="beforeAdmission">Whether cancellation precedes the first read.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationRetainsBorrowedOwnership(bool beforeAdmission)
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var source = new FolderAssetSource(fixture.Root);
        var item = Item(source, bytes.Length);
        await using var input = new ForwardOnlyModelTestStream(bytes, beforeAdmission ? null : canceled.Cancel);
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(item, input, cache);
        if (beforeAdmission) await canceled.CancelAsync();

        Assert.ThrowsAny<OperationCanceledException>(() => new OmtModelSourceReader().Read(item, context, canceled.Token));

        Assert.False(input.Disposed);
        Assert.True(input.CanRead);
        if (beforeAdmission) Assert.Equal(0, input.BytesRead);
        else Assert.True(input.BytesRead > 0);
    }

    /// <summary>Declares a nonexistent physical path so successful reads must use only the caller's exact stream.</summary>
    /// <param name="source">The borrowed source owner retained by the test.</param>
    /// <param name="length">Metadata extent supplied independently from stream capabilities.</param>
    private static ModelSourceItem Item(FolderAssetSource source, long? length) =>
        new(source, new AssetEntry(new AssetReference(source.Id, "missing-on-disk.omt", "outer:7"), length));
}
