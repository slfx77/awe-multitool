using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Verifies record identity, ownership, portable destinations, cancellation and structured CLI behavior.</summary>
public sealed class CabinetBrowsingTests
{
    /// <summary>Shared preparation retains exact duplicate-record bytes while temporary names remain independent of source paths.</summary>
    [Fact]
    public async Task PreparedMediaPreservesDuplicateOccurrencesAndSafeSuffixes()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new CabinetFixture(("same.mp4", "first"u8.ToArray(), false),
            ("same.mp4", "second"u8.ToArray(), true), ("no-extension", "third"u8.ToArray(), false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var first = await ArchiveEntryMaterialization.CreateAsync(source, source.Catalog[0].Reference, token);
        var second = await ArchiveEntryMaterialization.CreateAsync(source, source.Catalog[1].Reference, token);
        var third = await ArchiveEntryMaterialization.CreateAsync(source, source.Catalog[2].Reference, token);
        try
        {
            Assert.NotEqual(first.FilePath, second.FilePath);
            Assert.Equal(".mp4", Path.GetExtension(first.FilePath));
            Assert.Equal(".mp4", Path.GetExtension(second.FilePath));
            Assert.Equal(".bin", Path.GetExtension(third.FilePath));
            Assert.Equal("first", await File.ReadAllTextAsync(first.FilePath, token));
            Assert.Equal("second", await File.ReadAllTextAsync(second.FilePath, token));
            Assert.Equal("third", await File.ReadAllTextAsync(third.FilePath, token));
            Assert.NotEqual(source.Catalog[0].Reference, source.Catalog[1].Reference);
        }
        finally
        {
            await first.DisposeAsync();
            await second.DisposeAsync();
            await third.DisposeAsync();
        }
        Assert.False(File.Exists(first.FilePath));
        Assert.False(File.Exists(second.FilePath));
        Assert.False(File.Exists(third.FilePath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(first.FilePath)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(second.FilePath)));
        Assert.False(Directory.Exists(Path.GetDirectoryName(third.FilePath)));
    }

    /// <summary>A descriptor cannot silently truncate a valid compressed payload or escape structured CLI failure reporting.</summary>
    [Fact]
    public async Task ExcessDecodedBytesAreRejectedAndReported()
    {
        using var fixture = new CabinetFixture(("asset", "abc"u8.ToArray(), true));
        var header = await File.ReadAllBytesAsync(fixture.Header, TestContext.Current.CancellationToken);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x80 + 4 + 0x0A), 2);
        await File.WriteAllBytesAsync(fixture.Header, header, TestContext.Current.CancellationToken);
        await using var source = new InstallShieldAssetSource(fixture.Header);
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await using var stream = await source.OpenReadAsync(source.Catalog[0].Reference, TestContext.Current.CancellationToken);
            await stream.CopyToAsync(Stream.Null, TestContext.Current.CancellationToken);
        });
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Assert.Equal(1, await ArchiveBrowseCommand.ExecuteAsync(fixture.Header, ["records/00000000"], Path.Combine(fixture.Root, "output"),
            stdout, stderr, TestContext.Current.CancellationToken));
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Contains("exceeds", json.RootElement.GetProperty("exports")[0].GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    /// <summary>Header allocation is bounded before parsing an oversized file table.</summary>
    [Fact]
    public void OversizedHeaderIsRejected()
    {
        using var fixture = new CabinetFixture();
        using (var stream = File.OpenWrite(fixture.Header)) stream.SetLength(InstallShieldAssetSource.MaximumHeaderBytes + 1);
        Assert.Throws<NotSupportedException>(() => new InstallShieldAssetSource(fixture.Header));
    }

    /// <summary>Archive directory aliases use one spelling, while pre-existing foreign case aliases are refused.</summary>
    [Fact]
    public async Task DirectoryAliasesArePlannedConsistentlyAndExistingAliasesRefused()
    {
        using var fixture = new CabinetFixture(("Foo/a.bin", [1], false), ("foo/b.bin", [2], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        Assert.Equal("Foo/b.bin", source.Catalog[1].ExportPath);
        var output = Path.Combine(fixture.Root, "output");
        foreach (var entry in source.Catalog)
            await ArchiveExportService.ExportAsync(source, entry.Reference, output, TestContext.Current.CancellationToken);
        Assert.Single(Directory.GetDirectories(output));
        var other = Path.Combine(fixture.Root, "other");
        Directory.CreateDirectory(Path.Combine(other, "foo"));
        await Assert.ThrowsAsync<IOException>(() => ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, other, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(other, "*", SearchOption.AllDirectories));
    }

    /// <summary>Duplicate authored paths must keep distinct IDs and exact decoded payloads.</summary>
    [Fact]
    public async Task DuplicateRecordsKeepOriginalOrderAndReadTheirOwnPayloads()
    {
        using var fixture = new CabinetFixture(("same.bin", "first"u8.ToArray(), false), ("same.bin", "second"u8.ToArray(), true));
        await using var source = new InstallShieldAssetSource(fixture.Volume);
        Assert.Equal(5, source.MajorVersion);
        Assert.Equal(["records/00000000", "records/00000001"], source.Catalog.Select(entry => entry.Reference.Path));
        Assert.All(source.Catalog, entry => Assert.Equal("same.bin", entry.OriginalPath));
        Assert.Equal("first", await ReadTextAsync(source, source.Catalog[0].Reference));
        Assert.Equal("second", await ReadTextAsync(source, source.Catalog[1].Reference));
        var metadata = new List<AssetEntry>();
        await foreach (var entry in source.EnumerateAsync(cancellationToken: TestContext.Current.CancellationToken)) metadata.Add(entry);
        Assert.Equal(2, metadata.Count);
        Assert.Contains("record 1", metadata[1].Provenance, StringComparison.Ordinal);
    }

    /// <summary>Record references cannot be reused against another cabinet or invented from filenames.</summary>
    [Fact]
    public async Task ForeignAndFilenameReferencesAreRejected()
    {
        using var first = new CabinetFixture(("asset", [1], false));
        using var second = new CabinetFixture(("asset", [2], false));
        await using var source = new InstallShieldAssetSource(first.Header);
        await using var other = new InstallShieldAssetSource(second.Header);
        await Assert.ThrowsAsync<ArgumentException>(() => source.OpenReadAsync(other.Catalog[0].Reference, TestContext.Current.CancellationToken).AsTask());
        Assert.Throws<ArgumentException>(() => source.GetEntry(new AssetReference(source.Id, "asset")));
    }

    /// <summary>An unsupported occurrence cannot fall back to a valid record path or create an export destination.</summary>
    [Fact]
    public async Task OccurrenceQualifiedReferencesAreRejectedWithoutChangingLegacyRecords()
    {
        using var fixture = new CabinetFixture(("same.bin", "first"u8.ToArray(), false), ("same.bin", "second"u8.ToArray(), true));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var first = source.Catalog[0].Reference;
        var second = source.Catalog[1].Reference;
        Assert.Null(first.OccurrenceId);
        Assert.Null(second.OccurrenceId);
        var qualified = new AssetReference(source.Id, first.Path, second.Path);
        Assert.Throws<NotSupportedException>(() => source.GetEntry(qualified));
        await Assert.ThrowsAsync<NotSupportedException>(() => source.OpenReadAsync(qualified, TestContext.Current.CancellationToken).AsTask());
        var output = Path.Combine(fixture.Root, "unsupported-occurrence-export");
        await Assert.ThrowsAsync<NotSupportedException>(() => ArchiveExportService.ExportAsync(source, qualified, output, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(output));
        Assert.Equal("first", await ReadTextAsync(source, first));
        Assert.Equal("second", await ReadTextAsync(source, second));
    }

    /// <summary>Metadata works when a required volume is absent; missing payload reads fail explicitly.</summary>
    [Fact]
    public async Task CatalogDoesNotRequirePayloadVolumes()
    {
        using var fixture = new CabinetFixture(("missing.bin", [1, 2], false));
        File.Delete(fixture.Volume);
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var count = 0;
        await foreach (var unused in source.EnumerateAsync(cancellationToken: TestContext.Current.CancellationToken)) count++;
        Assert.Equal(1, count);
        await Assert.ThrowsAsync<FileNotFoundException>(() => source.OpenReadAsync(source.Catalog[0].Reference, TestContext.Current.CancellationToken).AsTask());
    }

    /// <summary>Pre-canceled empty catalogs and reads must not report success or create output.</summary>
    [Fact]
    public async Task PreCanceledRequestsRemainCanceled()
    {
        using var fixture = new CabinetFixture(("asset", [1], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var canceled = new CancellationToken(true);
        await using var enumerator = source.EnumerateAsync("absent", canceled).GetAsyncEnumerator(canceled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => enumerator.MoveNextAsync().AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.OpenReadAsync(source.Catalog[0].Reference, canceled).AsTask());
        var output = Path.Combine(fixture.Root, "output");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, output, canceled));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Returned data streams own independent file handles beyond the catalog's lifetime.</summary>
    [Fact]
    public async Task ReturnedStreamSurvivesSourceDisposal()
    {
        using var fixture = new CabinetFixture(("asset", "retained"u8.ToArray(), false));
        var source = new InstallShieldAssetSource(fixture.Header);
        await using var stream = await source.OpenReadAsync(source.Catalog[0].Reference, TestContext.Current.CancellationToken);
        await source.DisposeAsync();
        using var reader = new StreamReader(stream);
        Assert.Equal("retained", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
        await source.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => source.GetEntry(source.Catalog[0].Reference));
    }

    /// <summary>Ordinary volume mutation requires a fresh source generation before another read.</summary>
    [Fact]
    public async Task VolumeMutationRequiresRefresh()
    {
        using var fixture = new CabinetFixture(("asset", [1], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        File.SetLastWriteTimeUtc(fixture.Volume, File.GetLastWriteTimeUtc(fixture.Volume).AddSeconds(5));
        await Assert.ThrowsAsync<IOException>(() => source.OpenReadAsync(source.Catalog[0].Reference, TestContext.Current.CancellationToken).AsTask());
    }

    /// <summary>Alias, traversal sanitization and file/directory collisions cannot collapse record exports.</summary>
    [Fact]
    public async Task ExportPathsPreserveAllCollidingRecordsWithoutOverwrite()
    {
        string[] names = ["same.bin", "SAME.bin", "a?b.bin", "a*b.bin", "node", "node/child.bin", "../outside.bin"];
        using var fixture = new CabinetFixture(names.Select((name, index) => (name, new[] { (byte)index }, false)).ToArray());
        await using var source = new InstallShieldAssetSource(fixture.Header);
        Assert.Equal(names.Length, source.Catalog.Select(entry => entry.ExportPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(source.Catalog.Take(5), entry => Assert.True(entry.HasConflictingPath));
        var output = Path.Combine(fixture.Root, "output");
        foreach (var entry in source.Catalog.Reverse())
        {
            var result = await ArchiveExportService.ExportAsync(source, entry.Reference, output, TestContext.Current.CancellationToken);
            Assert.Equal(new[] { (byte)entry.Index }, await File.ReadAllBytesAsync(result.OutputPath, TestContext.Current.CancellationToken));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(new[] { (byte)entry.Index })), result.Sha256);
        }
        await Assert.ThrowsAsync<IOException>(() => ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, output, TestContext.Current.CancellationToken));
        Assert.Equal(names.Length, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.False(File.Exists(Path.Combine(fixture.Root, "outside.bin")));
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>Case-equivalent existing outputs are refused on case-sensitive hosts as well.</summary>
    [Fact]
    public async Task ExistingCaseAliasIsRefused()
    {
        using var fixture = new CabinetFixture(("original.bin", [1], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var output = Directory.CreateDirectory(Path.Combine(fixture.Root, "output")).FullName;
        var existing = Path.Combine(output, "ORIGINAL.BIN");
        await File.WriteAllTextAsync(existing, "keep", TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<IOException>(() => ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, output, TestContext.Current.CancellationToken));
        Assert.Equal("keep", await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>An export lease remains usable after switching back to a native folder source.</summary>
    [Fact]
    public async Task CapturedArchiveLeaseSurvivesReplacementAndMaterializationOwnsItsFile()
    {
        using var fixture = new CabinetFixture(("asset.bin", "leased"u8.ToArray(), false));
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenSourceAsync(fixture.Header, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(workspace.Folder);
        Assert.Equal(fixture.Header, workspace.SourcePath);
        await using var lease = workspace.Session.AcquireCurrent();
        var source = Assert.IsType<InstallShieldAssetSource>(lease!.Snapshot.Source);
        await workspace.OpenFolderAsync(fixture.Root, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(lease.Snapshot.CancellationToken.IsCancellationRequested);
        Assert.Null(workspace.Archive);
        var materialized = await ArchiveEntryMaterialization.CreateAsync(source, source.Catalog[0].Reference, TestContext.Current.CancellationToken);
        Assert.Equal("leased", await File.ReadAllTextAsync(materialized.FilePath, TestContext.Current.CancellationToken));
        await ArchiveExportService.ExportAsync(source, source.Catalog[0].Reference, Path.Combine(fixture.Root, "output"), TestContext.Current.CancellationToken);
        await materialized.DisposeAsync();
        Assert.False(File.Exists(materialized.FilePath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(materialized.FilePath)));
    }

    /// <summary>Archive publication survives a failure from the previous generation's cancellation callback.</summary>
    [Fact]
    public async Task ArchivePublicationSurvivesRetirementFailureAndRefreshes()
    {
        using var fixture = new CabinetFixture(("asset", [1], false));
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(fixture.Root, cancellationToken: TestContext.Current.CancellationToken);
        await using var previous = workspace.Session.AcquireCurrent();
        using var registration = previous!.Snapshot.CancellationToken.Register(() => throw new InvalidOperationException("retirement"));
        await Assert.ThrowsAsync<AggregateException>(() => workspace.OpenSourceAsync(fixture.Header, cancellationToken: TestContext.Current.CancellationToken));
        var archive = workspace.Archive;
        Assert.NotNull(archive);
        await using var retained = workspace.Session.AcquireCurrent();
        await workspace.OpenSourceAsync(fixture.Header, refresh: true, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotSame(archive, workspace.Archive);
        Assert.Equal("\u0001", await ReadTextAsync(archive, archive.Catalog[0].Reference));
    }

    /// <summary>JSON metadata/export use exact identities, require explicit selection, and preserve existing outputs.</summary>
    [Fact]
    public async Task CliReportsExactSelectionsAndRefusesImplicitOrInvalidExport()
    {
        using var fixture = new CabinetFixture(("same.bin", [1], false), ("same.bin", [2], false));
        var output = Path.Combine(fixture.Root, "output");
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(2, await ArchiveBrowseCommand.ExecuteAsync(fixture.Header, [], output, stdout, stderr, token));
        Assert.Equal(2, await ArchiveBrowseCommand.ExecuteAsync(fixture.Header, ["records/00000000", "wrong"], output, stdout, stderr, token));
        Assert.False(Directory.Exists(output));
        Assert.Equal(0, await ArchiveBrowseCommand.ExecuteAsync(fixture.Header, ["records/00000001"], output, stdout, stderr, token));
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(2, json.RootElement.GetProperty("totalEntries").GetInt32());
        Assert.Single(json.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal("records/00000001", json.RootElement.GetProperty("exports")[0].GetProperty("id").GetString());
        Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(Directory.GetFiles(output).Single(), token));
        Assert.Equal(1, await ArchiveBrowseCommand.ExecuteAsync(fixture.Header, ["records/00000001"], output, new StringWriter(), stderr, token));
        Assert.True(Program.IsCliMode(["archive-browse", fixture.Header]));
    }

    /// <summary>Reads one selected record without re-resolving its authored filename.</summary>
    private static async Task<string> ReadTextAsync(InstallShieldAssetSource source, AssetReference reference)
    {
        await using var stream = await source.OpenReadAsync(reference, TestContext.Current.CancellationToken);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }
}
