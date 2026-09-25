// SPDX-License-Identifier: 0BSD
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Tests.Core.Formats.Gen4;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks Gen4 browser discovery without changing existing script classification, occurrence identity or source ownership.</summary>
/// <param name="paths">The existing optional private-corpus fixture locations.</param>
public sealed class Gen4ScriptBrowserCatalogTests(TestPaths paths)
{
    /// <summary>All definitions and recognized scripts retain original paths and stable ordering beside existing GAM and table entries.</summary>
    [Fact]
    public void ScanPreservesMixedOccurrencesAndExistingCatalogs()
    {
        using var directory = new ModelExportTestDirectory();
        var lastDefinition = Write(directory.Root, Path.Combine("z", "same.DEF"), "Name=last\r\n");
        var firstScript = Write(directory.Root, Path.Combine("a", "same.TXT"), "  *start\r\nPrInT café \u0080\r\nwait 1\r\n");
        var firstDefinition = Write(directory.Root, Path.Combine("a", "same.def"), "Caption=first\ncaption=café \u0080\n");
        var secondScript = Write(directory.Root, Path.Combine("z", "same.txt"), "fireprojectile target\n");
        var emptyDefinition = Write(directory.Root, "empty.def", "");
        var proseDefinition = Write(directory.Root, "prose.def", "No assignments here.\n");
        Write(directory.Root, "notes.txt", "A sentence about the game.\n");
        Write(directory.Root, "empty.txt", "\r\n \t\r\n");
        Write(directory.Root, "mixed.txt", "print valid\nnot-a-known-command x\n");
        Write(directory.Root, "ignored.def.backup", "Name=ignored\n");
        var gam = Path.Combine(directory.Root, "level.GAM");
        File.WriteAllBytes(gam, [.. "LEV1"u8, 0, 0, 0, 0]);
        var table = Path.Combine(directory.Root, "table.sb2");
        File.WriteAllBytes(table, [0, 0]);
        string[] expected = [firstDefinition, firstScript, emptyDefinition, proseDefinition, lastDefinition, secondScript];

        var result = ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);

        Assert.Equal(expected.Order(StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal),
            result.TextFiles.Select(source => source.Path));
        Assert.Equal(6, result.TextFiles.Select(source => source.Path).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, result.TextFiles.Count(source => source.Definition is not null));
        Assert.Equal(2, result.TextFiles.Count(source => source.Script is not null));
        Assert.Equal("café €", result.TextFiles.Single(source => source.Path == firstDefinition).Definition!.Value("CAPTION"));
        Assert.Equal(2, result.TextFiles.Single(source => source.Path == firstDefinition).Definition!.Entries.Count);
        Assert.Empty(result.TextFiles.Single(source => source.Path == emptyDefinition).Definition!.Entries);
        Assert.Empty(result.TextFiles.Single(source => source.Path == proseDefinition).Definition!.Entries);
        Assert.Equal(["  *start", "PrInT café €", "wait 1"],
            result.TextFiles.Single(source => source.Path == firstScript).Script!.Lines.Select(line => line.Raw));
        Assert.Equal("fireprojectile", Assert.Single(result.TextFiles.Single(source => source.Path == secondScript).Script!.Lines).Verb);
        Assert.Empty(result.TextFailures);
        Assert.Equal(gam, Assert.Single(result.Catalog.Levels).Path);
        Assert.Equal(table, Assert.Single(result.Tables).Path);
        Assert.Empty(result.Catalog.Failures);
        foreach (var source in result.TextFiles)
        {
            Assert.NotEqual(source.Definition is null, source.Script is null);
            Assert.Equal(Path.GetFileName(source.Path), source.Definition?.Name ?? source.Script!.Name);
            using var exclusive = File.Open(source.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
    }

    /// <summary>One unreadable file records its original path while neighboring text occurrences remain usable after handles close.</summary>
    /// <param name="extension">The definition or script extension whose source is locked during discovery.</param>
    [Theory]
    [InlineData(".def")]
    [InlineData(".txt")]
    public void ExpectedReadFailuresRetainTheirPathsWithoutDiscardingNeighbors(string extension)
    {
        using var directory = new ModelExportTestDirectory();
        var first = Write(directory.Root, "a.def", "Name=first");
        var blocked = Write(directory.Root, "b" + extension, extension == ".def" ? "Name=blocked" : "print blocked");
        var last = Write(directory.Root, "c.txt", "wait 1");
        ScriptBrowserCatalogResult result;
        using (var locked = File.Open(blocked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            result = ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);

        Assert.Equal([first, last], result.TextFiles.Select(source => source.Path));
        var failure = Assert.Single(result.TextFailures);
        Assert.Equal(blocked, failure.Path);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
        foreach (var file in new[] { first, blocked, last })
        {
            using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        var retry = ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        Assert.Equal(3, retry.TextFiles.Count);
        Assert.Empty(retry.TextFailures);
    }

    /// <summary>Pre-cancellation propagates instead of publishing an error row or touching an otherwise readable source.</summary>
    [Fact]
    public void CanceledDiscoveryDoesNotPublishPartialTextCatalog()
    {
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory.Root, "source.def", "Name=retained");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        var error = Assert.Throws<OperationCanceledException>(() => ScriptBrowserCatalog.Scan(directory.Root, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    /// <summary>Decoded source wrappers retain exactly one document after short-read, nonseekable borrowed streams are disposed.</summary>
    [Fact]
    public void TextSourcesRemainUsableAfterTheirParsingStreamsClose()
    {
        Gen4TextSource definition;
        Gen4TextSource script;
        using (var input = new Gen4TextProbeStream(Encoding.Latin1.GetBytes("Name=first\nname=café \u0080\n"), 2))
        {
            var parsed = DefFile.Parse(input, "same.def", TestContext.Current.CancellationToken);
            definition = new Gen4TextSource("original/one/same.def", parsed);
            Assert.Same(parsed, definition.Definition);
            Assert.Null(definition.Script);
            Assert.False(input.WasDisposed);
        }
        using (var input = new Gen4TextProbeStream("*start\nwait 1\n"u8.ToArray(), 1))
        {
            var parsed = Gen4ScriptFile.Parse(input, "same.txt", TestContext.Current.CancellationToken);
            script = new Gen4TextSource("original/two/same.txt", parsed);
            Assert.Same(parsed, script.Script);
            Assert.Null(script.Definition);
            Assert.False(input.WasDisposed);
        }

        Assert.Equal("original/one/same.def", definition.Path);
        Assert.Equal("café €", definition.Definition!.Value("name"));
        Assert.Equal("original/two/same.txt", script.Path);
        Assert.True(script.Script!.IsRecognizedScript);
        Assert.Equal(["*start", "wait 1"], script.Script.Lines.Select(line => line.Raw));
        Assert.Throws<ArgumentNullException>(() => new Gen4TextSource(null!, definition.Definition));
        Assert.Throws<ArgumentNullException>(() => new Gen4TextSource("none.def", (DefFile)null!));
        Assert.Throws<ArgumentNullException>(() => new Gen4TextSource("none.txt", (Gen4ScriptFile)null!));
    }

    /// <summary>Existing two-argument result construction leaves text empty; the new constructor freezes supplied collections.</summary>
    [Fact]
    public void ResultRetainsCompatibleDefaultsAndIndependentCollections()
    {
        using var directory = new ModelExportTestDirectory();
        Write(directory.Root, "one.def", "Key=value");
        var scanned = ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);
        var legacy = new ScriptBrowserCatalogResult(scanned.Catalog, scanned.Tables);
        Assert.Empty(legacy.TextFiles);
        Assert.Empty(legacy.TextFailures);
        var text = scanned.TextFiles.ToList();
        var failures = new List<Gen4TextFailure> { new("failed.def", "Original read failure") };
        var retained = new ScriptBrowserCatalogResult(scanned.Catalog, scanned.Tables, text, failures);
        text.Clear();
        failures.Clear();

        Assert.Same(scanned.TextFiles[0], Assert.Single(retained.TextFiles));
        Assert.Equal("failed.def", Assert.Single(retained.TextFailures).Path);
    }

    /// <summary>Integrated discovery retains the existing recorded Nighty Nightmare definitions and recognized scripts.</summary>
    [CorpusFact]
    public void NightyNightmareMatchesExistingTextCensus()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");

        var result = ScriptBrowserCatalog.Scan(build!.InstalledDir, TestContext.Current.CancellationToken);

        Assert.Empty(result.TextFailures);
        Assert.Equal(269, result.TextFiles.Count(source => source.Definition is not null));
        Assert.Equal(250, result.TextFiles.Count(source => source.Script is not null));
        Assert.Equal(4_387, result.TextFiles.Sum(source => source.Definition?.Entries.Count ?? 0));
        Assert.All(result.TextFiles.Where(source => source.Script is not null), source =>
        {
            Assert.False(source.Script!.IsEmpty);
            Assert.True(source.Script.IsRecognizedScript);
        });
    }

    /// <summary>Writes a small independently authored Windows-1252-compatible occurrence under the owned fixture root.</summary>
    /// <param name="root">The isolated directory retained by the test.</param>
    /// <param name="relative">The source occurrence's path, including exact extension case.</param>
    /// <param name="text">Latin-1 bytes, with 0x80 explicitly representing the Windows-1252 euro symbol.</param>
    /// <returns>The original full path expected in catalog rows or failures.</returns>
    private static string Write(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(text));
        return path;
    }
}
