using System.Security.Cryptography;
using AweMultitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks the shared source against real IS5/IS7 cabinets without expanding them into the corpus.</summary>
public sealed class CabinetCorpusTests(TestPaths paths, ITestOutputHelper output)
{
    /// <summary>Every available cabinet record must decode exactly; representative originals also match independently installed files.</summary>
    [CorpusFact]
    public async Task EveryAvailableCabinetRetainsExactRecordPayloads()
    {
        Assert.SkipUnless(paths.Builds.Count > 0, "External Sample/Builds corpus is unavailable.");
        var versions = new HashSet<int>();
        var total = 0;
        foreach (var build in paths.Builds)
        {
            var header = Directory.EnumerateFiles(build.BuildDir)
                .Single(path => Path.GetFileName(path).Equals("data1.hdr", StringComparison.OrdinalIgnoreCase));
            await using var source = new InstallShieldAssetSource(header);
            versions.Add(source.MajorVersion);
            Assert.Equal(source.Catalog.Count, source.Catalog.Select(entry => entry.Reference).Distinct().Count());
            Assert.Equal(source.Catalog.Count, source.Catalog.Select(entry => entry.ExportPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var matchedInstalled = 0;
            long bytes = 0;
            foreach (var entry in source.Catalog)
            {
                await using var stream = await source.OpenReadAsync(entry.Reference, TestContext.Current.CancellationToken);
                Assert.Equal(entry.Length, stream.Length);
                bytes += stream.Length;
                // Install layout casing can differ from the source header on Linux; compare only exact existing paths here.
                var installed = Path.Combine(build.InstalledDir, entry.ExportPath.Replace('/', Path.DirectorySeparatorChar));
                if (matchedInstalled >= 3 || !File.Exists(installed) || entry.Length == 0 || entry.OriginalPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                await using var expected = File.OpenRead(installed);
                Assert.Equal(await SHA256.HashDataAsync(expected, TestContext.Current.CancellationToken),
                    await SHA256.HashDataAsync(stream, TestContext.Current.CancellationToken));
                matchedInstalled++;
            }
            Assert.True(matchedInstalled > 0, "No exact installed path was available for comparison in " + build.BuildName);
            total += source.Catalog.Count;
            output.WriteLine($"{build.BuildName}: IS{source.MajorVersion}, {source.Catalog.Count} records, {bytes} decoded bytes, {matchedInstalled} installed SHA-256 comparisons");
        }
        Assert.Contains(5, versions);
        Assert.Contains(7, versions);
        output.WriteLine($"Total: {total} exact cabinet record reads across {paths.Builds.Count} builds.");
    }
}
