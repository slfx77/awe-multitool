// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Exercises selected source texture identities and paths under generic and retained LCP helper semantics.</summary>
public sealed class Gr2MaterialTextureSelectionTests
{
    /// <summary>The generic reader keeps a direct root texture while type-2 selection starts with authored map occurrences.</summary>
    [Fact]
    public void RootTextureAndMappedTextureRemainDifferentDeclaredPolicies()
    {
        var fixture = new Gr2MaterialTextureFixture([0, 1], [[("Diffuse Color", 1)], []]);
        var generic = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, TestContext.Current.CancellationToken);
        var lcp = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(Gr2MaterialTextureSelection.GenericPolicy, generic.PolicyId);
        Assert.Equal(fixture.TextureAddress(0), generic.Texture!.Address);
        Assert.Empty(generic.MapOccurrences);
        Assert.Equal(Gr2MaterialTextureFixture.MaterialAddress(0), generic.TextureMaterialAddress);
        Assert.Equal(Gr2MaterialTextureSelection.LcpType2Policy, lcp.PolicyId);
        Assert.Equal(fixture.TextureAddress(1), lcp.Texture!.Address);
        Assert.Equal([0], lcp.MapOccurrences);
        Assert.Equal(Gr2MaterialTextureFixture.MaterialAddress(1), lcp.TextureMaterialAddress);
        Assert.Equal(new Gr2Address(0, 0), lcp.TextureMaterialTypeAddress);
        Assert.Equal(0, lcp.CycleCount);
    }

    /// <summary>Type-2 lookup recognizes all three exact aliases with ASCII case folding, without trimming or type-5 aliases.</summary>
    [Theory]
    [InlineData("color", true, true)]
    [InlineData("COLOR", true, true)]
    [InlineData("dIfFuSe CoLoR", true, true)]
    [InlineData("BaseColor", true, false)]
    [InlineData("bAsEcOlOr", true, false)]
    [InlineData("Opacity", false, false)]
    [InlineData("Transparency", false, false)]
    [InlineData(" color", false, false)]
    [InlineData("color ", false, false)]
    [InlineData("cólor", false, false)]
    [InlineData(null, false, false)]
    public void TopLevelAliasesRetainTheirExactSourcePolicy(string? usage, bool lcpSelects, bool genericSelects)
    {
        var fixture = new Gr2MaterialTextureFixture([null, 0], [[(usage, 1)], []]);
        var lcp = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, TestContext.Current.CancellationToken);
        var generic = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(lcpSelects, lcp.Texture is not null);
        Assert.Equal(genericSelects, generic.Texture is not null);
        if (lcpSelects) Assert.Equal(fixture.TextureAddress(0), lcp.Texture!.Address);
    }

    /// <summary>Nested LCP usages do not filter descendants; generic compatibility continues to filter every map edge.</summary>
    [Fact]
    public void NestedOpacityTexturePrecedesLaterDiffuseTextureOnlyForLcp()
    {
        var fixture = new Gr2MaterialTextureFixture([null, null, 0, 1],
            [[("color", 1)], [("Opacity", 2), ("color", 3)], [], []]);
        var lcp = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, TestContext.Current.CancellationToken);
        var generic = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), lcp.Texture!.Address);
        Assert.Equal([0, 0], lcp.MapOccurrences);
        Assert.Equal(fixture.TextureAddress(1), generic.Texture!.Address);
        Assert.Equal([0, 1], generic.MapOccurrences);
    }

    /// <summary>Depth-first source order wins over a shallower texture in a later root map.</summary>
    [Fact]
    public void FirstTexturedDescendantUsesDepthFirstOccurrenceOrder()
    {
        var fixture = new Gr2MaterialTextureFixture([null, null, 0, 1],
            [[("color", 1), ("color", 3)], [("color", 2)], [], []]);
        foreach (var lcp in new[] { false, true })
        {
            var selection = Gr2MaterialTextureSelection.Select(fixture.Root, lcp, 65_536, TestContext.Current.CancellationToken);
            Assert.Equal(fixture.TextureAddress(0), selection.Texture!.Address);
            Assert.Equal([0, 0], selection.MapOccurrences);
        }
    }

    /// <summary>Repeated references retain the qualifying parent occurrence and never use a shared texture label as identity.</summary>
    [Fact]
    public void RepeatedChildRetainsSelectedTopLevelOccurrence()
    {
        var fixture = new Gr2MaterialTextureFixture([null, 0, 1],
            [[("Opacity", 1), ("BaseColor", 1), ("color", 2)], [], []]);
        var lcp = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, TestContext.Current.CancellationToken);
        var generic = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), lcp.Texture!.Address);
        Assert.Equal([1], lcp.MapOccurrences);
        Assert.Equal(fixture.TextureAddress(1), generic.Texture!.Address);
        Assert.Equal([2], generic.MapOccurrences);
        Assert.Equal(lcp.Texture["Name"].ReadString(), generic.Texture["Name"].ReadString());
        Assert.Throws<NotSupportedException>(() => ((IList<int>)lcp.MapOccurrences)[0] = 99);
    }

    /// <summary>Generic suppression is disclosed and permits later art; an unqualified engine cycle refuses instead of inventing an outcome.</summary>
    [Fact]
    public void CycleSuppressionIsExplicitAndEngineSelectionRefuses()
    {
        var fixture = new Gr2MaterialTextureFixture([null, 0], [[("color", 0), ("color", 1)], []]);
        var generic = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), generic.Texture!.Address);
        Assert.Equal([1], generic.MapOccurrences);
        Assert.Equal(1, generic.CycleCount);
        Assert.Throws<NotSupportedException>(() => Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root,
            TestContext.Current.CancellationToken));
    }

    /// <summary>The original helper traverses an unmatched parent before checking Usage, so malformed descendants cannot disappear.</summary>
    [Fact]
    public void UnmatchedTopLevelUsageDoesNotHideMalformedDescendant()
    {
        var fixture = new Gr2MaterialTextureFixture([null, null, 0], [[("Opacity", 1), ("color", 2)], [], []]);
        fixture.CorruptTexturePointer(1);
        var generic = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), generic.Texture!.Address);
        Assert.Throws<InvalidDataException>(() => Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root,
            TestContext.Current.CancellationToken));
    }

    /// <summary>A descendant may find the root's direct texture without creating a recursive cycle, although type-2 does not inspect it initially.</summary>
    [Fact]
    public void RootTextureCanBeReachedThroughAnOrdinaryDescendant()
    {
        var fixture = new Gr2MaterialTextureFixture([0, null], [[("color", 1)], [("other", 0)]]);
        var selection = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), selection.Texture!.Address);
        Assert.Equal([0, 0], selection.MapOccurrences);
        Assert.Equal(Gr2MaterialTextureFixture.MaterialAddress(0), selection.TextureMaterialAddress);
    }

    /// <summary>A direct root texture is absent for type-2 when no qualifying top-level map exists.</summary>
    [Fact]
    public void NoMapProducesExplicitAbsentType2Selection()
    {
        var fixture = new Gr2MaterialTextureFixture([0], [[]]);
        var selection = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(Gr2MaterialTextureSelection.LcpType2Policy, selection.PolicyId);
        Assert.Null(selection.Texture);
        Assert.Null(selection.TextureMaterialAddress);
        Assert.Null(selection.TextureMaterialTypeAddress);
        Assert.Empty(selection.MapOccurrences);
    }

    /// <summary>A root, one map and one child consume exactly three charged entries; refusal never publishes partial art.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceOccurrenceBudgetHasAnExactBoundary(bool lcp)
    {
        var fixture = new Gr2MaterialTextureFixture([null, 0], [[("color", 1)], []]);
        var selected = Gr2MaterialTextureSelection.Select(fixture.Root, lcp, 3, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), selected.Texture!.Address);
        Assert.Throws<NotSupportedException>(() => Gr2MaterialTextureSelection.Select(fixture.Root, lcp, 2,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Untextured candidates never read their parent Usage; exactly bounded usage remains an ordinary nonmatch.</summary>
    [Fact]
    public void UsageAdmissionRetainsTheHelpersDescendantFirstOrdering()
    {
        var empty = new Gr2MaterialTextureFixture([null, null],
            [[(new string('x', Gr2MaterialTextureSelection.MaximumUsageBytes + 1), 1)], []]);
        Assert.Null(Gr2MaterialTextureSelection.SelectLcpType2(empty.Root, TestContext.Current.CancellationToken).Texture);
        var boundary = new Gr2MaterialTextureFixture([null, 0],
            [[(new string('x', Gr2MaterialTextureSelection.MaximumUsageBytes), 1)], []]);
        Assert.Null(Gr2MaterialTextureSelection.SelectLcpType2(boundary.Root, TestContext.Current.CancellationToken).Texture);
    }

    /// <summary>Long valid chains preserve their full selected occurrence path without using CLR recursion.</summary>
    [Fact]
    public void DeepMaterialChainUsesBoundedIterativeTraversal()
    {
        const int count = 2048;
        var textures = new int?[count];
        textures[^1] = 0;
        var maps = Enumerable.Range(0, count).Select(index => index == count - 1
            ? Array.Empty<(string? Usage, int? Child)>() : [(Usage: (string?)"color", Child: (int?)(index + 1))]).ToArray();
        var fixture = new Gr2MaterialTextureFixture(textures, maps);
        var selection = Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), selection.Texture!.Address);
        Assert.Equal(count - 1, selection.MapOccurrences.Count);
        Assert.All(selection.MapOccurrences, static occurrence => Assert.Equal(0, occurrence));
    }

    /// <summary>Oversized map text refuses before allocating its decoded string, and cancellation precedes malformed input access.</summary>
    [Fact]
    public void UsageStorageAndCancellationRemainExplicitFailures()
    {
        var fixture = new Gr2MaterialTextureFixture([null, 0],
            [[(new string('a', Gr2MaterialTextureSelection.MaximumUsageBytes + 1), 1)], []]);
        Assert.Throws<NotSupportedException>(() => Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root,
            TestContext.Current.CancellationToken));
        fixture.CorruptTexturePointer(0);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, canceled.Token));
        Assert.Throws<OperationCanceledException>(() => Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root, canceled.Token));
    }

    /// <summary>Successful descendant caching preserves the original reader's cross-root outcome on a cyclic graph.</summary>
    [Fact]
    public void GenericSuccessfulDescendantsRetainCrossRootSelectionOrder()
    {
        var fixture = new Gr2MaterialTextureFixture([null, null, 0, 1],
            [[("color", 1), ("color", 2)], [("color", 0), ("color", 3)], [], []]);
        var secondRoot = fixture.Root.Tree.CreateObject(Gr2MaterialTextureFixture.MaterialAddress(1), fixture.Root.Type);
        var cache = new Gr2MaterialTextureCache();
        var first = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, cache, TestContext.Current.CancellationToken);
        var second = Gr2MaterialTextureSelection.SelectGenericDiffuse(secondRoot, cache, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(1), first.Texture!.Address);
        Assert.Equal(first.Texture.Address, second.Texture!.Address);
        Assert.Equal([0, 1], first.MapOccurrences);
        Assert.Equal([1], second.MapOccurrences);
        Assert.Equal(Gr2MaterialTextureFixture.MaterialAddress(3), second.TextureMaterialAddress);
        Assert.Equal(1, first.CycleCount);
        Assert.Equal(3, cache.Count);
        Assert.False(cache.ContainsKey(Gr2MaterialTextureFixture.MaterialAddress(2)));
        var uncached = Gr2MaterialTextureSelection.SelectGenericDiffuse(secondRoot, TestContext.Current.CancellationToken);
        Assert.Equal(fixture.TextureAddress(0), uncached.Texture!.Address);
    }

    /// <summary>Absent outcomes remain uncached, successful identities are source-local, and qualified selection ignores generic successes.</summary>
    [Fact]
    public void GenericCacheRetainsOnlyPositiveSameSourceResults()
    {
        var empty = new Gr2MaterialTextureFixture([null], [[]]);
        var cache = new Gr2MaterialTextureCache();
        Assert.Null(Gr2MaterialTextureSelection.SelectGenericDiffuse(empty.Root, cache, TestContext.Current.CancellationToken).Texture);
        Assert.Equal(0, cache.Count);
        var fixture = new Gr2MaterialTextureFixture([0, 1], [[("color", 1)], []]);
        var generic = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, cache, TestContext.Current.CancellationToken);
        Assert.Same(generic.Texture, cache[fixture.Root.Address].Texture);
        Assert.Equal(fixture.TextureAddress(1), Gr2MaterialTextureSelection.SelectLcpType2(fixture.Root,
            TestContext.Current.CancellationToken).Texture!.Address);
        Assert.Throws<ArgumentException>(() => Gr2MaterialTextureSelection.SelectGenericDiffuse(empty.Root, cache,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Cached ancestor paths share storage, so a deep chain fits while distinct cumulative path arrays have an explicit limit.</summary>
    [Fact]
    public void CachedPathsUseSharedSlicesAndBoundCumulativeStorage()
    {
        const int chain = 32_768;
        var textures = new int?[chain + 2];
        textures[chain - 1] = 0;
        var maps = Enumerable.Range(0, textures.Length).Select(index => index switch
        {
            chain - 1 => Array.Empty<(string? Usage, int? Child)>(),
            chain => [(Usage: (string?)"color", Child: (int?)0)],
            chain + 1 => [(Usage: (string?)"color", Child: (int?)chain)],
            _ => [(Usage: (string?)"color", Child: (int?)(index + 1))]
        }).ToArray();
        var fixture = new Gr2MaterialTextureFixture(textures, maps);
        var cache = new Gr2MaterialTextureCache();
        var first = Gr2MaterialTextureSelection.SelectGenericDiffuse(fixture.Root, cache, TestContext.Current.CancellationToken);
        Assert.Equal(chain, cache.Count);
        Assert.Equal(chain - 1, first.MapOccurrences.Count);
        Assert.Equal(chain - 2, cache[Gr2MaterialTextureFixture.MaterialAddress(1)].MapOccurrences.Count);
        Assert.Empty(cache[Gr2MaterialTextureFixture.MaterialAddress(chain - 1)].MapOccurrences);
        Assert.Equal(chain - 1, cache.StoredPathEntries);
        var next = fixture.Root.Tree.CreateObject(Gr2MaterialTextureFixture.MaterialAddress(chain), fixture.Root.Type);
        Assert.Equal(chain, Gr2MaterialTextureSelection.SelectGenericDiffuse(next, cache,
            TestContext.Current.CancellationToken).MapOccurrences.Count);
        Assert.Equal(2 * chain - 1, cache.StoredPathEntries);
        var over = fixture.Root.Tree.CreateObject(Gr2MaterialTextureFixture.MaterialAddress(chain + 1), fixture.Root.Type);
        Assert.Throws<NotSupportedException>(() => Gr2MaterialTextureSelection.SelectGenericDiffuse(over, cache,
            TestContext.Current.CancellationToken));
        Assert.Equal(chain + 1, cache.Count);
        Assert.False(cache.ContainsKey(over.Address));
        Assert.Equal(2 * chain - 1, cache.StoredPathEntries);
    }
}
