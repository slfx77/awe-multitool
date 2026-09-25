using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Archives;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks that independent recovery exports retain their source layout and avoid portable name collisions.</summary>
public sealed class CarveExportDestinationsTests
{
    /// <summary>Matching source basenames in different directories publish independently with their relative layout preserved.</summary>
    [Fact]
    public async Task NestedMatchingBasenamesHaveIndependentDestinationsAndBytes()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var firstWave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var secondWave = StreamingOmtCarverFixture.Wave([9, 10, 11, 12]);
        var firstPath = WriteSource(Path.Combine(directory.Root, "first"), "map.omt", firstWave);
        var secondPath = WriteSource(Path.Combine(directory.Root, "second"), "map.omt", secondWave);
        using var result = await new CarveScanOperation().ExecuteAsync(new CarveScanRequest(directory.Root), token);
        var output = Path.Combine(directory.Root, "output");

        var plan = CarveExportDestinations.Plan(result, output);

        Assert.Equal(2, plan.Count);
        var first = Assert.Single(result.Sources, source => source.SourcePath == firstPath);
        var second = Assert.Single(result.Sources, source => source.SourcePath == secondPath);
        Assert.Equal(Path.Combine(output, "first", "map"), plan[first]);
        Assert.Equal(Path.Combine(output, "second", "map"), plan[second]);
        Assert.False(Directory.Exists(output));
        foreach (var source in result.Sources)
            Assert.True(await AweOperations.ExportCarvedAsync(
                new CarvedAssetExportRequest(source.SourceHandle, Assert.Single(source.Assets), plan[source]), token));
        Assert.Equal(firstWave, await File.ReadAllBytesAsync(Path.Combine(plan[first], "wave_00000080.wav"), token));
        Assert.Equal(secondWave, await File.ReadAllBytesAsync(Path.Combine(plan[second], "wave_00000080.wav"), token));
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>A direct file uses only its sanitized basename beneath the independent destination root.</summary>
    [Fact]
    public async Task DirectFilePlanUsesPortableBasenameWithoutCreatingOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var input = WriteSource(Path.Combine(directory.Root, "source", "nested"), "map .omt",
            StreamingOmtCarverFixture.Wave([1, 2, 3, 4]));
        using var result = await new CarveScanOperation().ExecuteAsync(
            new CarveScanRequest(input), TestContext.Current.CancellationToken);
        var output = Path.Combine(directory.Root, "output");

        var plan = CarveExportDestinations.Plan(result, output);

        var source = Assert.Single(result.Sources);
        Assert.Single(plan);
        Assert.Equal(Path.Combine(output, "map"), plan[source]);
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Sanitized duplicates compare case-insensitively and skip suffixes reserved by real source basenames.</summary>
    [Fact]
    public async Task SanitizedCollisionsReserveEveryOriginalDestinationBeforeSuffixing()
    {
        using var directory = new ModelExportTestDirectory();
        var wave = StreamingOmtCarverFixture.Wave([1, 2, 3, 4]);
        var plainPath = WriteSource(directory.Root, "a.omt", wave);
        var spacedPath = WriteSource(directory.Root, "A .omt", wave);
        var reservedPath = WriteSource(directory.Root, "a~2.omt", wave);
        using var result = await new CarveScanOperation().ExecuteAsync(
            new CarveScanRequest(directory.Root), TestContext.Current.CancellationToken);
        var output = Path.Combine(directory.Root, "output");

        var plan = CarveExportDestinations.Plan(result, output);

        Assert.Equal(3, plan.Count);
        var plain = Assert.Single(result.Sources, source => source.SourcePath == plainPath);
        var spaced = Assert.Single(result.Sources, source => source.SourcePath == spacedPath);
        var reserved = Assert.Single(result.Sources, source => source.SourcePath == reservedPath);
        Assert.Equal(Path.Combine(output, "a~2"), plan[reserved]);
        string[] expectedCollisionPaths = [Path.Combine(output, "a"), Path.Combine(output, "a~3")];
        Assert.Equal(expectedCollisionPaths.Order(StringComparer.OrdinalIgnoreCase),
            new[] { plan[plain], plan[spaced] }.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(3, plan.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var repeatedPlan = CarveExportDestinations.Plan(result, output);
        Assert.All(result.Sources, source => Assert.Equal(plan[source], repeatedPlan[source]));
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Writes one known recoverable wave inside the fixture's owned directory.</summary>
    /// <param name="root">The test directory or one of its children.</param>
    /// <param name="name">A portable source filename whose basename exercises output planning.</param>
    /// <param name="wave">The independently encoded bytes expected from that source's export.</param>
    /// <returns>The absolute source identity used to look up its planned destination.</returns>
    private static string WriteSource(string root, string name, byte[] wave)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        File.WriteAllBytes(path, StreamingOmtCarverFixture.Container([(128, wave, false)]));
        return path;
    }
}
