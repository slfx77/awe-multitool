using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks actual mixed script discovery, retained source identity and hashes without a native browser or corpus.</summary>
public sealed class ScriptBrowserCatalogTests
{
    private static readonly string[] ExpectedTableNames =
        ["alpha.sb3", "same.sb2", "same.sb2", "same.SB3", "talk.Sd2", "zulu.SBT"];
    /// <summary>All table extensions and duplicate filenames retain their paths, content hashes and existing filename ordering.</summary>
    [Fact]
    public void ScanRetainsMixedCatalogOccurrencesAndExactHashes()
    {
        using var directory = new ModelExportTestDirectory();
        var expected = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        AddTable(expected, directory.Root, Path.Combine("z", "zulu.SBT"), "last\n");
        AddTable(expected, directory.Root, Path.Combine("a", "alpha.sb3"), "first\n");
        AddTable(expected, directory.Root, Path.Combine("one", "same.sb2"), "one\tactor\n");
        AddTable(expected, directory.Root, Path.Combine("two", "same.sb2"), "two\tactor\n");
        AddTable(expected, directory.Root, Path.Combine("three", "same.SB3"), "third\n");
        AddTable(expected, directory.Root, "talk.Sd2", "Scene\tConver.\tLine\n", "room\ta\tHello\n");
        var levelPath = Write(directory.Root, Path.Combine("levels", "Level1.GAM"), [.. "LEV1"u8, 0, 0, 0, 0]);

        var result = ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);

        Assert.Equal(ExpectedTableNames,
            result.Tables.Select(static table => table.Table.Name));
        Assert.Equal(expected.Count, result.Tables.Select(static table => table.Path).Distinct(StringComparer.Ordinal).Count());
        foreach (var source in result.Tables)
        {
            var bytes = expected[source.Path];
            Assert.Equal(Path.GetFileName(source.Path), source.Table.Name);
            Assert.Equal(bytes.Length, source.Table.BytesConsumed);
            Assert.Equal(ScriptTableFile.Parse(bytes).ToText(), source.Table.ToText());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), source.Sha256);
        }
        var repeated = result.Tables.Where(static source => source.Table.Name == "same.sb2").ToArray();
        Assert.Equal(2, repeated.Length);
        Assert.NotEqual(repeated[0].Path, repeated[1].Path);
        Assert.NotEqual(repeated[0].Sha256, repeated[1].Sha256);
        Assert.NotSame(repeated[0].Table, repeated[1].Table);
        Assert.Equal(ScriptTableKind.Dialogue, Assert.Single(result.Tables,
            static source => source.Table.Name == "talk.Sd2").Table.Kind);
        var level = Assert.Single(result.Catalog.Levels);
        Assert.Equal(levelPath, level.Path);
        Assert.Equal("LEV1", level.Level.LevelId);
        Assert.Empty(level.Level.Objects);
        Assert.Empty(result.Catalog.Failures);

        var kinds = new BrowserTypeFilterSelection();
        kinds.ReplaceOptions(ScriptBrowserCatalog.CreateTypeFilterOptions(
            result.Catalog.Levels.Count, result.Tables.Select(source => source.Table.Kind)));
        Assert.Equal(1, kinds.Options.Single(option => option.Id == "Levels").Count);
        Assert.Equal(5, kinds.Options.Single(option => option.Id == nameof(ScriptTableKind.Script)).Count);
        Assert.Equal(1, kinds.Options.Single(option => option.Id == nameof(ScriptTableKind.Dialogue)).Count);
        kinds.SetSelected("Levels", false);
        kinds.SetSelected(nameof(ScriptTableKind.Dialogue), false);
        kinds.ReplaceOptions(ScriptBrowserCatalog.CreateTypeFilterOptions(0, Array.Empty<ScriptTableKind>()));
        Assert.All(kinds.Options, option => Assert.Equal(0, option.Count));
        Assert.False(kinds.IsSelected("Levels"));
        Assert.False(kinds.IsSelected(nameof(ScriptTableKind.Dialogue)));
        kinds.SetSelected("Levels", true);
        Assert.True(kinds.IsSelected("Levels"));
        Assert.False(kinds.IsSelected(nameof(ScriptTableKind.Dialogue)));
    }

    /// <summary>Malformed tables and extension-sharing saves are skipped while an exactly empty table remains catalogued.</summary>
    [Fact]
    public void ScanSkipsInvalidTablesAndRetainsLegitimateEmptyTable()
    {
        using var directory = new ModelExportTestDirectory();
        var empty = Write(directory.Root, "empty.sb2", [0, 0]);
        Write(directory.Root, "users.sb3", [0, 0, 1, 2, 3]);
        Write(directory.Root, "truncated.sd2", [1, 0, 4, 0, 0x40]);
        Write(directory.Root, "oversized.sbt", [1, 0, 1, 0x10]);
        Write(directory.Root, "too-many.sb2", [1, 0x20]);
        Write(directory.Root, "ignored.sbt.backup", [0, 0]);
        Write(directory.Root, "ignored.sb4", [0, 0]);
        Write(directory.Root, "broken.gam", [0]);

        var result = ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);

        var source = Assert.Single(result.Tables);
        Assert.Equal(empty, source.Path);
        Assert.True(source.Table.IsEmpty);
        Assert.Equal(2, source.Table.BytesConsumed);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(new byte[] { 0, 0 })), source.Sha256);
        Assert.Empty(result.Catalog.Levels);
        Assert.Contains("broken.gam", Assert.Single(result.Catalog.Failures), StringComparison.Ordinal);
    }

    /// <summary>Cancellation takes precedence over filesystem access, while uncanceled empty and missing roots keep distinct results.</summary>
    [Fact]
    public void ScanPreservesEmptyMissingAndCanceledRootBehavior()
    {
        using var directory = new ModelExportTestDirectory();
        var canceled = new CancellationToken(canceled: true);
        var missing = Assert.Throws<OperationCanceledException>(() => ScriptBrowserCatalog.Scan(directory.Root, canceled));
        Assert.Equal(canceled, missing.CancellationToken);
        Assert.False(Directory.Exists(directory.Root));
        Assert.Throws<DirectoryNotFoundException>(() =>
            ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken));
        Directory.CreateDirectory(directory.Root);

        var empty = ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken);

        Assert.Empty(empty.Tables);
        Assert.Empty(empty.Catalog.Levels);
        Assert.Empty(empty.Catalog.Failures);
        Write(directory.Root, "present.sb2", [0, 0]);
        var populated = Assert.Throws<OperationCanceledException>(() => ScriptBrowserCatalog.Scan(directory.Root, canceled));
        Assert.Equal(canceled, populated.CancellationToken);
        Assert.Single(ScriptBrowserCatalog.Scan(directory.Root, TestContext.Current.CancellationToken).Tables);
    }

    /// <summary>Uses the existing fixture encoding convention to retain each written raw table as an independent hash oracle.</summary>
    /// <param name="expected">The test-owned path-to-byte expectations.</param>
    /// <param name="root">The isolated fixture root.</param>
    /// <param name="relativePath">The authored occurrence's relative path and extension case.</param>
    /// <param name="lines">Latin-1-compatible lines with explicitly authored terminators.</param>
    private static void AddTable(Dictionary<string, byte[]> expected, string root, string relativePath, params string[] lines)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(checked((ushort)lines.Length));
        foreach (var line in lines)
        {
            var bytes = Encoding.Latin1.GetBytes(line);
            writer.Write(checked((ushort)bytes.Length));
            foreach (var value in bytes) writer.Write((byte)(value ^ 0x30));
        }
        var data = stream.ToArray();
        expected.Add(Write(root, relativePath, data), data);
    }

    /// <summary>Writes one small source occurrence under the existing isolated-directory fixture.</summary>
    /// <param name="root">The owned fixture root.</param>
    /// <param name="relativePath">The exact source occurrence path.</param>
    /// <param name="bytes">The complete independently authored source bytes.</param>
    /// <returns>The actual source path returned by catalog discovery.</returns>
    private static string Write(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
