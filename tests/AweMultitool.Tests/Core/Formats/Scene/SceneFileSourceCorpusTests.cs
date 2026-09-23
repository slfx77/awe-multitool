using AweMultitool.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Formats.Scene;

/// <summary>Compares retained scene sources with one existing memory parse at a time across available staged builds.</summary>
/// <param name="paths">The existing external-corpus locator, including AWT_SAMPLE_DIRECTORY support.</param>
public sealed class SceneFileSourceCorpusTests(TestPaths paths)
{
    /// <summary>Every staged scene preserves metadata, record and trailer bytes, and decoded body, grid and tile-map values.</summary>
    [CorpusFact]
    public void EveryAvailableSceneMatchesFileBackedMetadataPayloadsAndConsumers()
    {
        var builds = paths.Generation2.Concat(paths.Generation3).ToArray();
        Assert.SkipUnless(builds.Length > 0, "Generation-2 and generation-3 scene builds are not staged.");
        var cancellationToken = TestContext.Current.CancellationToken;
        var totalScenes = 0;
        var totalRecords = 0;
        var totalBodies = 0;
        var totalGrids = 0;
        var totalTileMaps = 0;
        long totalBytes = 0;
        foreach (var build in builds)
        {
            var scenes = 0;
            var records = 0;
            var bodies = 0;
            var grids = 0;
            var tileMaps = 0;
            long bytes = 0;
            foreach (var file in build.SceneFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                using var memory = SceneFile.Parse(File.ReadAllBytes(file), name);
                using var retained = SceneFile.OpenFile(file, name, cancellationToken);
                Assert.Equal((memory.Name, memory.Generation, memory.SelfPath, memory.HasTerminator,
                        memory.BytesConsumed, memory.Length, memory.IsComplete),
                    (retained.Name, retained.Generation, retained.SelfPath, retained.HasTerminator,
                        retained.BytesConsumed, retained.Length, retained.IsComplete));
                Assert.True(retained.IsComplete, $"{build.Game}/{name}: consumed {retained.BytesConsumed} of {retained.Length} bytes.");
                Assert.Equal(memory.Records.Count, retained.Records.Count);
                for (var index = 0; index < memory.Records.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var expected = memory.Records[index];
                    var actual = retained.Records[index];
                    Assert.Equal((expected.Code, expected.Version, expected.Offset, expected.Length,
                            expected.ExtraBlocks, expected.TrailingLength, expected.Name),
                        (actual.Code, actual.Version, actual.Offset, actual.Length,
                            actual.ExtraBlocks, actual.TrailingLength, actual.Name));
                    Assert.True(expected.Data.Span.SequenceEqual(actual.Data.Span),
                        $"{build.Game}/{name}: tagged bytes differ for {actual.Code} at {actual.Offset}.");
                    Assert.True(expected.TrailingData.Span.SequenceEqual(actual.TrailingData.Span),
                        $"{build.Game}/{name}: trailer bytes differ for {actual.Code} at {actual.Offset}.");
                    if (CompareBody(expected, actual)) bodies++;
                    if (actual.Code == "GRID")
                    {
                        CompareGrid(expected, actual);
                        grids++;
                    }
                    if (actual.Code == "CAMR" && CompareTileMap(expected, actual)) tileMaps++;
                }
                scenes++;
                records += retained.Records.Count;
                bytes += retained.Length;
            }
            Assert.Equal(ExpectedScenes(build.Game), scenes);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{build.Game}: scenes={scenes}, records={records}, bytes={bytes}, bodies={bodies}, grids={grids}, tileMaps={tileMaps}.");
            totalScenes += scenes;
            totalRecords += records;
            totalBodies += bodies;
            totalGrids += grids;
            totalTileMaps += tileMaps;
            totalBytes += bytes;
        }
        Assert.Equal(builds.Sum(build => ExpectedScenes(build.Game)), totalScenes);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Scene source parity total: builds={builds.Length}, scenes={totalScenes}, records={totalRecords}, bytes={totalBytes}, " +
            $"bodies={totalBodies}, grids={totalGrids}, tileMaps={totalTileMaps}.");
    }

    /// <summary>Preserves the existing scene census for each available build instead of silently reducing corpus coverage.</summary>
    /// <param name="game">One of the five scene-bearing games selected by TestPaths.</param>
    /// <returns>The file count already pinned by SceneCorpusTests.</returns>
    private static int ExpectedScenes(AweGame game) => game switch
    {
        AweGame.EmployeeOfTheMonth => 123,
        AweGame.BattleForBikiniBottom => 115,
        AweGame.ScoobyDoo2 => 156,
        AweGame.Movie => 165,
        AweGame.LightsCameraPants => 278,
        _ => throw new ArgumentOutOfRangeException(nameof(game), game, "This game has no established scene census.")
    };

    /// <summary>Compares art naming and all decoded body placement values while preserving each record association.</summary>
    /// <param name="expected">The existing memory-backed record.</param>
    /// <param name="actual">The corresponding retained file-backed record.</param>
    /// <returns>Whether this occurrence contains a decoded body.</returns>
    private static bool CompareBody(SceneRecord expected, SceneRecord actual)
    {
        var memory = SceneBody.TryParse(expected);
        var retained = SceneBody.TryParse(actual);
        Assert.Equal(memory is null, retained is null);
        if (memory is null) return false;
        Assert.NotNull(retained);
        Assert.Same(expected, memory.Record);
        Assert.Same(actual, retained.Record);
        Assert.Equal((memory.Art, memory.X, memory.Y, memory.Depth, memory.IsPath),
            (retained.Art, retained.X, retained.Y, retained.Depth, retained.IsPath));
        return true;
    }

    /// <summary>Compares all walk-grid geometry fields and the full retained cell sequence.</summary>
    /// <param name="expected">The existing memory-backed GRID occurrence.</param>
    /// <param name="actual">The corresponding retained file-backed GRID occurrence.</param>
    private static void CompareGrid(SceneRecord expected, SceneRecord actual)
    {
        var memory = SceneWalkGrid.Parse(expected);
        var retained = SceneWalkGrid.Parse(actual);
        Assert.Equal((memory.HalfExtent, memory.CellSize, memory.Origin, memory.Side, memory.IsDefault),
            (retained.HalfExtent, retained.CellSize, retained.Origin, retained.Side, retained.IsDefault));
        Assert.Equal(memory.Cells, retained.Cells);
    }

    /// <summary>Compares tile-map presence, dimensions and every decoded cell without retaining other files' payloads.</summary>
    /// <param name="expected">The existing memory-backed camera occurrence.</param>
    /// <param name="actual">The corresponding retained file-backed camera occurrence.</param>
    /// <returns>Whether this camera contains a decoded tile map.</returns>
    private static bool CompareTileMap(SceneRecord expected, SceneRecord actual)
    {
        var memory = SceneTileMap.TryParse(expected);
        var retained = SceneTileMap.TryParse(actual);
        Assert.Equal(memory is null, retained is null);
        if (memory is null) return false;
        Assert.NotNull(retained);
        Assert.Equal((memory.Width, memory.Height), (retained.Width, retained.Height));
        Assert.Equal(memory.Cells, retained.Cells);
        return true;
    }
}
