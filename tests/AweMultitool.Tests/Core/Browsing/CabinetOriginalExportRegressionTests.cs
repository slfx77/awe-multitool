using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises the real cabinet reader, export adapter, shared operation and structured CLI batch together.</summary>
public sealed class CabinetOriginalExportRegressionTests
{
    /// <summary>A malformed IS7 size remains one failed item between two committed outputs, including a Unicode-whitespace filename.</summary>
    [Fact]
    public async Task CliPreservesSuccessesAroundInvalidSizeAndUnicodeWhitespaceName()
    {
        byte[] first = [1, 2, 3];
        byte[] last = [4, 5, 6, 7];
        using var fixture = new Is7CabinetExportFixture(
            ("first.bin", first, (ulong)first.Length),
            ("invalid.bin", [], ulong.MaxValue),
            ("\u00A0", last, (ulong)last.Length));
        var token = TestContext.Current.CancellationToken;
        await using var source = new InstallShieldAssetSource(fixture.Header);
        Assert.Equal(7, source.MajorVersion);
        Assert.Equal(-1L, source.Catalog[1].Length);
        Assert.False(source.Catalog[1].CanRead);
        Assert.Equal("\u00A0", source.Catalog[2].ExportPath);
        var domainFailure = await Assert.ThrowsAsync<NotSupportedException>(() =>
            source.OpenReadAsync(source.Catalog[1].Reference, token).AsTask());

        var output = Path.Combine(fixture.Root, "output");
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exit = await ArchiveBrowseCommand.ExecuteAsync(fixture.Header,
            ["records/00000000", "records/00000001", "records/00000002"], output, stdout, stderr, token);

        Assert.Equal(1, exit);
        Assert.Equal(string.Empty, stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        var exports = json.RootElement.GetProperty("exports").EnumerateArray().ToArray();
        Assert.Equal(3, exports.Length);
        Assert.Equal("records/00000001", exports[1].GetProperty("id").GetString());
        Assert.Equal(domainFailure.Message, exports[1].GetProperty("error").GetString());
        Assert.False(exports[1].TryGetProperty("path", out _));
        await AssertCommittedAsync(exports[0], "records/00000000", Path.Combine(output, "first.bin"), first, token);
        await AssertCommittedAsync(exports[2], "records/00000002", Path.Combine(output, "\u00A0"), last, token);
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.False(File.Exists(Path.Combine(output, "invalid.bin")));
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>Negative-size domain validation now precedes output creation and destination-conflict checks, without changing existing files.</summary>
    /// <param name="destinationExists">Whether a conflicting output must remain unchanged after the rejection.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NegativeSizePreflightDoesNotCreateOutputOrTouchExistingDestination(bool destinationExists)
    {
        using var fixture = new Is7CabinetExportFixture(("nested/invalid.bin", [], ulong.MaxValue));
        var token = TestContext.Current.CancellationToken;
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var output = Path.Combine(fixture.Root, "output");
        var destination = Path.Combine(output, "nested", "invalid.bin");
        if (destinationExists)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await File.WriteAllTextAsync(destination, "keep existing output", token);
        }

        var domainFailure = await Assert.ThrowsAsync<NotSupportedException>(() =>
            source.OpenReadAsync(source.Catalog[0].Reference, token).AsTask());
        var exportFailure = await Assert.ThrowsAsync<NotSupportedException>(() =>
            CabinetExportService.ExportAsync(source, source.Catalog[0].Reference, output, token));
        Assert.Equal(domainFailure.Message, exportFailure.Message);
        if (destinationExists)
        {
            Assert.Equal("keep existing output", await File.ReadAllTextAsync(destination, token));
            Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        }
        else Assert.False(Directory.Exists(output));
    }

    /// <summary>Checks the existing CLI result fields against the actual committed file and its independently computed hash.</summary>
    /// <param name="result">One successful CLI export result.</param>
    /// <param name="identity">The expected original catalog identity.</param>
    /// <param name="path">The exact planned destination, including Unicode spelling.</param>
    /// <param name="bytes">The independently authored original payload.</param>
    /// <param name="token">The test lifetime for reading committed output.</param>
    private static async Task AssertCommittedAsync(JsonElement result, string identity, string path,
        byte[] bytes, CancellationToken token)
    {
        Assert.Equal(identity, result.GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("error").ValueKind);
        Assert.Equal(path, result.GetProperty("path").GetString());
        Assert.Equal(bytes.LongLength, result.GetProperty("bytes").GetInt64());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), result.GetProperty("sha256").GetString());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, token));
    }
}
