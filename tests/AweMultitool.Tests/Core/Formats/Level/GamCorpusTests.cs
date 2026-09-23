using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>
///     Acceptance gates for the <c>.gam</c> entity layer. Exact counts are asserted so a partial parse
///     fails loudly rather than quietly reading fewer objects.
/// </summary>
public sealed class GamCorpusTests(TestPaths paths)
{
    private const int ExpectedFiles = 35;
    private const int ExpectedObjects = 3299;
    private const int ExpectedClasses = 93;
    private const int ExpectedPropertyNames = 244;

    [CorpusFact]
    public void EveryEntityFileParsesAndConsumesItsBytesExactly()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var files = 0;
        var objects = 0;
        var classes = new HashSet<string>(StringComparer.Ordinal);
        var propertyNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in paths.GamFiles)
        {
            var data = File.ReadAllBytes(file);
            var level = GamFile.Parse(data, Path.GetFileName(file));

            // The count in the header must agree with what the stream actually holds, and the
            // stream must end exactly where the last object does.
            Assert.Equal(data.Length, level.BytesConsumed);
            Assert.Equal(4, level.LevelId.Length);

            foreach (var entity in level.Objects)
            {
                classes.Add(entity.ClassCode);
                foreach (var property in entity.Properties)
                {
                    propertyNames.Add(property.Name);
                }
            }

            objects += level.Objects.Count;
            files++;
        }

        Assert.Equal(ExpectedFiles, files);
        Assert.Equal(ExpectedObjects, objects);
        Assert.Equal(ExpectedClasses, classes.Count);
        Assert.Equal(ExpectedPropertyNames, propertyNames.Count);
    }

    /// <summary>
    ///     Every object's trailing checksum verifies. The parser mirrors the engine's additive rule
    ///     (<c>read_class</c> at <c>0x473b30</c>), so a decode regression in any dword-valued property
    ///     breaks this loudly rather than reading plausible-but-wrong values.
    /// </summary>
    [CorpusFact]
    public void EveryObjectChecksumVerifies()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        foreach (var file in paths.GamFiles)
        {
            var level = GamFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            Assert.All(level.Objects, entity => Assert.True(
                entity.IsChecksumValid,
                $"{Path.GetFileName(file)}: '{entity.Tag}' checksum 0x{entity.Checksum:X8} does not verify."));
        }
    }

    /// <summary>
    ///     Every object carries the placement fields the assembler relies on. Four of the 3,299 are
    ///     stubs with no properties at all, which is why this counts rather than asserting on all.
    /// </summary>
    [CorpusFact]
    public void EveryPopulatedObjectCarriesAPosition()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var placed = 0;
        var empty = 0;

        foreach (var file in paths.GamFiles)
        {
            foreach (var entity in GamFile.Parse(File.ReadAllBytes(file), file).Objects)
            {
                if (entity.Properties.Count == 0)
                {
                    empty++;
                    continue;
                }

                Assert.NotNull(entity.Get("PositionX"));
                Assert.NotNull(entity.Get("PositionY"));
                Assert.NotNull(entity.Get("PositionZ"));
                Assert.NotNull(entity.Get("ObjectTag"));
                placed++;
            }
        }

        Assert.Equal(4, empty);
        Assert.Equal(ExpectedObjects - 4, placed);
    }

    /// <summary>
    ///     Every <c>SpriteIndex</c> must address a real canvas in the container <c>SpriteDatabase</c>
    ///     names. This is the assumption the billboard layer rests on: the index is a chunk id, not a
    ///     position in the directory.
    /// </summary>
    /// <remarks>
    ///     One reference in the shipped data dangles — <c>C3DLEAVES</c> in <c>Level1.gam</c> asks
    ///     <c>icons.omt</c> for chunk 45, and that container holds only ids 0 to 11. It is an editor
    ///     marker rather than anything the player saw, and every world sprite resolves. Pinning it here
    ///     keeps a second dangling reference from slipping in unnoticed.
    /// </remarks>
    [CorpusFact]
    public void EverySpriteReferenceResolvesToACanvas()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var containers = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var resolved = 0;
        var unresolved = new List<string>();

        foreach (var file in paths.GamFiles)
        {
            foreach (var entity in GamFile.Parse(File.ReadAllBytes(file), file).Objects)
            {
                var database = entity.GetText("SpriteDatabase");
                var index = entity.GetWord("SpriteIndex");
                if (string.IsNullOrEmpty(database) || index is not { } chunkId || chunkId < 0)
                {
                    continue;
                }

                if (!containers.TryGetValue(database, out var canvasIds))
                {
                    canvasIds = LoadCanvasIds(database);
                    containers[database] = canvasIds;
                }

                if (canvasIds.Contains(chunkId))
                {
                    resolved++;
                }
                else
                {
                    unresolved.Add($"{Path.GetFileName(file)}: {entity.Tag} -> {database}#{chunkId}");
                }
            }
        }

        Assert.Equal(["Level1.gam: C3DLEAVES -> icons.omt#45"], unresolved);

        // 2,648 objects name a sprite database. One sets SpriteIndex to -1 — the designer's "no
        // sprite" — and is skipped above; one more is the dangling editor marker.
        Assert.Equal(2646, resolved);
    }

    private HashSet<int> LoadCanvasIds(string fileName)
    {
        var path = paths.OmtFiles.FirstOrDefault(candidate =>
            string.Equals(Path.GetFileName(candidate), fileName, StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(path);
        return OmtFile.GetFileList(File.ReadAllBytes(path))
            .Where(entry => entry.Directory == OmtFile.CanvasType)
            .Select(entry => entry.Id)
            .ToHashSet();
    }
}