using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>
///     Gates for the class table recovered from <c>Neutron.exe</c> — which mesh belongs to which
///     character, and which skin it wears.
/// </summary>
public sealed class AseClassTableTests(TestPaths paths)
{
    [Fact]
    public void TableShipsWithTheAssemblyAndCoversTheCorpus()
    {
        var table = AseClassTable.Default;

        Assert.Equal(254, table.Entries.Count);
        Assert.Equal(254, table.Entries.Select(e => e.Ase).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        // 175 meshes are claimed by an engine class; the rest are authoring files nothing loads.
        Assert.Equal(175, table.Entries.Count(e => e.Class.Length > 0));
        Assert.Equal(60, table.ByClass.Count);
    }

    /// <summary>
    ///     The binding that makes Carl render: his material asks for a bitmap that never shipped, and
    ///     only the class table knows the skin is <c>carl.png</c>.
    /// </summary>
    [Fact]
    public void CarlIsBoundToTheTextureThatShippedRatherThanTheOneHisMaterialNames()
    {
        var table = AseClassTable.Default;

        Assert.Equal("C3DCarl", table.ClassFor("carlstop.ASE"));
        Assert.Equal("carl.png", table.TextureFor("carlstop.ASE"));

        // Every pose of a character wears the same skin, including the ones with no material.
        foreach (var pose in new[] { "carlwalk.ASE", "carltalk.ASE", "carlcheer.ASE", "carlinhale.ASE" })
        {
            Assert.Equal("carl.png", table.TextureFor(pose));
        }
    }

    /// <summary>
    ///     A class can register several skins into numbered slots, and slot 0 is what the engine draws
    ///     by default. Taking any other slot dresses Jimmy in <c>jimyshock.png</c> — the electrocution
    ///     gag's X-ray skeleton — for every frame of every animation.
    /// </summary>
    [Fact]
    public void MeshesWearTheirClassesDefaultSkinNotAGagVariant()
    {
        var table = AseClassTable.Default;

        Assert.Equal("jimycarl.png", table.TextureFor("jimstop.ase"));
        Assert.Equal("jimycarl.png", table.TextureFor("jimrun.ASE"));
        Assert.Equal("comander.png", table.TextureFor("commanderstop.ASE"));

        // The bird class registers three skins beside their meshes; each keeps its own. bats.png
        // is bound through a jump into a shared tail (VA 0x44181d), not the usual inline call.
        Assert.Equal("bats.png", table.TextureFor("batstop.ASE"));
        Assert.Equal("sparrow.png", table.TextureFor("sparrow.ASE"));
        Assert.Equal("vulture.png", table.TextureFor("vulture02.ASE"));
    }

    [CorpusFact]
    public void EveryTableRowNamesAFileAndATextureThatExist()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var meshes = paths.AseFiles
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var textures = Directory.GetFiles(Path.Combine(paths.InstalledDir!, "png"), "*.png")
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in AseClassTable.Default.Entries)
        {
            Assert.Contains(entry.Ase, meshes);
            if (entry.Texture.Length > 0)
            {
                Assert.Contains(entry.Texture, textures);
            }
        }
    }

    [CorpusTheory]
    [InlineData("carltalk.ASE")]
    [InlineData("carlinhale.ASE")]
    public async Task OriginalCarlActorPreviewKeepsTheSelectedModelWhenASiblingIsMalformed(string name)
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");
        var model = Path.Combine(paths.AseDir!, name);
        Assert.SkipUnless(File.Exists(model), $"{name} not present.");
        var token = TestContext.Current.CancellationToken;
        await using var source = new FolderAssetSource(Path.GetDirectoryName(paths.AseDir!)!);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var selected = Assert.Single(catalog.Catalog, entry => string.Equals(entry.OriginalPath, "ase/" + name,
            StringComparison.OrdinalIgnoreCase));
        var request = new ArchiveModelPreviewRequest(catalog, selected.Reference);
        var prepared = await AweOperations.PrepareArchiveModelPreviewAsync(request, token);

        Assert.NotNull(prepared.SharedScene);
        Assert.NotEmpty(prepared.SharedScene.Meshes);
        Assert.Contains(prepared.SharedScene.Diagnostics, diagnostic => diagnostic.Code == "awt.ase.invalid-preview-donor" &&
            diagnostic.Message.Resolve(Slfx77.Multitool.Core.Localization.SharedStrings.Create(System.Globalization.CultureInfo.InvariantCulture))
                .Contains("carlstop.ASE", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Opening the disc root must behave like opening the installed directory inside it. The root
    ///     also holds the installer payload, and a texture search that wanders into it resolves names
    ///     against whatever it finds first.
    /// </summary>
    [CorpusFact]
    public void TextureLookupAnchorsOnTheInstalledDirectoryWhicheverAncestorIsOpened()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var carl = Path.Combine(paths.AseDir!, "carlstop.ASE");
        Assert.SkipUnless(File.Exists(carl), "carlstop.ASE not present.");

        var fromInstalled = Convert(paths.InstalledDir!, carl);
        var fromDiscRoot = Convert(paths.BuildDir!, carl);

        Assert.NotNull(fromInstalled);
        Assert.NotNull(fromDiscRoot);
        Assert.Equal("carl", fromInstalled!.Name);

        // Byte-identical, not merely both-present: the old behaviour found *a* texture from the
        // root, just the wrong one.
        Assert.Equal(fromInstalled.PngBytes, fromDiscRoot!.PngBytes);
        return;

        static ModelTexture? Convert(string root, string mesh)
        {
            var scene = AseParser.ParseFile(mesh);
            var document = AseSceneBuilder.Build(scene, new GameTextureLibrary(root));
            return document.Textures.Count > 0 ? document.Textures[0] : null;
        }
    }
}