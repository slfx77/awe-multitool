using AweMultitool.Core.Formats.Level;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>
///     Acceptance gates for the scripting cross-reference index. The counts are exact so a resolution
///     change — a case-sensitivity regression, a vocabulary edit — moves a number rather than passing.
/// </summary>
public sealed class GamScriptCatalogTests(TestPaths paths)
{
    private const int ExpectedLevels = 35;

    // 2,430 resolve in their own level, 70 elsewhere (34 of those through the LevelName
    // preference). Of the 79 no level's data holds, 39 name the code-spawned Goddard, 5 look like
    // patrol keywords (SCAN/WAIT/turn), and 35 are genuinely stale — typos, renames and cut
    // content. The 122 NextTrigger 'default' values are chain-end placeholders the sentinel rule
    // excludes, not links.
    private const int ExpectedLinks = 2579;
    private const int ExpectedResolved = 2500;
    private const int ExpectedCrossLevel = 70;
    private const int ExpectedCodeSpawned = 39;
    private const int ExpectedKeywords = 5;
    private const int ExpectedDangling = 35;

    /// <summary>Everything that references Jimmy in his home level: triggers, cameras, AI.</summary>
    private const int ExpectedJimIncoming = 57;

    [CorpusFact]
    public void TheCorpusWiringResolvesToTheKnownCounts()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var catalog = GamScriptCatalog.Load(paths.GamDir!);

        Assert.Equal(ExpectedLevels, catalog.Levels.Count);
        Assert.Empty(catalog.Failures);
        Assert.Equal(ExpectedLinks, catalog.Links.Count);
        Assert.Equal(ExpectedResolved, catalog.Links.Count(link => link.IsResolved));
        Assert.Equal(ExpectedCrossLevel, catalog.Links.Count(link => link.IsCrossLevel));
        Assert.Equal(ExpectedCodeSpawned, catalog.Links.Count(link => link.Kind == GamScriptTargetKind.CodeSpawned));
        Assert.Equal(ExpectedKeywords, catalog.Links.Count(link => link.Kind == GamScriptTargetKind.Keyword));
        Assert.Equal(ExpectedDangling, catalog.Links.Count(link => link.Kind == GamScriptTargetKind.Dangling));

        // A resolved link's target really carries the tag it was found by, however it was cased —
        // and resolution and classification agree with each other.
        Assert.All(catalog.Links.Where(link => link.IsResolved), link =>
        {
            Assert.Equal(link.TargetTag, link.Target!.Tag, true);
            Assert.Equal(GamScriptTargetKind.Entity, link.Kind);
        });
    }

    /// <summary>
    ///     No <c>.gam</c> row places Goddard — the engine spawns him in code — so the 39 references to
    ///     him are live wiring, and the catalogue must say so rather than reporting them dangling.
    /// </summary>
    [CorpusFact]
    public void GoddardReferencesAreCodeSpawnedNotDangling()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var catalog = GamScriptCatalog.Load(paths.GamDir!);
        var goddard = catalog.Links
            .Where(link => link.TargetTag.Equals("c3dgoddard", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Equal(ExpectedCodeSpawned, goddard.Count);
        Assert.All(goddard, link =>
        {
            Assert.Equal(GamScriptTargetKind.CodeSpawned, link.Kind);
            Assert.Equal("C3DGoddard", link.CodeSpawnedClass);
            Assert.False(link.IsResolved);
        });
    }

    [CorpusFact]
    public void JimmyIsTheHubOfHisHomeLevel()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var catalog = GamScriptCatalog.Load(paths.GamDir!);
        var level1 = catalog.FindLevel("Level1");

        Assert.NotNull(level1);
        Assert.Equal("JIM1", level1!.Level.Objects[0].Tag);

        var incoming = catalog.IncomingTo(level1, 0);
        Assert.Equal(ExpectedJimIncoming, incoming.Count);
        Assert.All(incoming, link => Assert.Same(level1.Level.Objects[0], link.Target));
    }

    /// <summary>
    ///     A door's <c>StartPoint</c> resolves in the level its own <c>LevelName</c> names, not in
    ///     whichever level happens to hold the tag first by file name. Both tags here exist in more
    ///     than one level, so a catalogue that ignores the hint picks the wrong one.
    /// </summary>
    [CorpusFact]
    public void TheDoorIdiomPrefersTheLevelTheDoorNames()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var catalog = GamScriptCatalog.Load(paths.GamDir!);

        var level3 = catalog.FindLevel("Level3");
        Assert.NotNull(level3);
        var yoke = catalog.OutgoingFrom(level3!, 71).Single(link => link.Property == "StartPoint");
        Assert.Equal("yoke4", yoke.TargetTag);
        Assert.Equal("level1e", yoke.TargetLevel?.Stem, true);

        var level1E = catalog.FindLevel("level1e");
        Assert.NotNull(level1E);
        var octa = catalog.OutgoingFrom(level1E!, 43).Single(link => link.Property == "StartPoint");
        Assert.Equal("octa", octa.TargetTag);
        Assert.Equal("Level3D", octa.TargetLevel?.Stem, true);
    }

    /// <summary>
    ///     The sequel's wiring, under the same rules. Its vocabulary is twelve names larger — the
    ///     catalogue carries the union — and without them a fifth of its scripting is invisible: the
    ///     twelve carry 426 of these links, <c>SendGoddardTo</c> and <c>DestObj</c> foremost.
    /// </summary>
    [CorpusFact]
    public void TheSequelWiringResolvesToItsOwnKnownCounts()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        var catalog = GamScriptCatalog.Load(negatron!.Dir("gam")!);

        Assert.Equal(30, catalog.Levels.Count);
        Assert.Empty(catalog.Failures);
        Assert.Equal(4618, catalog.Links.Count);
        Assert.Equal(4368, catalog.Links.Count(link => link.IsResolved));

        // The sequel keeps its levels far more self-contained than the first game did: 17 links
        // cross a level boundary against the original's 70.
        Assert.Equal(17, catalog.Links.Count(link => link.IsCrossLevel));

        // Goddard is code-spawned in both games, and the sequel leans on him twice as hard.
        Assert.Equal(84, catalog.Links.Count(link => link.Kind == GamScriptTargetKind.CodeSpawned));

        // 127 patrol keywords, 120 of them a lower-case 'wait'.
        Assert.Equal(127, catalog.Links.Count(link => link.Kind == GamScriptTargetKind.Keyword));
        Assert.Equal(39, catalog.Links.Count(link => link.Kind == GamScriptTargetKind.Dangling));
    }

    /// <summary>
    ///     The first game's counts do not move when the sequel's vocabulary is added. The two name sets
    ///     barely overlap, which is what lets one catalogue serve both.
    /// </summary>
    [CorpusFact]
    public void TheSequelVocabularyDoesNotDisturbTheFirstGame()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        foreach (var added in (ReadOnlySpan<string>)
                 [
                     "DestObj", "StartObj", "SendGoddardTo", "AttachTo", "ResetTrigger", "LinkedTag"
                 ])
        {
            Assert.True(GamScriptCatalog.IsReferenceProperty(added), added);
        }

        var catalog = GamScriptCatalog.Load(paths.GamDir!);
        Assert.Equal(ExpectedLinks, catalog.Links.Count);
        Assert.Equal(ExpectedKeywords, catalog.Links.Count(link => link.Kind == GamScriptTargetKind.Keyword));
    }

    /// <summary>
    ///     <c>none</c> and <c>NULL</c> are designer defaults, not references; a catalogue that lists
    ///     them buries every real link under hundreds of placeholders.
    /// </summary>
    [CorpusFact]
    public void SentinelValuesAreNotLinks()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var catalog = GamScriptCatalog.Load(paths.GamDir!);
        Assert.All(catalog.Links, link => Assert.False(GamScriptCatalog.IsSentinel(link.TargetTag)));
    }
}