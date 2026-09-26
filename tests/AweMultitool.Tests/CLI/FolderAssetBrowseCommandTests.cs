using System.CommandLine;
using System.Security.Cryptography;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks loose-file catalogs and the shared selected-export batch through the retained archive command.</summary>
public sealed class FolderAssetBrowseCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"awe-folder-command-{Guid.NewGuid():N}");
    private readonly string _input;
    private readonly string _output;

    /// <summary>Creates a private input folder and reserves a separate, initially absent output path.</summary>
    public FolderAssetBrowseCommandTests()
    {
        _input = Path.Combine(_root, "input");
        _output = Path.Combine(_root, "output");
        Directory.CreateDirectory(_input);
    }

    /// <summary>The new discovery alias resolves the same command without replacing its existing name or options.</summary>
    [Fact]
    public void AssetBrowseAliasPreservesArchiveCommandRegistration()
    {
        var command = ArchiveBrowseCommand.Create();
        var root = new RootCommand();
        root.Subcommands.Add(command);
        Assert.Equal("archive-browse", command.Name);
        Assert.Contains("asset-browse", command.Aliases);
        var parsed = root.Parse(["asset-browse", _input, "--entry", "nested/file.bin", "--output", _output]);
        Assert.Empty(parsed.Errors);
        Assert.Same(command, parsed.CommandResult.Command);
        Assert.Empty(root.Parse(["archive-browse", _input]).Errors);
    }

    /// <summary>Nested files and duplicate basenames retain relative identities without fabricated archive storage metadata.</summary>
    /// <returns>Completion after the actual command JSON and bounded-streaming capability have been checked.</returns>
    [Fact]
    public async Task CatalogPreservesNestedPathsAndDuplicateBasenames()
    {
        Write("second/deeper/same.bin", [3, 4, 5]);
        Write("first/same.bin", [1, 2]);
        Write("root {0}.txt", []);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(_input, [], null, stdout, stderr,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        var root = json.RootElement;
        Assert.Equal("folder", root.GetProperty("format").GetString());
        Assert.Equal(Path.GetFullPath(_input), root.GetProperty("sourcePath").GetString());
        Assert.Equal(new Uri(_input + Path.DirectorySeparatorChar).AbsoluteUri, root.GetProperty("sourceId").GetString());
        Assert.Equal(AssetBrowserCatalog.FolderCatalogFingerprintScope, root.GetProperty("catalogHashScope").GetString());
        Assert.Equal(32, Convert.FromHexString(root.GetProperty("catalogSha256").GetString()!).Length);
        Assert.Equal(3, root.GetProperty("totalEntries").GetInt32());
        foreach (var field in new[] { "headerPath", "headerSha256", "majorVersion", "formatVersion" })
            Assert.False(root.TryGetProperty(field, out _));
        var entries = root.GetProperty("entries").EnumerateArray().ToArray();
        string[] paths = ["first/same.bin", "root {0}.txt", "second/deeper/same.bin"];
        long[] sizes = [2, 0, 3];
        Assert.Equal(paths, entries.Select(entry => entry.GetProperty("id").GetString()));
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            Assert.Equal(index, entry.GetProperty("index").GetInt32());
            Assert.Equal(paths[index], entry.GetProperty("originalPath").GetString());
            Assert.Equal(paths[index], entry.GetProperty("exportPath").GetString());
            Assert.Equal(sizes[index], entry.GetProperty("bytes").GetInt64());
            Assert.False(entry.GetProperty("conflictingPath").GetBoolean());
            foreach (var field in new[] { "volume", "offset", "compressed", "storedBytes", "withinReadLimit" })
                Assert.False(entry.TryGetProperty(field, out _));
        }
        Assert.True(root.GetProperty("capabilities").GetProperty("selectedRawExport").GetBoolean());
        Assert.True(root.GetProperty("capabilities").GetProperty("streamedRawExport").GetBoolean());
        Assert.False(root.GetProperty("capabilities").TryGetProperty("maximumEntryBytes", out _));
        Assert.Empty(root.GetProperty("exports").EnumerateArray());
        Assert.False(Directory.Exists(_output));
    }

    /// <summary>Explicit selections export once per exact identity in catalog order using actual payload hashes.</summary>
    /// <returns>Completion after selected outputs, provenance and omitted siblings have been checked.</returns>
    [Fact]
    public async Task SelectedExportDeduplicatesAndPreservesRelativePaths()
    {
        Write("a/same.bin", [1, 2]);
        Write("b/same.bin", [3, 4]);
        Write("unselected.bin", [99]);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var token = TestContext.Current.CancellationToken;

        var exit = await ArchiveBrowseCommand.ExecuteAsync(_input, ["b/same.bin", "a/same.bin", "b/same.bin"],
            _output, stdout, stderr, token);

        Assert.Equal(0, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(3, json.RootElement.GetProperty("totalEntries").GetInt32());
        Assert.Equal(2, json.RootElement.GetProperty("entries").GetArrayLength());
        var exported = json.RootElement.GetProperty("exports").EnumerateArray().ToArray();
        Assert.Collection(exported,
            item => Assert.Equal("a/same.bin", item.GetProperty("id").GetString()),
            item => Assert.Equal("b/same.bin", item.GetProperty("id").GetString()));
        byte[][] expected = [[1, 2], [3, 4]];
        for (var index = 0; index < exported.Length; index++)
        {
            var item = exported[index];
            Assert.Equal(JsonValueKind.Null, item.GetProperty("error").ValueKind);
            Assert.Equal(2, item.GetProperty("bytes").GetInt64());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expected[index])), item.GetProperty("sha256").GetString());
            Assert.Equal(expected[index], await File.ReadAllBytesAsync(item.GetProperty("path").GetString()!, token));
        }
        Assert.False(File.Exists(Path.Combine(_output, "unselected.bin")));
        Assert.Equal(2, Directory.GetFiles(_output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Absent identities and implicit exports fail before any output directory or catalog JSON is published.</summary>
    /// <param name="absentIdentity">Whether the request mixes an existing and missing identity instead of omitting selection.</param>
    /// <returns>Completion after the existing invalid-selection exit contract is checked for folder inputs.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidSelectionCreatesNoOutput(bool absentIdentity)
    {
        Write("valid.bin", [1]);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        string[] selected = absentIdentity ? ["valid.bin", "missing.bin"] : [];

        var exit = await ArchiveBrowseCommand.ExecuteAsync(_input, selected, _output, stdout, stderr,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, exit);
        Assert.Equal("", stdout.ToString());
        Assert.Contains(absentIdentity ? "absent from this folder" : "requires one or more explicit --entry",
            stderr.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(_output));
    }

    /// <summary>An existing destination fails independently while earlier and later exports remain successful.</summary>
    /// <returns>Completion after original destination bytes and all per-item outcomes have been checked.</returns>
    [Fact]
    public async Task ExistingDestinationPreservesSuccessfulOutputsAndReportsFailure()
    {
        Write("a.bin", [1]);
        Write("b.bin", [2]);
        Write("c.bin", [3]);
        Directory.CreateDirectory(_output);
        await File.WriteAllBytesAsync(Path.Combine(_output, "b.bin"), new byte[] { 99 }, TestContext.Current.CancellationToken);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var token = TestContext.Current.CancellationToken;

        var exit = await ArchiveBrowseCommand.ExecuteAsync(_input, ["a.bin", "b.bin", "c.bin"],
            _output, stdout, stderr, token);

        Assert.Equal(1, exit);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        var exported = json.RootElement.GetProperty("exports").EnumerateArray().ToArray();
        Assert.Equal(3, exported.Length);
        Assert.Equal(JsonValueKind.Null, exported[0].GetProperty("error").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(exported[1].GetProperty("error").GetString()));
        Assert.Equal(JsonValueKind.Null, exported[2].GetProperty("error").ValueKind);
        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(Path.Combine(_output, "a.bin"), token));
        Assert.Equal(new byte[] { 99 }, await File.ReadAllBytesAsync(Path.Combine(_output, "b.bin"), token));
        Assert.Equal(new byte[] { 3 }, await File.ReadAllBytesAsync(Path.Combine(_output, "c.bin"), token));
        Assert.Equal(3, Directory.GetFiles(_output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>Cancellation suppresses catalog and output publication while retaining the command's existing exit code.</summary>
    /// <returns>Completion after a canceled folder request leaves both streams and the destination untouched.</returns>
    [Fact]
    public async Task CancellationSuppressesCatalogAndOutput()
    {
        Write("asset.bin", [1]);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exit = await ArchiveBrowseCommand.ExecuteAsync(_input, ["asset.bin"], _output,
            stdout, stderr, cancellation.Token);

        Assert.Equal(130, exit);
        Assert.Equal("", stdout.ToString());
        Assert.Equal("", stderr.ToString());
        Assert.False(Directory.Exists(_output));
    }

    /// <summary>The declared metadata hash stays unchanged when only same-length payload bytes change.</summary>
    /// <returns>Completion after both real catalogs have been compared independently of file payload contents.</returns>
    [Fact]
    public async Task CatalogHashDoesNotClaimPayloadIdentity()
    {
        Write("asset.bin", [1, 2]);
        using var before = new StringWriter();
        using var after = new StringWriter();
        using var stderr = new StringWriter();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(0, await ArchiveBrowseCommand.ExecuteAsync(_input, [], null, before, stderr, token));
        Write("asset.bin", [3, 4]);
        Assert.Equal(0, await ArchiveBrowseCommand.ExecuteAsync(_input, [], null, after, stderr, token));

        using var first = JsonDocument.Parse(before.ToString());
        using var second = JsonDocument.Parse(after.ToString());
        Assert.Equal(first.RootElement.GetProperty("catalogSha256").GetString(),
            second.RootElement.GetProperty("catalogSha256").GetString());
        Assert.Equal("", stderr.ToString());
    }

    /// <summary>Writes a small fixture beneath this test's private input root, creating nested directories as needed.</summary>
    /// <param name="relativePath">The fixed source-relative fixture name.</param>
    /// <param name="bytes">The exact original payload.</param>
    private void Write(string relativePath, byte[] bytes)
    {
        var path = Path.Combine(_input, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Removes only the private fixture root created by this test instance.</summary>
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
