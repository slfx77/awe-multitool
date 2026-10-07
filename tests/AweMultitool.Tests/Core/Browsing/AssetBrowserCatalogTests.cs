using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks borrowed folder catalogs and the existing exact-byte preview and export paths.</summary>
public sealed class AssetBrowserCatalogTests
{
    private static readonly JsonSerializerOptions FixtureJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>Discovery reads metadata only, sorts original relative paths and keeps duplicate basenames distinct.</summary>
    [Fact]
    public async Task FolderMetadataPreservesOriginalPathsWithoutPayloadReads()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Write(directory.Root, "z/same.bin", [9, 8]);
        var first = Write(directory.Root, "a/same.bin", [1, 2, 3]);
        await using var source = new FolderAssetSource(directory.Root);
        AssetBrowserCatalog catalog;
        using (var exclusive = new FileStream(first, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        Assert.Same(source, catalog.Source);
        Assert.True(catalog.IsFolder);
        Assert.Equal(source.DisplayName, catalog.DisplayName);
        Assert.Equal(directory.Root, catalog.SourcePath);
        Assert.Equal(["a/same.bin", "z/same.bin"], catalog.Catalog.Select(entry => entry.Reference.Path));
        Assert.Equal([3L, 2L], catalog.Catalog.Select(entry => entry.Length));
        Assert.All(catalog.Catalog, entry =>
        {
            Assert.True(entry.IsLooseFile);
            Assert.True(entry.CanRead);
            Assert.Equal(source.Id, entry.Reference.SourceId);
            Assert.Null(entry.Reference.OccurrenceId);
            Assert.Equal(entry.Reference.Path, entry.OriginalPath);
            Assert.Same(entry, catalog.GetEntry(entry.Reference));
        });
        var repeated = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        Assert.Equal(catalog.CatalogFingerprint, repeated.CatalogFingerprint);
        Assert.Equal(catalog.Catalog.Select(entry => entry.ExportPath), repeated.Catalog.Select(entry => entry.ExportPath));
    }

    /// <summary>Catalog lookup rejects other sources, uncataloged files and invented occurrences instead of matching names.</summary>
    [Fact]
    public async Task RejectsForeignMissingAndQualifiedReferences()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Write(directory.Root, "nested/file.bin", [1]);
        await using var source = new FolderAssetSource(directory.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        Write(directory.Root, "added.bin", [2]);
        Assert.Throws<ArgumentException>(() => catalog.GetEntry(new AssetReference("foreign", "nested/file.bin")));
        Assert.Throws<ArgumentException>(() => catalog.GetEntry(new AssetReference(source.Id, "added.bin")));
        Assert.Throws<ArgumentException>(() => catalog.GetEntry(new AssetReference(source.Id, "file.bin")));
        Assert.Throws<ArgumentException>(() => new AssetReference(source.Id, "../file.bin"));
        Assert.Throws<NotSupportedException>(() => catalog.GetEntry(new AssetReference(source.Id, "nested/file.bin", "other")));
        await Assert.ThrowsAsync<ArgumentException>(() => catalog.OpenReadAsync(new AssetReference(source.Id, "added.bin"), token).AsTask());
    }

    /// <summary>Cancellation and budget failures publish no partial catalog and leave the source lease with the caller.</summary>
    /// <param name="failure">The tested admission failure.</param>
    [Theory]
    [InlineData("entries")]
    [InlineData("paths")]
    [InlineData("canceled")]
    public async Task FailedDiscoveryKeepsCallerOwnership(string failure)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Write(directory.Root, "first.bin", [1]);
        Write(directory.Root, "second.bin", [2]);
        await using var session = new BrowserSession();
        var source = new FolderAssetSource(directory.Root);
        await session.ReplaceAsync(source, token);
        await using var lease = session.AcquireCurrent()!;
        if (failure == "canceled")
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                AssetBrowserCatalog.CreateFolderAsync(source, new CancellationToken(canceled: true)));
        else
            await Assert.ThrowsAsync<NotSupportedException>(() => AssetBrowserCatalog.CreateFolderAsync(source,
                failure == "entries" ? 1 : 10, failure == "paths" ? 1 : 100, token));
        await session.DisposeAsync();
        var reference = new AssetReference(source.Id, "first.bin");
        await using (var input = await source.OpenReadAsync(reference, token)) Assert.Equal(1, input.ReadByte());
        await lease.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.OpenReadAsync(reference, token).AsTask());
    }

    /// <summary>Source replacement cancels preview reads while a caller-retained export still uses its original folder.</summary>
    [Fact]
    public async Task SourceReplacementCancelsContentsButRetainsIndependentExport()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var replacement = new ModelExportTestDirectory();
        using var output = new ModelExportTestDirectory();
        Write(directory.Root, "same.bin", [1, 2]);
        Write(replacement.Root, "same.bin", [9]);
        await using var session = new BrowserSession();
        var source = new FolderAssetSource(directory.Root);
        await session.ReplaceAsync(source, token);
        await using var jobLease = session.AcquireCurrent()!;
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, jobLease.Snapshot.CancellationToken);
        var entry = Assert.Single(catalog.Catalog);
        await using var reader = new AssetContentReader(session.AcquireCurrent()!, entry.Reference, entry.Length);
        await session.ReplaceAsync(new FolderAssetSource(replacement.Root), token);
        Assert.True(jobLease.Snapshot.CancellationToken.IsCancellationRequested);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(0, 2, token));
        var exported = await ArchiveExportService.ExportAsync(catalog, entry.Reference, output.Root, token);
        Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(exported.OutputPath, token));
        await reader.DisposeAsync();
        await jobLease.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => catalog.OpenReadAsync(entry.Reference, token).AsTask());
    }

    /// <summary>Archive projection keeps the original objects, duplicate identities and serialized metadata unchanged.</summary>
    [Fact]
    public async Task ArchiveProjectionPreservesExistingCatalogAndOccurrencePolicy()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtAssetSourceFixture(("DATA", -7, "same", [1]), ("DATA", -7, "same", [2]));
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        Assert.False(catalog.IsFolder);
        Assert.Same(source, catalog.Source);
        Assert.Same(source.Catalog, catalog.Catalog);
        Assert.Equal(source.CatalogFingerprint, catalog.CatalogFingerprint);
        Assert.Equal(source.SourcePath, catalog.SourcePath);
        var entry = catalog.Catalog[1];
        Assert.Same(source.GetEntry(entry.Reference), catalog.GetEntry(entry.Reference));
        Assert.False(entry.IsLooseFile);
        Assert.DoesNotContain("IsLooseFile", JsonSerializer.Serialize(entry, FixtureJson), StringComparison.Ordinal);
        await using (var input = await catalog.OpenReadAsync(entry.Reference, token)) Assert.Equal(2, input.ReadByte());
        Assert.Throws<NotSupportedException>(() => catalog.GetEntry(new AssetReference(source.Id, entry.Reference.Path, "invented")));
    }

    /// <summary>Loose files beyond the archive cap retain exact metadata and bounded Contents pages without a preview copy.</summary>
    [Fact]
    public async Task LargeLooseFilesRemainPageReadableBeyondArchiveLimit()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "large.bin");
        var length = ArchiveCatalogEntry.MaximumEntryBytes + 1;
        using (var output = File.Create(path))
        {
            output.WriteByte(0x17);
            output.Position = length - 1;
            output.WriteByte(0x29);
        }
        await using var session = new BrowserSession();
        var source = new FolderAssetSource(directory.Root);
        await session.ReplaceAsync(source, token);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var entry = Assert.Single(catalog.Catalog);
        Assert.Equal(length, entry.Length);
        Assert.True(entry.CanRead);
        Assert.False(ArchiveImageThumbnailProducer.CanRequestThumbnail(entry));
        await using var reader = new AssetContentReader(session.AcquireCurrent()!, entry.Reference, entry.Length);
        Assert.Equal(new byte[] { 0x17 }, (await reader.ReadAsync(0, 1, token)).Bytes.ToArray());
        Assert.Equal(new byte[] { 0x29 }, (await reader.ReadAsync(length - 1, 32, token)).Bytes.ToArray());
        Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.Root)));
    }

    /// <summary>The same shared batch preserves successful nested exports and reports a protected output individually.</summary>
    [Fact]
    public async Task FolderExportsKeepRelativePathsAndPartialSuccess()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var output = new ModelExportTestDirectory();
        Write(directory.Root, "a/same.bin", [1, 2]);
        Write(directory.Root, "b/same.bin", [3, 4]);
        Write(output.Root, "a/same.bin", [9]);
        await using var source = new FolderAssetSource(directory.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            catalog.Catalog.Select(entry => new ArchiveExportItemRequest(catalog, entry.Reference, output.Root)));
        var results = await AweOperations.ExportOriginalBatchAsync(request, token);
        Assert.Equal(2, results.Count);
        Assert.IsType<IOException>(results[0].Result.Failure);
        Assert.Null(results[0].Result.Value);
        var success = Assert.IsType<ArchiveExportResult>(results[1].Result.Value);
        Assert.Equal("b/same.bin", success.Identity);
        Assert.Equal("b/same.bin", success.OriginalPath);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(new byte[] { 3, 4 })), success.Sha256);
        Assert.Equal(new byte[] { 9 }, await File.ReadAllBytesAsync(Path.Combine(output.Root, "a", "same.bin"), token));
        Assert.Equal(new byte[] { 3, 4 }, await File.ReadAllBytesAsync(success.OutputPath, token));
    }

    /// <summary>Folder image preparation and artwork reuse the original-byte materializer and existing pixel decoder.</summary>
    [Fact]
    public async Task FolderPictureUsesExistingMaterializationAndThumbnailPipeline()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var payload = CabinetThumbnailImages.Png();
        var original = Write(directory.Root, "nested/picture.png", payload);
        await using var source = new FolderAssetSource(directory.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var entry = Assert.Single(catalog.Catalog);
        var image = new ArchiveImageThumbnailProducer(catalog, null).Produce(entry.Reference, 2, token);
        Assert.NotNull(image);
        Assert.Equal(new byte[] { 0, 255, 0, 255, 255, 0, 0, 128 }, image.Pixels.ToArray());
        var prepared = await ArchiveEntryMaterialization.CreateAsync(catalog, entry.Reference, token);
        var preparedPath = prepared.FilePath;
        await using (prepared)
        {
            Assert.NotEqual(original, preparedPath);
            Assert.Equal(".png", Path.GetExtension(preparedPath));
            Assert.Equal(payload, await File.ReadAllBytesAsync(preparedPath, token));
        }
        Assert.False(File.Exists(preparedPath));
        Assert.Equal(payload, await File.ReadAllBytesAsync(original, token));
    }

    /// <summary>A changed loose-file length fails preparation before copying instead of treating old metadata as a frozen snapshot.</summary>
    [Fact]
    public async Task ChangedLengthFailsMaterializationWithoutTakingSourceOwnership()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory.Root, "changed.bin", [1]);
        await using var source = new FolderAssetSource(directory.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var entry = Assert.Single(catalog.Catalog);
        await File.WriteAllBytesAsync(path, new byte[] { 1, 2 }, token);
        await Assert.ThrowsAsync<InvalidDataException>(() => ArchiveEntryMaterialization.CreateAsync(catalog, entry.Reference, token));
        await using var input = await catalog.OpenReadAsync(entry.Reference, token);
        Assert.Equal(2, input.Length);
    }

    /// <summary>Writes one independently specified payload under the fixture's owned root.</summary>
    /// <param name="root">The unique fixture directory.</param>
    /// <param name="relative">The original nested relative path.</param>
    /// <param name="bytes">The exact file contents.</param>
    /// <returns>The physical original file path.</returns>
    private static string Write(string root, string relative, byte[] bytes)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
