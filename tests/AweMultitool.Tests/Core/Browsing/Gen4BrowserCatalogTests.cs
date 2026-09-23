using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Tests.Core.Formats.Gen4;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks portable generation-4 discovery against actual synthetic install folders and original browser rules.</summary>
public sealed class Gen4BrowserCatalogTests
{
    /// <summary>Case-insensitive directory discovery preserves path sorting, duplicate names, incomplete documents and per-file skips.</summary>
    [Fact]
    public void ScanPreservesCandidatesOrderingMetadataAndSkipBehavior()
    {
        using var directory = new ModelExportTestDirectory();
        var alpha = Write(directory.Root, Path.Combine("aArea", "LeVeLfIlE", "alpha"), Gen4StreamFixture.MixedLevel());
        var partial = Write(directory.Root, Path.Combine("aArea", "LeVeLfIlE", "partial"), Gen4StreamFixture.IncompleteLevel());
        var duplicate = Write(directory.Root, Path.Combine("BArea", "LEVELFILE", "alpha"), Gen4StreamFixture.MixedLevel(marked: false));
        var zulu = Write(directory.Root, Path.Combine("zArea", "levelfile", "Zulu"), Gen4StreamFixture.MixedLevel());
        var broken = Write(directory.Root, Path.Combine("aArea", "LeVeLfIlE", "broken"), [1, 2, 3]);
        var locked = Write(directory.Root, Path.Combine("aArea", "LeVeLfIlE", "locked"), Gen4StreamFixture.MixedLevel());
        Write(directory.Root, Path.Combine("aArea", "LeVeLfIlE", "empty"), []);
        Write(directory.Root, Path.Combine("aArea", "LeVeLfIlE", "ignored.bin"), Gen4StreamFixture.MixedLevel());
        Write(directory.Root, Path.Combine("aArea", "LeVeLfIlE", "nested", "ignored"), Gen4StreamFixture.MixedLevel());
        Write(directory.Root, Path.Combine("aArea", "Levelfiles", "ignored"), Gen4StreamFixture.MixedLevel());
        Write(directory.Root, "ignored", Gen4StreamFixture.MixedLevel());
        using var unavailable = File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None);
        var token = TestContext.Current.CancellationToken;

        var candidates = Gen4Catalog.Levelfiles(directory.Root, token);
        var entries = Gen4BrowserCatalog.Scan(directory.Root, token);

        Assert.Equal([alpha, broken, locked, partial, duplicate, zulu], candidates);
        Assert.Equal(candidates, Gen4Catalog.Levelfiles(directory.Root));
        Assert.Equal([alpha, partial, duplicate, zulu], entries.Select(static entry => entry.Path));
        Assert.Equal(["aArea · alpha", "aArea · partial", "BArea · alpha", "zArea · Zulu"],
            entries.Select(static entry => entry.DisplayName));
        Assert.Equal([3, 1, 3, 3], entries.Select(static entry => entry.ObjectCount));
        Assert.Equal([3, 0, 3, 3], entries.Select(static entry => entry.PropertyCount));
        Assert.Equal([true, false, false, true], entries.Select(static entry => entry.HasWalkGrid));
        foreach (var entry in entries)
        {
            Assert.Equal(Path.GetRelativePath(directory.Root, entry.Path), entry.RelativePath);
            using var exclusive = File.Open(entry.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(exclusive.CanRead);
        }
        Assert.Empty(Gen4Catalog.Levelfiles(Path.GetDirectoryName(alpha)!));
    }

    /// <summary>Missing and empty roots retain empty results while pre-cancellation propagates for every root state.</summary>
    [Fact]
    public void MissingEmptyAndPopulatedRootsPreserveCancellationContract()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var canceled = new CancellationToken(canceled: true);
        for (var state = 0; state < 3; state++)
        {
            if (state == 1) Directory.CreateDirectory(directory.Root);
            if (state == 2) Write(directory.Root, Path.Combine("area", "Levelfile", "level"), Gen4StreamFixture.MixedLevel());
            if (state < 2)
            {
                Assert.Empty(Gen4Catalog.Levelfiles(directory.Root, token));
                Assert.Empty(Gen4BrowserCatalog.Scan(directory.Root, token));
            }
            else
            {
                Assert.Single(Gen4Catalog.Levelfiles(directory.Root, token));
                Assert.Single(Gen4BrowserCatalog.Scan(directory.Root, token));
            }
            Assert.Equal(canceled, Assert.ThrowsAny<OperationCanceledException>(() =>
                Gen4Catalog.Levelfiles(directory.Root, canceled)).CancellationToken);
            Assert.Equal(canceled, Assert.ThrowsAny<OperationCanceledException>(() =>
                Gen4BrowserCatalog.Scan(directory.Root, canceled)).CancellationToken);
            if (state == 0) Assert.False(Directory.Exists(directory.Root));
        }
    }

    /// <summary>Writes one independently encoded source occurrence into the existing owned temporary-directory fixture.</summary>
    /// <param name="root">The unique test root.</param>
    /// <param name="relativePath">The exact occurrence path and extension case.</param>
    /// <param name="bytes">The synthetic file's raw bytes.</param>
    /// <returns>The full path expected in portable catalog results.</returns>
    private static string Write(string root, string relativePath, byte[] bytes)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
