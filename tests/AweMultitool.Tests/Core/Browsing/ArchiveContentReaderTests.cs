using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises the shared contents reader against the actual OMT and streaming cabinet adapters used by the native pane.</summary>
public sealed class ArchiveContentReaderTests
{
    /// <summary>Equal authored names keep their exact selected original, and source replacement revokes its subsequent preview reads.</summary>
    /// <returns>Completion after independent raw reads and source-generation retirement.</returns>
    [Fact]
    public async Task DuplicateOmtOccurrenceRemainsExactUntilSourceReplacement()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtAssetSourceFixture(("DATA", -1, "same", "first"u8.ToArray()),
            ("DATA", -1, "same", "second"u8.ToArray()));
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenSourceAsync(fixture.FilePath, cancellationToken: token);
        var entry = workspace.Archive!.Catalog[1];
        await using var reader = new AssetContentReader(workspace.Session.AcquireCurrent()!, entry.Reference, entry.Length);

        Assert.Equal(entry.Reference, reader.Reference);
        var page = await reader.ReadAsync(0, 4096, token);
        Assert.Equal("second"u8.ToArray(), page.Bytes.ToArray());
        Assert.Equal(0, page.Offset);
        Assert.Equal(6, page.TotalLength);
        await workspace.OpenFolderAsync(fixture.Root, cancellationToken: token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(0, 1, token));
        Assert.NotNull(workspace.Folder);
    }

    /// <summary>Original ranges larger than the media-preview allowance are inspected through tiny reads without a prepared-file copy.</summary>
    /// <returns>Completion after verifying both ends of one logical large payload.</returns>
    [Fact]
    public async Task LargeOmtContentsReadOnlyTheRequestedRanges()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtAssetSourceFixture();
        fixture.WriteSparse(65 * 1024 * 1024);
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenSourceAsync(fixture.FilePath, cancellationToken: token);
        var entry = Assert.Single(workspace.Archive!.Catalog);
        await using var reader = new AssetContentReader(workspace.Session.AcquireCurrent()!, entry.Reference, entry.Length);

        Assert.Equal(new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 }, (await reader.ReadAsync(0, 4, token)).Bytes.ToArray());
        Assert.Equal(new byte[] { 0x55, 0x66 }, (await reader.ReadAsync(entry.Length - 2, 4096, token)).Bytes.ToArray());
        Assert.Empty((await reader.ReadAsync(entry.Length, 4096, token)).Bytes.ToArray());
        Assert.Equal(fixture.FilePath, Assert.Single(Directory.GetFiles(fixture.Root)));
    }

    /// <summary>Compressed forward-only cabinet streams replay backward pages and find matches spanning the shared search buffer.</summary>
    /// <returns>Completion after exact decompressed offsets are read and searched without materializing an entry.</returns>
    [Fact]
    public async Task CabinetContentsReplayBackwardAndSearchAcrossReadBoundaries()
    {
        var token = TestContext.Current.CancellationToken;
        var payload = new byte[131_080];
        Array.Fill(payload, (byte)0xFE);
        var pattern = "needle"u8.ToArray();
        pattern.CopyTo(payload, 65_534);
        payload[0] = 0x41;
        using var fixture = new CabinetFixture(("raw.bin", payload, true));
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenSourceAsync(fixture.Header, cancellationToken: token);
        var entry = Assert.Single(workspace.Archive!.Catalog);
        await using var reader = new AssetContentReader(workspace.Session.AcquireCurrent()!, entry.Reference, entry.Length);

        Assert.Equal(payload.AsSpan(60_000, 4096).ToArray(), (await reader.ReadAsync(60_000, 4096, token)).Bytes.ToArray());
        Assert.Equal(new byte[] { 0x41 }, (await reader.ReadAsync(0, 1, token)).Bytes.ToArray());
        Assert.Equal(65_534L, await reader.FindAsync(pattern, 0, token));
        Assert.Null(await reader.FindAsync(pattern, 65_535, token));
        Assert.Equal(pattern, (await reader.ReadAsync(65_534, pattern.Length, token)).Bytes.ToArray());
    }
}
