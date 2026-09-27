// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the retained-source texture adapter against AWE's established loose-image precedence and exclusions.</summary>
public sealed class GrannyModelSourceTextureTests
{
    private static readonly string[] DistinctTexturePaths = ["coat.png", "png/face.png"];
    private static readonly string[] FallbackTexturePaths = ["png/art.png", "art.png"];
    private static readonly string[] FallbackAndOtherTexturePaths = ["png/art.png", "art.png", "png/other.png"];

    private static readonly byte[] Pixel = [31, 71, 193, 255];
    private static readonly string[] CompetingPaths = ["models/art.png", "png/nested/art.png", "art.png", "png/art.png"];
    private static readonly string[] DirectoryPaths = ["a/child/art.png", "png/nested/art.png", "z/child/art.png",
        "models/art.png", "z/art.png", "a/art.png", "art.png", "png/art.png"];
    private static readonly string[] ExpectedOrder = ["png/art.png", "art.png", "a/art.png", "models/art.png",
        "z/art.png", "z/child/art.png", "png/nested/art.png", "a/child/art.png"];

    /// <summary>Direct png precedes root; root still precedes model-directory and nested-png art, independent of catalog order.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompetingArtUsesEstablishedPrecedence(bool includeDirectPng)
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var png = ImageWriter.WritePngToMemory(1, 1, Pixel);
        foreach (var path in CompetingPaths)
            if (includeDirectPng || path != "png/art.png") source.Add(path, png);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);
        Assert.NotNull(textures.Resolve("C:\\artist\\art.bmp"));
        Assert.Equal(includeDirectPng ? "png/art.png" : "art.png", Assert.Single(source.Opened).Path);
        Assert.Equal(Assert.Single(source.Opened), Assert.Single(textures.NativeStates).SourceLocation!.AssetReference);
        Assert.NotNull(textures.Resolve("art.bmp"));
        Assert.Single(source.Opened);
    }

    /// <summary>Each requested name keeps its own precedence; absent names and cached case variants do not open unrelated art.</summary>
    [Fact]
    public async Task DistinctNamesPreservePrecedenceAndMissingResults()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var png = ImageWriter.WritePngToMemory(1, 1, Pixel);
        source.Add("models/face.png", png);
        source.Add("models/coat.png", png);
        source.Add("coat.png", png);
        source.Add("face.png", png);
        source.Add("png/face.png", png);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        Assert.Null(textures.Resolve("missing.bmp"));
        Assert.Empty(source.Opened);
        var enumerationCount = source.EnumeratedPrefixes.Count;
        var coat = textures.Resolve("C:\\artist\\coat.bmp");
        var face = textures.Resolve("face.bmp");
        Assert.NotNull(coat);
        Assert.NotNull(face);
        Assert.Same(coat, textures.Resolve("COAT.bmp"));
        Assert.Same(face, textures.Resolve("FACE.bmp"));
        Assert.Null(textures.Resolve("MISSING.bmp"));

        Assert.Equal(DistinctTexturePaths, source.Opened.Select(reference => reference.Path));
        Assert.Equal(source.Opened, textures.NativeStates.Select(state => state.SourceLocation!.AssetReference!));
        Assert.Equal(enumerationCount, source.EnumeratedPrefixes.Count);
    }

    /// <summary>An unreadable preferred candidate falls through within its name without consuming another texture's payload.</summary>
    [Fact]
    public async Task UnreadablePreferredArtFallsBackInOrder()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var png = ImageWriter.WritePngToMemory(1, 1, Pixel);
        source.Add("models/art.png", png);
        source.Add("png/art.png", [1, 2, 3]);
        source.Add("art.png", png);
        source.Add("png/other.png", png);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        Assert.NotNull(textures.Resolve("art.bmp"));
        Assert.Equal(FallbackTexturePaths, source.Opened.Select(reference => reference.Path));
        Assert.NotNull(textures.Resolve("other.bmp"));
        Assert.Equal(FallbackAndOtherTexturePaths, source.Opened.Select(reference => reference.Path));
        Assert.Contains(textures.Diagnostics, diagnostic => diagnostic.Code == "awt.granny.companion-unreadable");
    }

    /// <summary>Duplicate occurrences fail only when their texture is requested and never choose an arbitrary occurrence.</summary>
    [Fact]
    public async Task AmbiguousOccurrencesDoNotPoisonUnrelatedNames()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var png = ImageWriter.WritePngToMemory(1, 1, Pixel);
        source.Add("png/conflict.png", png, "first");
        source.Add("png/other.png", png);
        source.Add("png/conflict.png", png, "second");
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        Assert.NotNull(textures.Resolve("other.bmp"));
        Assert.Throws<InvalidDataException>(() => textures.Resolve("conflict.bmp"));
        Assert.Equal("png/other.png", Assert.Single(source.Opened).Path);
    }

    /// <summary>The match limit remains local to the requested stem even when another indexed name exceeds it.</summary>
    [Fact]
    public async Task MatchBudgetIsCheckedOnlyForRequestedName()
    {
        await using var source = new GrannyModelSourceTestSource();
        var model = new ModelSourceItem(source, source.Add("models/body.grn", []));
        var png = ImageWriter.WritePngToMemory(1, 1, Pixel);
        source.Add("other.png", png);
        for (var index = 0; index < 257; index++) source.Add($"art{index}/crowded.png", []);
        using var input = new MemoryStream();
        await using var cache = new AseModelReadCache();
        using var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);

        Assert.NotNull(textures.Resolve("other.bmp"));
        Assert.Null(textures.Resolve("missing.bmp"));
        Assert.Throws<NotSupportedException>(() => textures.Resolve("crowded.bmp"));
        Assert.Equal("other.png", Assert.Single(source.Opened).Path);
    }

    /// <summary>Virtual directories follow sorted siblings and the same reverse-stack descendant order as LooseImageIndex.</summary>
    [Fact]
    public async Task DescendantOrderingMatchesExistingPhysicalWalk()
    {
        await using var source = new GrannyModelSourceTestSource();
        var items = DirectoryPaths.Select(path => new ModelSourceItem(source, source.Add(path, []))).ToArray();
        Assert.Equal(ExpectedOrder, GrannyLooseImageOrder.Order(items, TestContext.Current.CancellationToken)
            .Select(item => item.Reference.Path));
    }

    /// <summary>Installer/build folders are omitted at every depth, without rejecting similarly named files or directories.</summary>
    [Theory]
    [InlineData("BIN/art.png", false)]
    [InlineData("textures/directx/art.png", false)]
    [InlineData("obj/nested/art.png", false)]
    [InlineData("_setup/art.png", false)]
    [InlineData("redist/art.png", false)]
    [InlineData("autorun/art.png", false)]
    [InlineData("binary/art.png", true)]
    [InlineData("textures/bin.png", true)]
    public void DirectoryExclusionsMatchLegacyPolicy(string path, bool expected) => Assert.Equal(expected, GrannyLooseImageOrder.Includes(path));
}
