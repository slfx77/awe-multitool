using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks disc catalog and selected export behavior through the public archive-source routing used by the CLI.</summary>
public sealed class DiscArchiveBrowseCommandTests
{
    /// <summary>Supported sector layouts retain selected-source identity, logical sectors and exact deduplicated output.</summary>
    /// <param name="mode">Zero uses an ISO, one uses a CUE selecting a raw image, and two uses a raw mode-two image.</param>
    /// <returns>Completion after selected original bytes and their machine-readable provenance have been checked.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CatalogAndExportPreserveDiscIdentityAndLogicalSectors(int mode)
    {
        using var fixture = new DiscImageAssetSourceFixture(mode);
        var input = fixture.Image;
        var token = TestContext.Current.CancellationToken;
        if (mode == 1)
        {
            input = Path.Combine(fixture.Root, "selected.cue");
            await File.WriteAllTextAsync(input,
                $"FILE \"{Path.GetFileName(fixture.Image)}\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n", token);
        }
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(input,
            ["records/00000001", "records/00000001"], Path.Combine(fixture.Root, "output"), stdout, stderr, token);

        Assert.Equal(0, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        var root = json.RootElement;
        Assert.Equal("iso9660", root.GetProperty("format").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("formatVersion").ValueKind);
        Assert.Equal(Path.GetFullPath(input), root.GetProperty("sourcePath").GetString());
        Assert.Equal(Path.GetFullPath(fixture.Image), root.GetProperty("imagePath").GetString());
        Assert.Equal(DiscImageAssetSource.CatalogFingerprintScope, root.GetProperty("catalogHashScope").GetString());
        var catalogHash = root.GetProperty("catalogSha256").GetString()!;
        Assert.Equal(32, Convert.FromHexString(catalogHash).Length);
        Assert.False(root.TryGetProperty("headerPath", out _));
        Assert.False(root.TryGetProperty("headerSha256", out _));
        Assert.False(root.TryGetProperty("majorVersion", out _));
        Assert.Equal(4, root.GetProperty("totalEntries").GetInt32());
        var entry = Assert.Single(root.GetProperty("entries").EnumerateArray());
        Assert.Equal("records/00000001", entry.GetProperty("id").GetString());
        Assert.Equal("SAME.BIN", entry.GetProperty("originalPath").GetString());
        Assert.Equal(27, entry.GetProperty("sector").GetInt64());
        Assert.Equal(fixture.Payloads[1].LongLength, entry.GetProperty("bytes").GetInt64());
        Assert.False(entry.TryGetProperty("volume", out _));
        Assert.False(entry.TryGetProperty("offset", out _));
        var exported = Assert.Single(root.GetProperty("exports").EnumerateArray());
        Assert.Equal("records/00000001", exported.GetProperty("id").GetString());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(fixture.Payloads[1])),
            exported.GetProperty("sha256").GetString());
        Assert.Equal(fixture.Payloads[1], await File.ReadAllBytesAsync(exported.GetProperty("path").GetString()!, token));
        Assert.Single(Directory.GetFiles(Path.Combine(fixture.Root, "output"), "*", SearchOption.AllDirectories));
    }

    /// <summary>Invalid exact identities and implicit export requests are rejected before any destination is created.</summary>
    /// <param name="invalidIdentity">Whether to request an absent occurrence instead of omitting explicit selection.</param>
    /// <returns>Completion after the unchanged invalid-request exit and disc-specific diagnostic are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidSelectionCreatesNoOutput(bool invalidIdentity)
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        string[] selection = invalidIdentity ? ["records/00000001", "records/99999999"] : [];

        var exit = await ArchiveBrowseCommand.ExecuteAsync(fixture.Image, selection, Path.Combine(fixture.Root, "output"),
            stdout, stderr, TestContext.Current.CancellationToken);

        Assert.Equal(2, exit);
        Assert.Equal("", stdout.ToString());
        Assert.Contains(invalidIdentity ? "absent from this disc image" : "requires one or more explicit --entry",
            stderr.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "output")));
    }

    /// <summary>A canceled command neither opens its disc source nor publishes a partial catalog or output.</summary>
    /// <returns>Completion after cancellation takes precedence over a missing input and emits the existing exit code.</returns>
    [Fact]
    public async Task CancellationSuppressesCatalogAndDestination()
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(Path.Combine(fixture.Root, "missing.iso"),
            ["records/00000001"], Path.Combine(fixture.Root, "output"), stdout, stderr, cancellation.Token);

        Assert.Equal(130, exit);
        Assert.Equal("", stdout.ToString());
        Assert.Equal("", stderr.ToString());
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "output")));
    }

    /// <summary>An existing later destination retains a successful export and reports its own failure without replacement.</summary>
    /// <returns>Completion after the batch preserves both the new successful file and the preexisting failed destination.</returns>
    [Fact]
    public async Task ExistingDestinationRetainsEarlierSelectedOutput()
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        var token = TestContext.Current.CancellationToken;
        var output = Path.Combine(fixture.Root, "output");
        await using (var source = new DiscImageAssetSource(fixture.Image, token))
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, source.Catalog[1].ExportPath), new byte[] { 99 }, token);
        }
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(fixture.Image,
            ["records/00000000", "records/00000001"], output, stdout, stderr, token);

        Assert.Equal(1, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        var exports = json.RootElement.GetProperty("exports").EnumerateArray().ToArray();
        Assert.Equal(2, exports.Length);
        Assert.Equal("records/00000000", exports[0].GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, exports[0].GetProperty("error").ValueKind);
        Assert.Equal(fixture.Payloads[0], await File.ReadAllBytesAsync(exports[0].GetProperty("path").GetString()!, token));
        Assert.Equal("records/00000001", exports[1].GetProperty("id").GetString());
        Assert.False(string.IsNullOrWhiteSpace(exports[1].GetProperty("error").GetString()));
        var failedPath = json.RootElement.GetProperty("entries")[1].GetProperty("exportPath").GetString()!;
        Assert.Equal(new byte[] { 99 }, await File.ReadAllBytesAsync(Path.Combine(output, failedPath), token));
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Adding disc-specific JSON does not rename cabinet or OMT fields or alter their invalid-selection diagnostics.</summary>
    /// <param name="omt">Whether to inspect the OMT contract instead of the cabinet contract.</param>
    /// <returns>Completion after legacy schema and diagnostic compatibility have been checked through the unchanged command.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyArchiveSchemasAndSelectionDiagnosticsRemainUnchanged(bool omt)
    {
        using var cabinet = new CabinetFixture(("asset.bin", [7], false));
        using var container = new OmtAssetSourceFixture(("DATA", 17, "asset", [7]));
        var input = omt ? container.FilePath : cabinet.Header;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(0, await ArchiveBrowseCommand.ExecuteAsync(input, [], null, stdout, stderr, token));
        using var json = JsonDocument.Parse(stdout.ToString());
        var root = json.RootElement;
        string[] expectedRoot = omt
            ? ["schemaVersion", "sourceId", "totalEntries", "entries", "capabilities", "sourcePath", "catalogSha256", "formatVersion", "format", "exports"]
            : ["schemaVersion", "sourceId", "headerPath", "headerSha256", "majorVersion", "totalEntries", "entries", "capabilities", "exports"];
        Assert.Equal(expectedRoot, root.EnumerateObject().Select(property => property.Name));
        var entry = Assert.Single(root.GetProperty("entries").EnumerateArray());
        string[] expectedEntry = omt
            ? ["id", "index", "originalPath", "bytes", "storedBytes", "offset", "compressed", "exportPath", "conflictingPath", "withinReadLimit", "chunkType", "chunkId", "rawName", "typeOrdinal", "indexWithinType"]
            : ["id", "index", "originalPath", "bytes", "storedBytes", "volume", "offset", "compressed", "exportPath", "conflictingPath", "withinReadLimit"];
        Assert.Equal(expectedEntry, entry.EnumerateObject().Select(property => property.Name));
        Assert.Equal(omt ? 2 : 5, root.GetProperty(omt ? "formatVersion" : "majorVersion").GetInt32());
        Assert.Empty(root.GetProperty("exports").EnumerateArray());
        using var invalidOutput = new StringWriter();
        Assert.Equal(2, await ArchiveBrowseCommand.ExecuteAsync(input, ["wrong"], null, invalidOutput, stderr, token));
        Assert.Equal("", invalidOutput.ToString());
        Assert.Equal($"At least one --entry identity is absent from this {(omt ? "OMT" : "cabinet")}. Use exact records/00000000 identifiers.{Environment.NewLine}", stderr.ToString());
    }

    /// <summary>A recoverable cursor-close failure stays in per-item JSON while cleanup retries after later exports drain.</summary>
    /// <returns>Completion after the original failed file remains absent and the exact source closes last.</returns>
    [Fact]
    public async Task RecoverableCursorCloseFailurePreservesErrorJsonAndRetiresSourceLast()
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        var token = TestContext.Current.CancellationToken;
        var disc = new DiscImageAssetSource(fixture.Image, token);
        var closeFailure = new IOException("Selected original cursor close failed.");
        var order = new List<string>();
        var source = new OriginalExportRetirementSource(disc, disc.Catalog[0].Reference,
            null, closeFailure, order);
        var output = Path.Combine(fixture.Root, "output");
        var failedPath = Path.Combine(output, disc.Catalog[0].ExportPath);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(fixture.Image,
            ["records/00000000", "records/00000001"], output, stdout, stderr, token, (_, _) => source);

        Assert.Equal(1, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        var exports = json.RootElement.GetProperty("exports").EnumerateArray().ToArray();
        Assert.Equal(2, exports.Length);
        Assert.Equal("records/00000000", exports[0].GetProperty("id").GetString());
        Assert.Equal(closeFailure.Message, exports[0].GetProperty("error").GetString());
        Assert.False(exports[0].TryGetProperty("path", out _));
        Assert.False(File.Exists(failedPath));
        Assert.Equal("records/00000001", exports[1].GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, exports[1].GetProperty("error").ValueKind);
        Assert.Equal(fixture.Payloads[1], await File.ReadAllBytesAsync(exports[1].GetProperty("path").GetString()!, token));
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal(2, source.Opens);
        Assert.Equal(2, source.CloseAttempts);
        Assert.True(source.IsCursorClosed);
        Assert.Equal(1, source.DisposeAttempts);
        Assert.Equal(new[] { "cursor-close-failed", "later-open", "cursor-close", "source-dispose" }, order);
    }

    /// <summary>Persistent post-drain cleanup preserves emitted error JSON and one complete retry owner instead of dropping its source.</summary>
    /// <returns>Completion after a caller's explicit retry closes the original cursor before its source, exactly once.</returns>
    [Fact]
    public async Task PersistentCursorCloseFailureRetainsOneSourceLastOwnerAfterErrorJson()
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        var token = TestContext.Current.CancellationToken;
        var disc = new DiscImageAssetSource(fixture.Image, token);
        var closeFailure = new IOException("Selected original cursor still cannot close.");
        var order = new List<string>();
        var source = new OriginalExportRetirementSource(disc, disc.Catalog[0].Reference,
            null, closeFailure, order, closeFailures: 2);
        var output = Path.Combine(fixture.Root, "output");
        var failedPath = Path.Combine(output, disc.Catalog[0].ExportPath);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var failure = await Assert.ThrowsAsync<IOException>(() => ArchiveBrowseCommand.ExecuteAsync(fixture.Image,
            ["records/00000000"], output, stdout, stderr, token, (_, _) => source));
        var workflow = Assert.IsType<RetainedWorkflowOperation>(failure.Data[StagedStreamExport.InputRetirementDataKey]);
        var retirement = Assert.IsAssignableFrom<IAsyncDisposable>(StagedStreamExport.GetInputRetirement(failure));
        try
        {
            Assert.Same(retirement, StagedStreamExport.GetInputRetirement(failure));
            Assert.Equal("", stderr.ToString());
            using var json = JsonDocument.Parse(stdout.ToString());
            var exported = Assert.Single(json.RootElement.GetProperty("exports").EnumerateArray());
            Assert.Equal("records/00000000", exported.GetProperty("id").GetString());
            Assert.Equal(closeFailure.Message, exported.GetProperty("error").GetString());
            Assert.False(File.Exists(failedPath));
            Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
            Assert.Contains(Assert.IsType<AggregateException>(failure.InnerException).Flatten().InnerExceptions,
                cause => ReferenceEquals(cause, closeFailure));
            Assert.Equal(1, source.Opens);
            Assert.Equal(2, source.CloseAttempts);
            Assert.False(source.IsCursorClosed);
            Assert.Equal(0, source.DisposeAttempts);
            Assert.Equal(new[] { "cursor-close-failed", "cursor-close-failed" }, order);

            await retirement.DisposeAsync();
            Assert.Equal(3, source.CloseAttempts);
            Assert.True(source.IsCursorClosed);
            Assert.Equal(1, source.DisposeAttempts);
            Assert.Equal("cursor-close", order[^2]);
            Assert.Equal("source-dispose", order[^1]);
            await workflow.DisposeAsync();
            Assert.Equal(3, source.CloseAttempts);
            Assert.Equal(1, source.DisposeAttempts);
        }
        finally
        {
            await retirement.DisposeAsync();
        }
    }

    /// <summary>Catalog-only use of the same source factory acquires no payload cursor and retires its source normally.</summary>
    /// <returns>Completion after the unchanged full catalog and empty export list are emitted.</returns>
    [Fact]
    public async Task CatalogOnlyRetiresInjectedSourceWithoutOpeningOriginals()
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        var token = TestContext.Current.CancellationToken;
        var disc = new DiscImageAssetSource(fixture.Image, token);
        var order = new List<string>();
        var totalEntries = disc.Catalog.Count;
        var source = new OriginalExportRetirementSource(disc, disc.Catalog[0].Reference,
            null, new IOException("Catalog-only must not close a payload."), order);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(fixture.Image, [], null,
            stdout, stderr, token, (_, _) => source);

        Assert.Equal(0, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(totalEntries, json.RootElement.GetProperty("totalEntries").GetInt32());
        Assert.Equal(totalEntries, json.RootElement.GetProperty("entries").GetArrayLength());
        Assert.Empty(json.RootElement.GetProperty("exports").EnumerateArray());
        Assert.Equal(0, source.Opens);
        Assert.Equal(0, source.CloseAttempts);
        Assert.Equal(1, source.DisposeAttempts);
        Assert.Equal(new[] { "source-dispose" }, order);
    }


    /// <summary>Ordinary report and transient source-close errors retain the exit-one contract once explicit cleanup succeeds.</summary>
    /// <returns>Completion after both diagnostic causes survive and the already committed original remains unchanged.</returns>
    [Fact]
    public async Task OrdinaryReportAndTransientSourceCloseFailuresReturnOneAfterCleanup()
    {
        using var fixture = new DiscImageAssetSourceFixture(0);
        var token = TestContext.Current.CancellationToken;
        var disc = new DiscImageAssetSource(fixture.Image, token);
        var reportFailure = new IOException("The complete archive JSON report could not be written.");
        var sourceCloseFailure = new IOException("The original source close failed once.");
        var order = new List<string>();
        var sourceCloseAttempts = 0;
        var source = new OriginalExportRetirementSource(disc, disc.Catalog[0].Reference,
            null, new IOException("The cursor must close normally."), order, closeFailures: 0,
            beforeSourceDispose: () =>
            {
                if (++sourceCloseAttempts == 1)
                {
                    throw sourceCloseFailure;
                }
            });
        var output = Path.Combine(fixture.Root, "output");
        var committedPath = Path.Combine(output, disc.Catalog[0].ExportPath);
        using var stdout = new FailingArchiveReportWriter(reportFailure);
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(fixture.Image,
            ["records/00000000"], output, stdout, stderr, token, (_, _) => source);

        Assert.Equal(1, exit);
        Assert.Equal(1, stdout.Writes);
        Assert.Equal("", stdout.ToString());
        Assert.Contains(reportFailure.Message, stderr.ToString(), StringComparison.Ordinal);
        Assert.Contains(sourceCloseFailure.Message, stderr.ToString(), StringComparison.Ordinal);
        Assert.Equal(fixture.Payloads[0], await File.ReadAllBytesAsync(committedPath, token));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
        Assert.Equal(1, source.Opens);
        Assert.Equal(1, source.CloseAttempts);
        Assert.True(source.IsCursorClosed);
        Assert.Equal(2, sourceCloseAttempts);
        Assert.Equal(2, source.DisposeAttempts);
        Assert.Equal(new[] { "cursor-close", "source-dispose", "source-dispose" }, order);
    }

}
