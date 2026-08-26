using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Gen4;

/// <summary>
/// Acceptance gates for the generation-4 entity readers, pinned to the corpus census.
/// </summary>
/// <remarks>
/// The level format states no lengths, so byte-exact consumption is the only integrity check — and
/// reaching the pinned object total with all sixteen files whole is only possible when the class-tail
/// dispatch is right, which is what makes these totals a real gate rather than a tautology.
/// </remarks>
public sealed class Gen4CorpusTests(TestPaths paths)
{
    private const int ExpectedLevelfileDirectories = 8;
    private const int ExpectedLevelfiles = 16;
    private const int ExpectedObjects = 5_633;
    private const int ExpectedPropertyRecords = 217_998;
    private const int ExpectedFourCcs = 14;
    private const int ExpectedPropertyKeys = 171;
    private const int ExpectedEmptyWalkGrids = 9;
    private const int ExpectedDefFiles = 269;
    private const int ExpectedDefRecords = 4_387;
    private const int ExpectedDefKeysCaseFolded = 145;
    private const int ExpectedDefFilesWithDuplicates = 38;
    private const int ExpectedTextFiles = 260;
    private const int ExpectedScripts = 250;
    private const int ExpectedProse = 7;
    private const int ExpectedEmptyScripts = 3;

    [CorpusFact]
    public void EveryLevelFileConsumesEveryByte()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");

        Assert.Equal(ExpectedLevelfileDirectories, build!.LevelfileDirs.Count);
        Assert.Equal(ExpectedLevelfiles, build.Levelfiles.Count);

        foreach (var file in build.Levelfiles)
        {
            var level = LevelFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            Assert.Equal(LevelDocument.FormatVersion, level.Version);
            Assert.True(level.IsComplete, $"{level.Name}: consumed {level.BytesConsumed} of {level.Length}.");
            Assert.Equal(LevelDocument.WalkGridBytes, level.WalkGrid.Length);
        }
    }

    [CorpusFact]
    public void TheLevelObjectsAndPropertiesMatchTheCensus()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");

        var objects = 0;
        var properties = 0;
        var emptyGrids = 0;
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in build!.Levelfiles)
        {
            var level = LevelFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            objects += level.Objects.Count;
            if (!level.HasWalkGrid)
            {
                emptyGrids++;
            }

            foreach (var entity in level.Objects)
            {
                codes.Add(entity.Code);
                properties += entity.Properties.Count;
                foreach (var property in entity.Properties)
                {
                    keys.Add(property.Key);
                }
            }
        }

        Assert.Equal(ExpectedObjects, objects);
        Assert.Equal(ExpectedPropertyRecords, properties);
        Assert.Equal(ExpectedFourCcs, codes.Count);
        Assert.Equal(ExpectedPropertyKeys, keys.Count);
        Assert.Equal(ExpectedEmptyWalkGrids, emptyGrids);
    }

    [CorpusFact]
    public void EachLevelFileHasItsCensusedObjectAndPropertyCounts()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");

        // Keyed by "<area>/<file>" because three files are named "hud" and two "menu"; the area is the
        // directory that owns the Levelfile directory, whatever case it spells it in.
        var expected = new Dictionary<string, (int Objects, int Properties)>(StringComparer.OrdinalIgnoreCase)
        {
            ["attack/attackhud"] = (9, 219),
            ["attack/plankhappy"] = (798, 38_375),
            ["cmn/gamemenu"] = (6, 202),
            ["jelly/jellyhud"] = (4, 90),
            ["jelly/sbbad"] = (871, 26_734),
            ["level1/level1hud"] = (4, 98),
            ["level1/sbhappy"] = (1_026, 38_306),
            ["menu/menu"] = (31, 892),
            ["menu/moviemenu"] = (18, 559),
            ["star1/hud"] = (9, 224),
            ["star1/patfly"] = (31, 1_215),
            ["star1/pathappy"] = (843, 37_621),
            ["star2/hud"] = (41, 983),
            ["star2/patbad"] = (1_269, 48_336),
            ["whale/hud"] = (15, 218),
            ["whale/plankbad"] = (658, 23_926),
        };

        foreach (var file in build!.Levelfiles)
        {
            var area = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))!);
            var key = $"{area}/{Path.GetFileName(file)}";
            Assert.True(expected.TryGetValue(key, out var want), $"unexpected level file {key}.");

            var level = LevelFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            Assert.Equal(want.Objects, level.Objects.Count);
            Assert.Equal(want.Properties, level.Objects.Sum(o => o.Properties.Count));
        }
    }

    [CorpusFact]
    public void TheClassDescriptionsResolveKeysLastWins()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");

        Assert.Equal(ExpectedDefFiles, build!.DefFiles.Count);

        var records = 0;
        var withDuplicates = 0;
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in build.DefFiles)
        {
            var def = DefFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            records += def.Entries.Count;
            if (def.Entries.Count != def.Resolved.Count)
            {
                withDuplicates++;
            }

            foreach (var key in def.Resolved.Keys)
            {
                keys.Add(key);
            }
        }

        Assert.Equal(ExpectedDefRecords, records);
        Assert.Equal(ExpectedDefKeysCaseFolded, keys.Count);
        Assert.Equal(ExpectedDefFilesWithDuplicates, withDuplicates);

        // The load-bearing case: a first-wins reader would leave this button un-clickable.
        var button = build.File("DEF/menu/button1.def");
        Assert.NotNull(button);
        var parsed = DefFile.Parse(File.ReadAllBytes(button!), "button1.def");
        Assert.Equal("click", parsed.Value("Condition1"));
    }

    [CorpusFact]
    public void TheScriptsSplitFromProse()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipWhen(build is null, "Nighty Nightmare is not staged.");

        Assert.Equal(ExpectedTextFiles, build!.TextFiles.Count);

        var scripts = 0;
        var prose = 0;
        var empty = 0;

        foreach (var file in build.TextFiles)
        {
            var text = Windows1252.GetString(File.ReadAllBytes(file));
            if (Gen4ScriptFile.ParseText(text, Path.GetFileName(file)).IsEmpty)
            {
                empty++;
            }
            else if (Gen4ScriptFile.IsScript(text))
            {
                scripts++;
            }
            else
            {
                prose++;
            }
        }

        Assert.Equal(ExpectedScripts, scripts);
        Assert.Equal(ExpectedProse, prose);
        Assert.Equal(ExpectedEmptyScripts, empty);
    }
}
