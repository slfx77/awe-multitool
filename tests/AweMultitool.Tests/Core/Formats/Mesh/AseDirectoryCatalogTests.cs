// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises recursive ASE discovery without merging character identity or donors across sibling directories.</summary>
public sealed class AseDirectoryCatalogTests
{
    /// <summary>Same-named characters remain distinct and borrow only their own sibling's surface despite mixed extension casing.</summary>
    [Fact]
    public async Task RepeatedCharactersKeepExactLocalPathsAndDistinctDonorUvs()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new ModelExportTestDirectory();
        var firstBase = await WriteAsync(fixture.Root, "first/zorbbase.ASE", LineOrientedAse(true), token);
        var firstAnimation = await WriteAsync(fixture.Root, "first/zorbwalk.aSe", LineOrientedAse(false), token);
        var secondBase = await WriteAsync(fixture.Root, "nested/second/zorbbase.ASE",
            LineOrientedAse(true).Replace("*MESH_TVERT 0 0.1 0.2 0", "*MESH_TVERT 0 0.7 0.8 0", StringComparison.Ordinal), token);
        var secondAnimation = await WriteAsync(fixture.Root, "nested/second/zorbwalk.aSe", LineOrientedAse(false), token);

        var catalog = AseDirectoryCatalog.Read(fixture.Root, token);

        Assert.Equal(2, catalog.Characters.Count);
        var first = Assert.Single(catalog.Characters, character => character.BasePath == firstBase);
        var second = Assert.Single(catalog.Characters, character => character.BasePath == secondBase);
        Assert.Equal(first.Name, second.Name);
        Assert.Equal(firstAnimation, Assert.Single(first.AnimationPaths));
        Assert.Equal(secondAnimation, Assert.Single(second.AnimationPaths));
        var firstIndex = Assert.IsType<AseCompanionIndex>(catalog.FindCompanions(firstAnimation));
        var secondIndex = Assert.IsType<AseCompanionIndex>(catalog.FindCompanions(secondAnimation));
        Assert.Same(firstIndex, catalog.FindCompanions(firstBase));
        Assert.Same(secondIndex, catalog.FindCompanions(secondBase));
        Assert.NotSame(firstIndex, secondIndex);
        var firstDonor = firstIndex.FindDonor(AseParser.ParseFile(firstAnimation), firstAnimation);
        var secondDonor = secondIndex.FindDonor(AseParser.ParseFile(secondAnimation), secondAnimation);
        Assert.NotNull(firstDonor);
        Assert.NotNull(secondDonor);
        Assert.Equal(.1f, Assert.Single(Assert.Single(firstDonor.Objects).Frames).TexCoords[0].X);
        Assert.Equal(.7f, Assert.Single(Assert.Single(secondDonor.Objects).Frames).TexCoords[0].X);
        Assert.Null(catalog.FindCompanions(Path.Combine(fixture.Root, "unlisted", "zorbwalk.ASE")));
    }

    /// <summary>A malformed topology-bearing ASE remains selectable for a later reader failure while unrelated extensions are excluded.</summary>
    [Fact]
    public async Task MalformedModelRemainsListedAndUnrelatedSuffixesAreExcluded()
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new ModelExportTestDirectory();
        var valid = LineOrientedAse(true);
        var malformed = valid.Replace("*MESH_NUMVERTEX 4", "*MESH_NUMVERTEX 5", StringComparison.Ordinal);
        var path = await WriteAsync(fixture.Root, "nested/broken.AsE", malformed, token);
        await WriteAsync(fixture.Root, "nested/unrelated.txt", valid, token);
        await WriteAsync(fixture.Root, "nested/backup.ase.bak", valid, token);

        var catalog = AseDirectoryCatalog.Read(fixture.Root, token);

        var character = Assert.Single(catalog.Characters);
        Assert.Equal(path, character.BasePath);
        Assert.Empty(character.AnimationPaths);
        Assert.NotNull(catalog.FindCompanions(path));
    }

    /// <summary>Pre-cancellation wins over missing-root enumeration and creates no fixture directory.</summary>
    [Fact]
    public async Task PreCanceledMissingRootStopsBeforeDirectoryIo()
    {
        using var fixture = new ModelExportTestDirectory();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        Assert.ThrowsAny<OperationCanceledException>(() => AseDirectoryCatalog.Read(fixture.Root, cancellation.Token));

        Assert.False(Directory.Exists(fixture.Root));
    }

    /// <summary>Retains fixture geometry while placing ignored count values and face records on separate legacy parser lines.</summary>
    private static string LineOrientedAse(bool textured) => AseSourceAppearanceFixture.Ase(textured)
        .Replace("*MATERIAL_COUNT 1 ", "*MATERIAL_COUNT 1\n", StringComparison.Ordinal)
        .Replace("*MESH_MTLID 0 }", "*MESH_MTLID 0\n}", StringComparison.Ordinal);

    /// <summary>Writes one generated ASE fixture beneath its dedicated temporary owner.</summary>
    private static async Task<string> WriteAsync(string root, string relativePath, string text, CancellationToken token)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, token);
        return path;
    }
}
