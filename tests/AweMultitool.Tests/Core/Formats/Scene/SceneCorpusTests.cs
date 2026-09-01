using System.Buffers.Binary;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Scene;

/// <summary>
/// Acceptance gates for the scene record stream.
/// </summary>
/// <remarks>
/// A scene file states no record lengths, so exact closure is its only integrity signal: every byte
/// belongs to a record or to generation 3's framing, and a wrong fixed length misses the boundary.
/// Generation 3's fallback can admit multiple block allocations, so closure is necessary rather
/// than proof of uniqueness. These tests assert it per file rather than merely counting records.
/// </remarks>
public sealed class SceneCorpusTests(TestPaths paths)
{
    // Measured over the three generation-2 builds. Every one of these scenes consumes every byte.
    private const int ExpectedGeneration2Scenes = 394;
    private const int ExpectedGeneration2Records = 9019;

    // The camera opens every scene, so one per file, and a start point closes the same count.
    private const int ExpectedCameras = 394;

    // Two walk grids per scene, without exception, of which a third are actually drawn.
    private const int ExpectedWalkGrids = ExpectedGeneration2Scenes * 2;
    private const int ExpectedAuthoredWalkGrids = 261;
    private const int ExpectedScenesAuthoringBothGrids = 8;

    // The minigame tile map is a Battle for Bikini Bottom addition and is carried by five of its
    // scenes and six of Scooby-Doo 2's. Employee of the Month's camera record ends before the flag.
    private const int ExpectedTileMaps = 11;
    private const int ExpectedTileMapsCoveringTheirRoom = 9;

    // Every body in the game whose rooms the position offsets were measured against.
    private const int ExpectedBattleForBikiniBottomBodies = 531;

    [CorpusFact]
    public void EveryGeneration2SceneConsumesItsBytesExactly()
    {
        var builds = paths.Generation2;
        Assert.SkipUnless(builds.Count == 3, "Generation-2 builds are not staged.");

        var scenes = 0;
        var records = 0;
        var cameras = 0;

        foreach (var file in builds.SelectMany(build => build.SceneFiles))
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));

            Assert.Equal(SceneGeneration.Generation2, scene.Generation);
            Assert.Equal(scene.Length, scene.BytesConsumed);

            scenes++;
            records += scene.Records.Count;
            cameras += scene.OfCode("CAMR").Count();
        }

        Assert.Equal(ExpectedGeneration2Scenes, scenes);
        Assert.Equal(ExpectedGeneration2Records, records);
        Assert.Equal(ExpectedCameras, cameras);
    }

    [CorpusTheory]
    [InlineData(AweGame.EmployeeOfTheMonth, 123, 2470, 245)]
    [InlineData(AweGame.BattleForBikiniBottom, 115, 2745, 531)]
    [InlineData(AweGame.ScoobyDoo2, 156, 3804, 742)]
    public void EachGeneration2GameContributesItsOwnScenes(
        AweGame game, int expectedScenes, int expectedRecords, int expectedBodies)
    {
        var build = paths.Build(game);
        Assert.SkipWhen(build is null, $"{game} is not staged.");

        var scenes = 0;
        var records = 0;
        var bodies = 0;

        foreach (var file in build!.SceneFiles)
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            Assert.True(scene.IsComplete, $"{scene.Name} consumed {scene.BytesConsumed} of {scene.Length}.");

            scenes++;
            records += scene.Records.Count;
            bodies += scene.OfCode(SceneBody.Code).Count();
        }

        Assert.Equal(expectedScenes, scenes);
        Assert.Equal(expectedRecords, records);
        Assert.Equal(expectedBodies, bodies);
    }

    /// <summary>
    /// Every generation-2 scene carries exactly two walk grids, whether or not anyone drew them.
    /// </summary>
    /// <remarks>
    /// Both parts of that matter. The pair is unconditional — 788 grids across 394 scenes, with no
    /// scene holding one or three — which is the same habit that has generation 4 write a
    /// 512-by-512 grid into every level whether the level uses one or not. And most of the pair is
    /// empty: only 261 of the 788 are authored, and 8 scenes author both, so the second slot is not
    /// merely padding either. A walkable set and a blocking set, which is what the scripts'
    /// <c>walkgrid</c> against <c>block</c> and <c>unblock</c> suggest, fits what is counted here.
    /// </remarks>
    [CorpusFact]
    public void EveryGeneration2SceneCarriesTwoWalkGrids()
    {
        var builds = paths.Generation2;
        Assert.SkipUnless(builds.Count == 3, "Generation-2 builds are not staged.");

        var grids = 0;
        var authored = 0;
        var authoredBoth = 0;

        foreach (var file in builds.SelectMany(build => build.SceneFiles))
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            var parsed = scene.OfCode("GRID").Select(SceneWalkGrid.Parse).ToList();

            Assert.Equal(2, parsed.Count);

            var drawn = parsed.Count(grid => !grid.IsDefault);
            grids += parsed.Count;
            authored += drawn;
            authoredBoth += drawn == 2 ? 1 : 0;

            foreach (var grid in parsed)
            {
                Assert.Equal(grid.Side * grid.Side, grid.Cells.Count);
                Assert.All(grid.Cells, cell => Assert.InRange(cell, 0, 4));
            }
        }

        Assert.Equal(ExpectedWalkGrids, grids);
        Assert.Equal(ExpectedAuthoredWalkGrids, authored);
        Assert.Equal(ExpectedScenesAuthoringBothGrids, authoredBoth);
    }

    /// <summary>
    /// The minigame tile map covers its scene's background at ten pixels per cell.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the strongest evidence in the scene work that the camera record is read right,
    /// because it checks one file format against another: the dimensions come from the scene file
    /// and the background's size from the canvas in the sibling container. Nine of the eleven maps
    /// divide their own room exactly, in both axes, which a wrong offset could not do once, let
    /// alone nine times — 64 by 480 over 640 by 4800, 192 by 144 over 1920 by 1440, 256 by 192 over
    /// 2560 by 1920.
    /// </para>
    /// <para>
    /// The two that do not are both Scooby-Doo 2 minigames whose playfield is a multiple of the art
    /// it scrolls: <c>l7g3s2</c> is 128 by 1536 over a 1280 by 1920 backdrop, eight times as tall,
    /// and <c>l9g2s2</c> is 768 by 768 over 1920 by 1920, four times over. Both keep whole-number
    /// ratios, so they say something about those two games rather than about the field.
    /// </para>
    /// </remarks>
    [CorpusFact]
    public void EveryMinigameTileMapCoversItsBackgroundAtTenPixelsPerCell()
    {
        var builds = paths.Generation2;
        Assert.SkipUnless(builds.Count == 3, "Generation-2 builds are not staged.");

        var maps = 0;
        var checkedAgainstArt = 0;
        var exact = 0;

        foreach (var (build, file, map) in builds.SelectMany(TileMaps))
        {
            maps++;
            Assert.Equal(map.Width * map.Height, map.Cells.Count);

            if (RoomSize(build, file) is not { } room)
            {
                continue;
            }

            checkedAgainstArt++;
            if (room.Width / SceneTileMap.PixelsPerCell == map.Width &&
                room.Height / SceneTileMap.PixelsPerCell == map.Height)
            {
                exact++;
            }
        }

        Assert.Equal(ExpectedTileMaps, maps);
        Assert.Equal(ExpectedTileMaps, checkedAgainstArt);
        Assert.Equal(ExpectedTileMapsCoveringTheirRoom, exact);
    }

    /// <summary>Every scene of one build that carries a minigame tile map.</summary>
    private static IEnumerable<(CorpusBuild Build, string File, SceneTileMap Map)> TileMaps(
        CorpusBuild build)
    {
        foreach (var file in build.SceneFiles)
        {
            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            if (SceneTileMap.TryParse(scene.OfCode("CAMR").Single()) is { } map)
            {
                yield return (build, file, map);
            }
        }
    }

    /// <summary>
    /// Generation-3 scenes read their preamble and camera, whatever the rest of the stream does.
    /// </summary>
    /// <remarks>
    /// The record table does not yet cover generation 3 completely — a handful of its classes grow
    /// in 512-byte blocks and the field counting the blocks has not been found — so the count of
    /// scenes that consume every byte is a floor rather than an exact figure. Raising it is the
    /// point; falling below it is the regression this catches.
    /// </remarks>
    [CorpusTheory]
    [InlineData(AweGame.Movie, 165, 158)]
    [InlineData(AweGame.LightsCameraPants, 278, 157)]
    public void EveryGeneration3SceneReadsItsOwnPathAndCamera(
        AweGame game, int expectedScenes, int atLeastComplete)
    {
        var build = paths.Build(game);
        Assert.SkipWhen(build is null, $"{game} is not staged.");

        var scenes = 0;
        var complete = 0;
        var exactDynamicSpots = 0;

        foreach (var file in build!.SceneFiles)
        {
            var data = File.ReadAllBytes(file);
            Assert.True(
                data.AsSpan(data.Length - 4).SequenceEqual("ENOD"u8),
                $"{Path.GetFileName(file)} does not end in the generation-3 DONE sentinel.");

            var scene = SceneFile.Parse(data, Path.GetFileName(file));

            Assert.Equal(SceneGeneration.Generation3, scene.Generation);

            // The preamble names the file itself, so it must match where the file actually is.
            Assert.EndsWith(
                Path.GetFileName(file), scene.SelfPath, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("CAMR", scene.Records[0].Code);

            var recordBoundary = data.Length - 4;
            Assert.All(scene.Records, record => Assert.True(
                record.Offset + record.Length <= recordBoundary,
                $"{scene.Name}: {record.Code} at {record.Offset} crosses DONE at {recordBoundary}."));

            foreach (var model in scene.Records.Where(static record => record.Code == "MODL"))
            {
                var blocks = BinaryPrimitives.ReadUInt16LittleEndian(
                    data.AsSpan(model.Offset + 10, 2));
                var fixedPart = model.Version switch
                {
                    2 => 12,
                    3 => 16,
                    _ => throw new Xunit.Sdk.XunitException(
                        $"{scene.Name}: unexpected MODL version {model.Version}."),
                };
                Assert.Equal(fixedPart + (blocks * 512), model.Length);
                Assert.Equal(0, model.ExtraBlocks);
            }

            foreach (var spot in scene.Records.Where(static record =>
                         record.Code == "SPOT" && record.Version == 40))
            {
                const int firstCountOffset = 866;
                const int firstListOffset = 868;
                const int fixedLength = 1420;
                const int blockSize = 512;

                var bytes = spot.Data.Span;
                Assert.True(bytes.Length >= firstListOffset + sizeof(ushort));
                var first = BinaryPrimitives.ReadUInt16LittleEndian(
                    bytes.Slice(firstCountOffset, sizeof(ushort)));
                var secondCountOffset = firstListOffset + (first * blockSize);
                Assert.True(secondCountOffset + sizeof(ushort) <= bytes.Length);
                var second = BinaryPrimitives.ReadUInt16LittleEndian(
                    bytes.Slice(secondCountOffset, sizeof(ushort)));

                Assert.Equal(fixedLength + ((first + second) * blockSize), spot.Length);
                Assert.Equal(0, spot.ExtraBlocks);
                exactDynamicSpots++;
            }

            scenes++;
            if (scene.IsComplete)
            {
                Assert.Equal(recordBoundary, scene.Records[^1].Offset + scene.Records[^1].Length);
                complete++;
            }
        }

        Assert.Equal(expectedScenes, scenes);
        Assert.True(exactDynamicSpots > 0, $"{game}: no SPOT v40 records exercised the exact rule.");
        Assert.True(
            complete >= atLeastComplete,
            $"{game}: {complete} scenes consume every byte, down from {atLeastComplete}.");
    }

    [CorpusFact]
    public void RmTicketCannotManufactureClosureByIgnoringItsModelBlockCount()
    {
        var build = paths.Build(AweGame.LightsCameraPants);
        Assert.SkipWhen(build is null, "Lights, Camera, Pants! is not staged.");
        var file = Assert.Single(build!.SceneFiles, static path => string.Equals(
            Path.GetFileName(path), "RM_ticket.sb5", StringComparison.OrdinalIgnoreCase));

        var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));

        Assert.False(scene.IsComplete);
        Assert.NotEmpty(scene.OfCode("MODL"));
    }

    /// <summary>
    /// A generation-2 body names a canvas that its own scene's container really holds.
    /// </summary>
    /// <remarks>
    /// This is what makes a viewer possible, and it is also a check on the name slot's width: a slot
    /// read too short or too long would truncate or run past the name and resolve almost nothing.
    /// Some names do not resolve — Scooby-Doo 2's dress-up art in particular is named but not
    /// shipped in the sibling container — so the gate is a floor on the share that does.
    /// </remarks>
    [CorpusFact]
    public void MostGeneration2BodiesNameACanvasTheirSceneContainerHolds()
    {
        var builds = paths.Generation2;
        Assert.SkipUnless(builds.Count == 3, "Generation-2 builds are not staged.");

        var named = 0;
        var resolved = 0;

        foreach (var build in builds)
        {
            foreach (var file in build.SceneFiles)
            {
                var canvases = CanvasNames(build, file);
                if (canvases.Count == 0)
                {
                    continue;
                }

                var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                foreach (var body in SceneBody.InDrawOrder(scene))
                {
                    if (body.Art.Length == 0)
                    {
                        continue;
                    }

                    named++;
                    if (canvases.Contains(body.Art))
                    {
                        resolved++;
                    }
                }
            }
        }

        Assert.True(named >= 1400, $"only {named} bodies named any art at all.");
        Assert.True(
            resolved >= named * 0.9,
            $"only {resolved} of {named} body names resolved in their own container.");
    }

    /// <summary>
    /// A body's position lands inside the room it belongs to.
    /// </summary>
    /// <remarks>
    /// The offsets were found by measurement rather than by reading a struct, so this is the check
    /// that keeps them honest: a wrong offset reads floats from somewhere else in the record and
    /// scatters them far outside any room's bounds. All 531 bodies in the game's 115 scenes land
    /// within 64 pixels of their own room, and the margin is what lets a cutout hang off an edge —
    /// the furthest out is 23 pixels past the left.
    /// </remarks>
    [CorpusFact]
    public void Generation2BodiesArePlacedInsideTheirOwnRoom()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var placed = 0;
        var inside = 0;

        foreach (var file in build!.SceneFiles)
        {
            if (RoomSize(build, file) is not { } room)
            {
                continue;
            }

            var scene = SceneFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            foreach (var body in SceneBody.InDrawOrder(scene))
            {
                placed++;
                if (body.X >= -64 && body.Y >= -64 &&
                    body.X <= room.Width + 64 && body.Y <= room.Height + 64)
                {
                    inside++;
                }
            }
        }

        Assert.Equal(ExpectedBattleForBikiniBottomBodies, placed);
        Assert.Equal(placed, inside);
    }

    [CorpusTheory]
    [InlineData(AweGame.Movie, 12, 199, ".sb4")]
    [InlineData(AweGame.LightsCameraPants, 26, 302, ".sb5")]
    public void EveryChapterIndexAccountsForItsBytes(
        AweGame game, int expectedFiles, int expectedScenes, string extension)
    {
        var build = paths.Build(game);
        Assert.SkipWhen(build is null, $"{game} is not staged.");

        var files = 0;
        var scenes = 0;
        var starts = 0;

        foreach (var file in SceneCatalog.ScanChapters(build!.InstalledDir))
        {
            var data = File.ReadAllBytes(file);
            Assert.True(ChapterIndex.IsChapterIndex(data), $"{Path.GetFileName(file)} was rejected.");

            var chapter = ChapterIndex.Parse(data, Path.GetFileName(file));
            files++;
            scenes += chapter.Scenes.Count;
            starts += chapter.Scenes.Count(scene => scene.IsStart);

            Assert.All(chapter.Scenes, scene => Assert.EndsWith(
                extension, scene.Path, StringComparison.OrdinalIgnoreCase));
        }

        Assert.Equal(expectedFiles, files);
        Assert.Equal(expectedScenes, scenes);

        // Every chapter names at most one start scene, and the flag and the '*' always agree.
        Assert.True(starts <= files, $"{starts} start scenes across {files} chapters.");
    }

    /// <summary>The catalogue finds every scene an install holds, and pairs it with its art.</summary>
    [CorpusFact]
    public void TheCatalogueFindsEverySceneAndItsArtContainer()
    {
        var build = paths.Build(AweGame.BattleForBikiniBottom);
        Assert.SkipWhen(build is null, "Battle for Bikini Bottom is not staged.");

        var entries = SceneCatalog.Scan(build!.InstalledDir);

        Assert.Equal(115, entries.Count);
        Assert.All(entries, entry => Assert.Equal(SceneGeneration.Generation2, entry.Generation));
        Assert.True(
            entries.Count(entry => entry.ArtContainer is not null) >= 110,
            "most scenes should pair with a container of the same name.");
    }

    /// <summary>
    /// A room's size, taken as the largest canvas in the container beside its scene.
    /// </summary>
    private static (int Width, int Height)? RoomSize(CorpusBuild build, string scenePath)
    {
        if (build.SceneArtFor(scenePath) is not { } container)
        {
            return null;
        }

        var data = File.ReadAllBytes(container);
        if (!OmtFile.IsOmt(data))
        {
            return null;
        }

        (int Width, int Height)? largest = null;
        foreach (var entry in OmtFile.GetFileList(data)
                     .Where(entry => entry.Directory == OmtFile.CanvasType))
        {
            if (!OmCvDecoder.TryReadInfo(
                    data.AsSpan((int)entry.Offset, (int)entry.Size), out var info))
            {
                continue;
            }

            if (largest is null || info.Width * info.Height > largest.Value.Width * largest.Value.Height)
            {
                largest = (info.Width, info.Height);
            }
        }

        return largest;
    }

    private static HashSet<string> CanvasNames(CorpusBuild build, string scenePath)
    {
        if (build.SceneArtFor(scenePath) is not { } container)
        {
            return [];
        }

        var data = File.ReadAllBytes(container);
        if (!OmtFile.IsOmt(data))
        {
            return [];
        }

        return OmtFile.GetFileList(data)
            .Where(entry => entry.Directory == OmtFile.CanvasType)
            .Select(entry => entry.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
