using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>
///     Gates for the entity class tables recovered from the two generation-one executables — the
///     mapping that gives <c>.gam</c> objects their 3D bodies and levels their skies.
/// </summary>
public sealed class GamClassTableTests(TestPaths paths)
{
    [Fact]
    public void RegistryHoldsEveryEngineClass()
    {
        // The engine's own registry at VA 0x4f2928 has 121 records (one '----' separator skipped).
        Assert.Equal(121, GamClassTable.Default.Entries.Count);
    }

    [Fact]
    public void CodesResolveToTheirClasses()
    {
        Assert.Equal("C3DPhoneBooth", GamClassTable.Default.Find("3PHO")?.Class);
        Assert.Equal("C3DJimmy", GamClassTable.Default.Find("3JIM")?.Class);
        Assert.Equal("C3DRock", GamClassTable.Default.Find("3ROK")?.Class);
        Assert.Null(GamClassTable.Default.Find("XXXX"));
    }

    [Fact]
    public void CompiledInContainersAreRecovered()
    {
        // The booth's constructor pushes phone.omt (VA 0x43579e); the container's only shape is 0.
        var booth = GamClassTable.Default.Find("3PHO");
        Assert.Equal("phone.omt", booth?.Omt);
        Assert.Equal(0, booth?.OmtIndex);

        // C3DRock loads objectslevel5a.omt shape 10 (rock03) — the class behind 99 placements.
        var rock = GamClassTable.Default.Find("3ROK");
        Assert.Equal("objectslevel5a.omt", rock?.Omt);
        Assert.Equal(10, rock?.OmtIndex);

        // trash02 in objects.omt.
        var trashCan = GamClassTable.Default.Find("3TRS");
        Assert.Equal("objects.omt", trashCan?.Omt);
        Assert.Equal(4, trashCan?.OmtIndex);
    }

    [Fact]
    public void LevelSkiesMatchTheLoaders()
    {
        var table = GamClassTable.Default;

        // Three-way loaders switch on the SCENE counter; the table carries the day default.
        Assert.Equal("bluesky3.omt", table.SkyFor("level1"));
        Assert.Equal("bluesky3.omt", table.SkyFor("level2b"));
        Assert.Equal("nightsky.omt", table.SkyFor("level3"));
        Assert.Equal("skylevel5.omt", table.SkyFor("level5"));
        Assert.Equal("space.omt", table.SkyFor("level7"));

        // Three-way in code, but its content is gated to scene 460-480: only the night arm runs.
        Assert.Equal("nightsky.omt", table.SkyFor("level4c"));

        // Interiors and the VR rooms load none.
        Assert.Null(table.SkyFor("level1a"));
        Assert.Null(table.SkyFor("vr01"));
    }

    /// <summary>
    ///     The two games get their own tables. Reading the sequel's levels with the first game's table
    ///     is what made almost every one of its objects report as unregistered: of the 87 classes it
    ///     places, only 53 share a code with the original.
    /// </summary>
    [CorpusFact]
    public void TheSequelIsDetectedFromItsOwnInstall()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        var table = GamClassTable.ForFile(negatron!.File("gam/Level1.gam")!);
        Assert.Equal(GamGame.JimmyNegatron, table.Game);
        Assert.NotSame(GamClassTable.Default, table);

        // The first game's table must not answer for the sequel's codes, nor the other way round.
        Assert.Equal("C3DGreenThingie", table.Find("3GRT")?.Class);
        Assert.Null(GamClassTable.Default.Find("3GRT"));

        // Jimmy is a Granny character in the sequel and an .ASE one in the original.
        Assert.Equal("jimmybase.grn", table.Find("3JIM")?.Grn);
        Assert.Null(GamClassTable.Default.Find("3JIM")?.Grn);

        // The staged first game still resolves to its own table, so detection is not a coin toss.
        Assert.Equal(
            GamGame.JimmyNeutron,
            GamClassTable.ForFile(Path.Combine(paths.GamDir ?? ".", "Level1.gam")).Game);
    }

    /// <summary>
    ///     Every class the sequel actually places is in its table. This is the gate that would have
    ///     caught the original problem, which was not a parse failure — the entity files read fine —
    ///     but a table that knew nothing about what it had read.
    /// </summary>
    [CorpusFact]
    public void EverySequelClassThePlacementDataUsesIsRegistered()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        var entityFiles = negatron!.Files("*.gam");
        Assert.Equal(30, entityFiles.Count);

        var table = GamClassTable.ForFile(entityFiles[0]);
        var placed = new SortedSet<string>(StringComparer.Ordinal);
        var objects = 0;

        foreach (var file in entityFiles)
        {
            var level = GamFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
            objects += level.Objects.Count;
            foreach (var entity in level.Objects)
            {
                placed.Add(entity.ClassCode);
            }
        }

        Assert.Equal(5317, objects);
        Assert.Equal(87, placed.Count);
        Assert.DoesNotContain(placed, code => table.Find(code) is null);
    }

    /// <summary>
    ///     The editor-only set is what the level loader hides, and it is per game. Pinning both sets
    ///     keeps a regenerated table from quietly dropping the flag: without it every trigger, patrol
    ///     point and checkpoint marker floods back into the world layer.
    /// </summary>
    [CorpusFact]
    public void TheEditorOnlyClassesAreTheOnesTheLoaderHides()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        static string[] EditorOnly(GamClassTable table)
        {
            return [.. table.Entries.Where(e => e.EditorOnly).Select(e => e.Code).Order(StringComparer.Ordinal)];
        }

        Assert.Equal(
            ["3AIT", "3ARR", "3CAM", "3CHK", "3MCA", "3MUS", "3PAT", "3PIC", "3SOU", "3TRI", "LOAD", "STRT"],
            EditorOnly(GamClassTable.Default));

        // The sequel adds six: fades, fog triggers, text triggers, sprite objects, transport
        // effects and vortices are all markers there.
        Assert.Equal(
            [
                "3AIT", "3ARR", "3CAM", "3CHK", "3FAD", "3FOG", "3MCA", "3MUS", "3PAT", "3PIC",
                "3SOU", "3SRO", "3TEX", "3TRI", "3TSP", "3VOR", "LOAD", "STRT"
            ],
            EditorOnly(GamClassTable.ForFile(negatron!.File("gam/Level1.gam")!)));

        // Pickups raise the same byte but re-show themselves, so they are drawn in both games and
        // their gate property is what decides it.
        Assert.Equal("InitallyActive", GamClassTable.Default.Find("3PIC")?.SpriteGate);
    }

    /// <summary>
    ///     The sequel's loaders are per level rather than per container, so a container and its entity
    ///     file need not share a name. Without the mapping <c>Bonus01.omt</c> assembles empty.
    /// </summary>
    [CorpusFact]
    public void TheSequelPairsContainersWithTheEntityFilesThatFillThem()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        var table = GamClassTable.ForFile(negatron!.File("gam/Level1.gam")!);

        Assert.Equal(["promotion"], table.EntityStemsFor("Bonus01.omt"));
        Assert.Equal("Bonus01.omt", table.ContainerForEntity("Promotion.gam"));

        // One container, three entity files: CLevel05Game serves Level5, Level5d and Level5e.
        Assert.Equal(["level5", "level5d", "level5e"], table.EntityStemsFor("level5"));

        // The first game never needs this — its containers and entity files share their names.
        Assert.Empty(GamClassTable.Default.EntityStemsFor("level1.omt"));
        Assert.Null(GamClassTable.Default.ContainerForEntity("Level1.gam"));
    }
}