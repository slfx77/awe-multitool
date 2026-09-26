using System.Security.Cryptography;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises native-disc source identity, borrowed streams, snapshot retirement and shared original export.</summary>
public sealed class DiscImageAssetSourceTests
{
    /// <summary>Cooked and both raw-sector modes retain duplicate occurrences and exact bytes through preview and export.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CatalogPreviewAndExportPreserveExactOccurrences(int mode)
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new DiscImageAssetSourceFixture(mode);
        await using var source = new DiscImageAssetSource(fixture.Image, token);
        Assert.Equal(ArchiveSourceKind.DiscImage, source.Kind);
        Assert.Equal(0, source.FormatVersion);
        Assert.Equal(fixture.Image, source.SourcePath);
        Assert.Equal(fixture.Image, source.ImagePath);
        Assert.Equal(["records/00000000", "records/00000001", "records/00000002", "records/00000003"],
            source.Catalog.Select(entry => entry.Reference.Path));
        Assert.Equal(["SAME.BIN", "SAME.BIN", "EMPTY.BIN", "NEST/INNER.TXT"],
            source.Catalog.Select(entry => entry.OriginalPath));
        Assert.Equal([true, true, false, false], source.Catalog.Select(entry => entry.HasConflictingPath));
        Assert.Equal(4, source.Catalog.Select(entry => entry.ExportPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(25L, source.Catalog[0].DiscSector);
        var enumerated = new List<AssetEntry>();
        await foreach (var entry in source.EnumerateAsync("records", token)) enumerated.Add(entry);
        Assert.Equal(source.Catalog.Select(entry => entry.Reference), enumerated.Select(entry => entry.Reference));

        await using (var first = await source.OpenReadAsync(source.Catalog[0].Reference, token))
        await using (var second = await source.OpenReadAsync(source.Catalog[1].Reference, token))
        {
            Assert.True(first.CanSeek);
            Assert.False(first.CanWrite);
            var prefix = new byte[17];
            await first.ReadExactlyAsync(prefix, token);
            Assert.Equal(fixture.Payloads[0][..17], prefix);
            Assert.Equal(fixture.Payloads[1], await ReadAllAsync(second, token));
            Assert.Equal(fixture.Payloads[0][17..], await ReadAllAsync(first, token));
            Assert.Equal(-1, first.ReadByte());
            first.Seek(-13, SeekOrigin.End);
            Assert.Equal(fixture.Payloads[0][^13..], await ReadAllAsync(first, token));
            Assert.Throws<IOException>(() => first.Seek(1, SeekOrigin.End));
        }

        string materializedPath;
        await using (var materialized = await ArchiveEntryMaterialization.CreateAsync(source, source.Catalog[3].Reference, token))
        {
            materializedPath = materialized.FilePath;
            Assert.Equal(fixture.Payloads[3], await File.ReadAllBytesAsync(materializedPath, token));
            Assert.Equal(".TXT", Path.GetExtension(materializedPath));
        }
        Assert.False(File.Exists(materializedPath));

        var output = Path.Combine(fixture.Root, "selected-export");
        for (var index = 0; index < source.Catalog.Count; index++)
        {
            var entry = source.Catalog[index];
            var result = await ArchiveExportService.ExportAsync(source, entry.Reference, output, token);
            Assert.Equal(entry.Reference.Path, result.Identity);
            Assert.Equal(fixture.Payloads[index], await File.ReadAllBytesAsync(result.OutputPath, token));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(fixture.Payloads[index])), result.Sha256);
        }
        Assert.Equal(4, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        await Assert.ThrowsAsync<IOException>(() => ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, output, token));
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>A selected CUE stays the refresh path while catalog identity includes its resolved track and ordinary input stamps.</summary>
    [Fact]
    public async Task CueIdentityRejectsChangedSelectionAndRefreshResolvesNewTrack()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new DiscImageAssetSourceFixture(1);
        var cue = Path.Combine(fixture.Root, "selected.CUE");
        await File.WriteAllTextAsync(cue, $"FILE \"{Path.GetFileName(fixture.Image)}\" BINARY\n  TRACK 01 MODE1/2352\n", token);
        await using var source = new DiscImageAssetSource(cue, token);
        await using var same = new DiscImageAssetSource(cue, token);
        Assert.Equal(cue, source.SourcePath);
        Assert.Equal(fixture.Image, source.ImagePath);
        Assert.Equal(source.Id, same.Id);
        Assert.Equal(source.CatalogFingerprint, same.CatalogFingerprint);
        await using var borrowed = await source.OpenReadAsync(source.Catalog[0].Reference, token);
        Assert.Equal(fixture.Payloads[0][0], borrowed.ReadByte());

        var replacement = Path.Combine(fixture.Root, "replacement image.bin");
        File.Copy(fixture.Image, replacement);
        await File.WriteAllTextAsync(cue, "FILE \"replacement image.bin\" BINARY\n  TRACK 01 MODE1/2352\n", token);
        Assert.Throws<IOException>(() => borrowed.ReadByte());
        await Assert.ThrowsAsync<IOException>(() => source.OpenReadAsync(source.Catalog[0].Reference, token).AsTask());
        await using var refreshed = new DiscImageAssetSource(cue, token);
        Assert.Equal(cue, refreshed.SourcePath);
        Assert.Equal(replacement, refreshed.ImagePath);
        Assert.NotEqual(source.Id, refreshed.Id);
        Assert.Throws<ArgumentException>(() => refreshed.GetEntry(source.Catalog[0].Reference));
        await using var current = await refreshed.OpenReadAsync(refreshed.Catalog[0].Reference, token);
        Assert.Equal(fixture.Payloads[0], await ReadAllAsync(current, token));
    }

    /// <summary>The original image survives source replacement until its final browser lease releases its borrowed readers.</summary>
    [Fact]
    public async Task RetainedLeaseKeepsImageReadableAfterSourceReplacement()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new DiscImageAssetSourceFixture(2);
        await using var session = new BrowserSession();
        var source = new DiscImageAssetSource(fixture.Image, token);
        await session.ReplaceAsync(source, token);
        var lease = session.AcquireCurrent()!;
        try
        {
            var old = lease.Snapshot;
            await session.ReplaceAsync(new FolderAssetSource(fixture.Root), token);
            Assert.True(old.CancellationToken.IsCancellationRequested);
            Assert.False(session.IsCurrent(old));
            await using var stream = await old.Source.OpenReadAsync(source.Catalog[0].Reference, token);
            Assert.Equal(fixture.Payloads[0], await ReadAllAsync(stream, token));
        }
        finally { await lease.DisposeAsync(); }
        Assert.Throws<ObjectDisposedException>(() => source.GetEntry(source.Catalog[0].Reference));
        using var exclusive = File.Open(fixture.Image, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    /// <summary>Names and extra occurrence tokens cannot substitute for an exact source ordinal.</summary>
    [Fact]
    public async Task ForeignAndInventedReferencesNeverResolveByName()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new DiscImageAssetSourceFixture(0);
        using var otherFixture = new DiscImageAssetSourceFixture(0);
        await using var source = new DiscImageAssetSource(fixture.Image, token);
        await using var other = new DiscImageAssetSource(otherFixture.Image, token);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            await using var unexpected = await source.OpenReadAsync(other.Catalog[0].Reference, token);
        });
        Assert.Throws<ArgumentException>(() => source.GetEntry(new AssetReference(source.Id, "SAME.BIN")));
        Assert.Throws<ArgumentException>(() => source.GetEntry(new AssetReference(source.Id, "records/99999999")));
        var qualified = new AssetReference(source.Id, source.Catalog[0].Reference.Path, "extra");
        await Assert.ThrowsAsync<NotSupportedException>(() => source.OpenReadAsync(qualified, token).AsTask());
        var output = Path.Combine(fixture.Root, "invalid-export");
        await Assert.ThrowsAsync<NotSupportedException>(() => ArchiveExportService.ExportAsync(source, qualified, output, token));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Cancellation applies during constructor admission, enumeration, opening and subsequent synchronous or asynchronous reads.</summary>
    [Fact]
    public async Task CancellationIsRetainedThroughBorrowedStreamsAndExport()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new DiscImageAssetSourceFixture(0);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => new DiscImageAssetSource(fixture.Image, canceled.Token));
        await using var source = new DiscImageAssetSource(fixture.Image, token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var ignored in source.EnumerateAsync(cancellationToken: canceled.Token))
                Assert.Fail("A canceled source must not publish a catalog entry.");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.OpenReadAsync(source.Catalog[0].Reference, canceled.Token).AsTask());
        using var lifetime = new CancellationTokenSource();
        await using var stream = await source.OpenReadAsync(source.Catalog[0].Reference, lifetime.Token);
        Assert.Equal(fixture.Payloads[0][0], stream.ReadByte());
        await lifetime.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => stream.ReadByte());
        Assert.ThrowsAny<OperationCanceledException>(() => stream.Seek(0, SeekOrigin.Begin));
        await using var independent = await source.OpenReadAsync(source.Catalog[0].Reference, token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => independent.ReadAsync(new byte[1], canceled.Token).AsTask());
        Assert.Equal(fixture.Payloads[0][0], independent.ReadByte());
        var output = Path.Combine(fixture.Root, "canceled-export");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, output, canceled.Token));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>The interactive size policy rejects oversized payloads before shared sector admission or output publication.</summary>
    [Fact]
    public async Task OversizedEntryRemainsCatalogedWithoutPayloadAdmission()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new DiscImageAssetSourceFixture(0, oversized: true);
        await using var source = new DiscImageAssetSource(fixture.Image, token);
        var entry = source.Catalog[0];
        Assert.Equal(ArchiveCatalogEntry.MaximumEntryBytes + 1, entry.Length);
        Assert.False(entry.CanRead);
        await Assert.ThrowsAsync<NotSupportedException>(() => source.OpenReadAsync(entry.Reference, token).AsTask());
        var output = Path.Combine(fixture.Root, "oversized-export");
        await Assert.ThrowsAsync<NotSupportedException>(() => ArchiveExportService.ExportAsync(source, entry.Reference, output, token));
        Assert.False(File.Exists(Path.Combine(output, entry.ExportPath)));
    }

    /// <summary>Malformed metadata admission releases its owned image rather than leaving a failed browser source behind.</summary>
    [Fact]
    public void MalformedImageReleasesAdmissionHandle()
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        using (var writer = File.OpenWrite(fixture.Image))
        {
            writer.Position = 16 * 2048 + 1;
            writer.Write("BAD00"u8);
        }
        Assert.Throws<InvalidDataException>(() => new DiscImageAssetSource(fixture.Image, TestContext.Current.CancellationToken));
        using var exclusive = File.Open(fixture.Image, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    /// <summary>Copies test payloads only after the production bounded stream has been admitted.</summary>
    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken token)
    {
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes, token);
        return bytes.ToArray();
    }

}
