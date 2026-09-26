using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;
using AweMultitool.Tests.Core.Browsing;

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
}
