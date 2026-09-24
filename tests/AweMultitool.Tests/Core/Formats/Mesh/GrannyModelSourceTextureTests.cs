// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the retained-source texture adapter against AWE's established loose-image precedence and exclusions.</summary>
public sealed class GrannyModelSourceTextureTests
{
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
        var textures = new GrannyModelSourceTextures(new ModelReadContext(model, input, cache), false,
            TestContext.Current.CancellationToken);
        Assert.NotNull(textures.Resolve("C:\\artist\\art.bmp"));
        Assert.Equal(includeDirectPng ? "png/art.png" : "art.png", Assert.Single(source.Opened).Path);
        Assert.Equal(Assert.Single(source.Opened), Assert.Single(textures.NativeStates).SourceLocation!.AssetReference);
        Assert.NotNull(textures.Resolve("art.bmp"));
        Assert.Single(source.Opened);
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
