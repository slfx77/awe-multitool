using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises exact OMT browser identities, bounded original reads, leased replacement and atomic raw export.</summary>
public sealed class OmtAssetSourceTests
{
    /// <summary>Duplicate raw names and signed IDs remain distinct records with independent safe output names and exact bytes.</summary>
    /// <returns>Completion after source enumeration and every original range are exported without decoding.</returns>
    [Fact]
    public async Task DuplicateOriginalIdentitiesPreserveMetadataAndIndependentOutputs()
    {
        var token = TestContext.Current.CancellationToken;
        byte[][] bytes = ["first"u8.ToArray(), "second"u8.ToArray(), [9, 8, 7]];
        using var fixture = new OmtAssetSourceFixture(("Wave", -17, "same", bytes[0]),
            ("Wave", -17, "same", bytes[1]), ("Canv", 42, "", bytes[2]));
        await using var source = new OmtAssetSource(fixture.FilePath, token);

        Assert.Equal(ArchiveSourceKind.Omt, source.Kind);
        Assert.Equal(2, source.FormatVersion);
        Assert.Equal(Path.GetFullPath(fixture.FilePath), source.SourcePath);
        Assert.Equal(["records/00000000", "records/00000001", "records/00000002"],
            source.Catalog.Select(entry => entry.Reference.Path));
        Assert.Equal(["Wave/same", "Wave/same", "Canv/"], source.Catalog.Select(entry => entry.OriginalPath));
        Assert.Equal([-17, -17, 42], source.Catalog.Select(entry => entry.OmtEntry!.Id));
        Assert.Equal([0, 1, 2], source.Catalog.Select(entry => entry.OmtEntry!.Ordinal));
        Assert.Equal([0, 1, 2], source.Catalog.Select(entry => entry.OmtEntry!.TypeOrdinal));
        Assert.Equal("", source.Catalog[2].OmtEntry!.Name);
        Assert.Equal([true, true, false], source.Catalog.Select(entry => entry.HasConflictingPath));
        Assert.Equal(3, source.Catalog.Select(entry => entry.ExportPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var metadata = new List<AssetEntry>();
        await foreach (var entry in source.EnumerateAsync(cancellationToken: token)) metadata.Add(entry);
        Assert.Equal(source.Catalog.Select(entry => entry.Reference), metadata.Select(entry => entry.Reference));

        var output = Path.Combine(fixture.Root, "export");
        for (var index = 0; index < source.Catalog.Count; index++)
        {
            var entry = source.Catalog[index];
            var result = await ArchiveExportService.ExportAsync(source, entry.Reference, output, token);
            Assert.Equal(entry.OriginalPath, result.OriginalPath);
            Assert.Equal(bytes[index], await File.ReadAllBytesAsync(result.OutputPath, token));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes[index])), result.Sha256);
            Assert.Equal(bytes[index].LongLength, result.Length);
        }
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Legacy ID suffixes cannot hide case-insensitive authored aliases, while a lone empty-name fallback is not a collision.</summary>
    /// <returns>Completion after catalog preparation preserves both original names and compatible planned filenames.</returns>
    [Fact]
    public async Task DisambiguatedAuthoredAliasesStillReportConflicts()
    {
        using var fixture = new OmtAssetSourceFixture(("DATA", 1, "same", [1]),
            ("data", 2, "SAME", [2]), ("Canv", 3, "", [3]));
        await using var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);

        Assert.Equal(["DATA/same", "data/SAME", "Canv/"], source.Catalog.Select(entry => entry.OriginalPath));
        Assert.Equal(["DATA/same_1", "DATA/SAME_2", "Canv/Canv_3"], source.Catalog.Select(entry => entry.ExportPath));
        Assert.Equal([true, true, false], source.Catalog.Select(entry => entry.HasConflictingPath));
    }

    /// <summary>Empty admitted metadata stays an empty catalog rather than inventing a fallback payload.</summary>
    /// <returns>Completion after the native source contract yields no entries.</returns>
    [Fact]
    public async Task EmptyStrictDirectoryIsBrowsable()
    {
        using var fixture = new OmtAssetSourceFixture();
        await using var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);
        Assert.Empty(source.Catalog);
        await foreach (var entry in source.EnumerateAsync(cancellationToken: TestContext.Current.CancellationToken))
            Assert.Fail($"Unexpected empty-container entry: {entry.Reference.Path}");
    }

    /// <summary>Recognized revisions with unimplemented source semantics cannot masquerade as browsable revision-two records.</summary>
    /// <param name="magic">A recognized legacy or compressed revision marker.</param>
    [Theory]
    [InlineData("0MFS")]
    [InlineData("0MF3")]
    public void UnsupportedRevisionsReleaseFailedAdmission(string magic)
    {
        using var fixture = new OmtAssetSourceFixture(("DATA", 1, "a", [1]));
        var bytes = File.ReadAllBytes(fixture.FilePath);
        Encoding.ASCII.GetBytes(magic).CopyTo(bytes, 0);
        File.WriteAllBytes(fixture.FilePath, bytes);

        Assert.Throws<NotSupportedException>(() => new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken));

        using var reopened = File.Open(fixture.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(bytes.Length, reopened.Length);
    }

    /// <summary>Malformed directory pointers, payload extents and trailing metadata fail without retaining the input handle.</summary>
    /// <param name="mutation">The independently encoded malformed source condition.</param>
    [Theory]
    [InlineData("pointer")]
    [InlineData("range")]
    [InlineData("trailing")]
    public void MalformedSourcesCannotPublishPartialCatalogs(string mutation)
    {
        using var fixture = new OmtAssetSourceFixture(("DATA", 1, "a", [1, 2]));
        var bytes = File.ReadAllBytes(fixture.FilePath);
        if (mutation == "pointer") BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), int.MaxValue);
        else if (mutation == "range") BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(fixture.DirectoryOffset + 20), int.MaxValue);
        else bytes = [.. bytes, 0];
        File.WriteAllBytes(fixture.FilePath, bytes);

        Assert.Throws<InvalidDataException>(() => new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken));

        using var reopened = File.Open(fixture.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(bytes.Length, reopened.Length);
    }

    /// <summary>Foreign, invented and occurrence-qualified references never fall back to a matching display name or ordinal.</summary>
    /// <returns>Completion after rejected reads leave both exact records available.</returns>
    [Fact]
    public async Task ReferenceValidationDoesNotGuessAnOriginalRecord()
    {
        var token = TestContext.Current.CancellationToken;
        using var first = new OmtAssetSourceFixture(("DATA", 1, "same", [1]));
        using var second = new OmtAssetSourceFixture(("DATA", 1, "same", [2]));
        await using var source = new OmtAssetSource(first.FilePath, token);
        await using var other = new OmtAssetSource(second.FilePath, token);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            await using var stream = await source.OpenReadAsync(other.Catalog[0].Reference, token);
        });
        Assert.Throws<ArgumentException>(() => source.GetEntry(new AssetReference(source.Id, "DATA/same")));
        var qualified = new AssetReference(source.Id, source.Catalog[0].Reference.Path, "other-occurrence");
        await Assert.ThrowsAsync<NotSupportedException>(async () =>
        {
            await using var stream = await source.OpenReadAsync(qualified, token);
        });
        var output = Path.Combine(first.Root, "invalid-export");
        await Assert.ThrowsAsync<NotSupportedException>(() => ArchiveExportService.ExportAsync(source, qualified, output, token));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>A large logical payload costs bounded metadata allocation and is exposed only through its exact seekable range.</summary>
    /// <returns>Completion after tiny reads verify both ends and the payload's exact EOF.</returns>
    [Fact]
    public async Task SparsePayloadIsNotMaterializedDuringCatalogOrReadAdmission()
    {
        var token = TestContext.Current.CancellationToken;
        using var warmFixture = new OmtAssetSourceFixture(("DATA", 1, "warm", [1]));
        await using var warm = new OmtAssetSource(warmFixture.FilePath, token);
        using var fixture = new OmtAssetSourceFixture();
        const int length = 32 * 1024 * 1024;
        fixture.WriteSparse(length);
        var before = GC.GetAllocatedBytesForCurrentThread();
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 0, 4 * 1024 * 1024);
        var entry = Assert.Single(source.Catalog);
        Assert.Equal(length, entry.Length);
        await using var stream = await source.OpenReadAsync(entry.Reference, token);
        Assert.True(stream.CanSeek);
        Assert.Equal(length, stream.Length);
        var start = new byte[4];
        await stream.ReadExactlyAsync(start, token);
        Assert.Equal(new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 }, start);
        stream.Seek(-2, SeekOrigin.End);
        Assert.Equal(0x55, stream.ReadByte());
        Assert.Equal(0x66, stream.ReadByte());
        Assert.Equal(-1, stream.ReadByte());
    }

    /// <summary>Cancellation rejects constructor, empty-prefix enumeration, stream admission and export before creating output.</summary>
    /// <returns>Completion after all public source paths preserve the canceled request.</returns>
    [Fact]
    public async Task PreCanceledRequestsCreateNoOutput()
    {
        using var fixture = new OmtAssetSourceFixture(("DATA", 1, "a", [1]));
        await using var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await canceled.CancelAsync();
        Assert.ThrowsAny<OperationCanceledException>(() => new OmtAssetSource(fixture.FilePath, canceled.Token));
        await using var enumeration = source.EnumerateAsync("absent", canceled.Token).GetAsyncEnumerator(canceled.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enumeration.MoveNextAsync().AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.OpenReadAsync(source.Catalog[0].Reference, canceled.Token).AsTask());
        var output = Path.Combine(fixture.Root, "canceled");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, output, canceled.Token));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>A returned range survives source retirement but still honors the token originally supplied to that read.</summary>
    /// <returns>Completion after source disposal, a valid retained read and subsequent bound-token cancellation.</returns>
    [Fact]
    public async Task AdmittedStreamRetainsOwnershipAndCancellationAfterSourceDisposal()
    {
        using var fixture = new OmtAssetSourceFixture(("DATA", 1, "a", [1, 2, 3]));
        var source = new OmtAssetSource(fixture.FilePath, TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await using var stream = await source.OpenReadAsync(source.Catalog[0].Reference, cancellation.Token);
        await source.DisposeAsync();
        await source.DisposeAsync();
        Assert.Equal(1, stream.ReadByte());
        Assert.Throws<ObjectDisposedException>(() => source.GetEntry(source.Catalog[0].Reference));
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.ReadAsync(new byte[1], TestContext.Current.CancellationToken).AsTask());
    }

    /// <summary>Replacing the window source cancels its generation while a lease and an already returned stream retire independently.</summary>
    /// <returns>Completion after both source generations and retained streams have closed.</returns>
    [Fact]
    public async Task WorkspaceReplacementRetainsLeasedOriginalRanges()
    {
        var token = TestContext.Current.CancellationToken;
        using var first = new OmtAssetSourceFixture(("DATA", 1, "same", [1, 2]));
        using var second = new OmtAssetSourceFixture(("DATA", 1, "same", [3, 4]));
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenSourceAsync(first.FilePath, cancellationToken: token);
        var lease = workspace.Session.AcquireCurrent();
        Assert.NotNull(lease);
        var previous = lease.Snapshot;
        var source = Assert.IsType<OmtAssetSource>(previous.Source);
        var reference = source.Catalog[0].Reference;
        try
        {
            await workspace.OpenSourceAsync(second.FilePath, cancellationToken: token);
            Assert.Null(workspace.Folder);
            Assert.Equal(second.FilePath, workspace.SourcePath);
            Assert.True(previous.CancellationToken.IsCancellationRequested);
            Assert.False(workspace.Session.IsCurrent(previous));
            await using var stream = await source.OpenReadAsync(reference, token);
            await lease.DisposeAsync();
            Assert.Throws<ObjectDisposedException>(() => source.GetEntry(reference));
            var bytes = new byte[2];
            await stream.ReadExactlyAsync(bytes, token);
            Assert.Equal(new byte[] { 1, 2 }, bytes);
        }
        finally { await lease.DisposeAsync(); }
    }

    /// <summary>Unsafe source spellings stay metadata while safe output plans remain inside the destination and refuse overwrites.</summary>
    /// <returns>Completion after raw export, repeated-export refusal and exact previous-output verification.</returns>
    [Fact]
    public async Task UnsafeNamesCannotEscapeOutputOrOverwriteExistingFiles()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtAssetSourceFixture(("DATA", 1, "../../escape.bin", [1]),
            ("DATA", 2, "C:\\outside.bin", [2]), ("DATA", 3, "", [3]));
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var output = Path.Combine(fixture.Root, "output");
        foreach (var entry in source.Catalog)
        {
            var result = await ArchiveExportService.ExportAsync(source, entry.Reference, output, token);
            Assert.StartsWith(Path.GetFullPath(output) + Path.DirectorySeparatorChar, Path.GetFullPath(result.OutputPath), StringComparison.OrdinalIgnoreCase);
            var bytes = await File.ReadAllBytesAsync(result.OutputPath, token);
            await Assert.ThrowsAnyAsync<IOException>(() => ArchiveExportService.ExportAsync(source, entry.Reference, output, token));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(result.OutputPath, token));
        }
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.False(File.Exists(Path.Combine(fixture.Root, "escape.bin")));
    }

    /// <summary>A source timestamp change refuses new raw reads and cannot replace or add exported output.</summary>
    /// <returns>Completion after both the source and shared export path report stale input.</returns>
    [Fact]
    public async Task ChangedSourceFailsWithoutPublishingOutput()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtAssetSourceFixture(("DATA", 1, "a", [1, 2]));
        await using var source = new OmtAssetSource(fixture.FilePath, token);
        var reference = source.Catalog[0].Reference;
        File.SetLastWriteTimeUtc(fixture.FilePath, File.GetLastWriteTimeUtc(fixture.FilePath).AddSeconds(2));
        await Assert.ThrowsAnyAsync<IOException>(() => source.OpenReadAsync(reference, token).AsTask());
        var output = Path.Combine(fixture.Root, "failed-export");
        await Assert.ThrowsAnyAsync<IOException>(() => ArchiveExportService.ExportAsync(source, reference, output, token));
        if (Directory.Exists(output)) Assert.Empty(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    /// <summary>The structured archive CLI selects exact OMT ordinals through the same source and export pipeline used by the native browser.</summary>
    /// <returns>Completion after duplicate authored identities produce two distinct JSON results and original files.</returns>
    [Fact]
    public async Task ArchiveBrowseCliExportsExactOmtRecords()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new OmtAssetSourceFixture(("DATA", 7, "same", [4]), ("DATA", 7, "same", [5]));
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var output = Path.Combine(fixture.Root, "cli-export");
        var exit = await ArchiveBrowseCommand.ExecuteAsync(fixture.FilePath, ["records/00000000", "records/00000001"],
            output, stdout, stderr, token);

        Assert.Equal(0, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        var exports = json.RootElement.GetProperty("exports").EnumerateArray().ToArray();
        Assert.Equal(["records/00000000", "records/00000001"], exports.Select(item => item.GetProperty("id").GetString()));
        Assert.Equal(new byte[] { 4 }, await File.ReadAllBytesAsync(exports[0].GetProperty("path").GetString()!, token));
        Assert.Equal(new byte[] { 5 }, await File.ReadAllBytesAsync(exports[1].GetProperty("path").GetString()!, token));
        Assert.NotEqual(exports[0].GetProperty("path").GetString(), exports[1].GetProperty("path").GetString());
    }
}
