using JimmyPCTool.Core.Formats.Level;
using JimmyPCTool.Core.Formats.Mesh.Conversion;
using JimmyPCTool.Tests.Helpers;
using Xunit;

namespace JimmyPCTool.Tests.Core.Formats.Level;

/// <summary>
/// Gates for assembling a level from its container plus its entity file.
/// </summary>
public sealed class LevelAssemblyTests(TestPaths paths)
{
    [CorpusFact]
    public void Level1PlacesItsSpritesAndSharesOneQuadPerSprite()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var result = LevelAssembler.Build(Path.Combine(paths.OmtDir!, "level1.omt"));

        Assert.Empty(result.Warnings);
        Assert.NotNull(result.EntityFilePath);
        Assert.Equal(322, result.EntityCount);
        Assert.Equal(82, result.SpriteCount);

        var billboards = result.Document.Nodes.Where(node => node.Billboard is not null).ToList();
        Assert.Equal(result.SpriteCount, billboards.Count);

        // Every placement of a sprite shares one quad, so the level's 47 trees cost one mesh.
        var spriteMeshes = billboards.Select(node => node.MeshIndex).Distinct().Count();
        Assert.Equal(17, spriteMeshes);

        // The canopies are what the geometry alone is missing: the containers ship bare trunks.
        var trees = billboards.Count(node => node.Name.Contains("3TRE", StringComparison.Ordinal));
        Assert.Equal(47, trees);
    }

    [CorpusFact]
    public void SpritesAreCentredOnTheEntityPosition()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var level = GamFile.Parse(File.ReadAllBytes(Path.Combine(paths.GamDir!, "Level1.gam")), "Level1.gam");
        var tree = level.Objects.First(entity => entity.ClassCode == "3TRE");
        var size = tree.GetWord("SpriteSize")!.Value;

        var result = LevelAssembler.Build(Path.Combine(paths.OmtDir!, "level1.omt"));
        var node = result.Document.Nodes.First(n => n.Billboard is not null);

        // Scale carries SpriteSize, translation carries the entity position with Z negated for glTF.
        Assert.Equal(size, node.Transform.M22, 3);
        Assert.Equal(tree.Position.X, node.Transform.M41, 3);
        Assert.Equal(tree.Position.Y, node.Transform.M42, 3);
        Assert.Equal(-tree.Position.Z, node.Transform.M43, 3);
    }

    [CorpusFact]
    public void EditorIconsAreASeparateLayerFromWorldSprites()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var path = Path.Combine(paths.OmtDir!, "level1.omt");
        var spritesOnly = LevelAssembler.Build(path);
        var withIcons = LevelAssembler.Build(path, new LevelAssemblyOptions { IncludeEditorIcons = true });
        var neither = LevelAssembler.Build(
            path, new LevelAssemblyOptions { IncludeSprites = false });

        Assert.Equal(0, neither.SpriteCount);
        Assert.True(withIcons.SpriteCount > spritesOnly.SpriteCount);
        Assert.Equal(322, withIcons.EntityCount);
    }

    [CorpusFact]
    public void Level1PlacesItsEntityMeshesAndSky()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var result = LevelAssembler.Build(Path.Combine(paths.OmtDir!, "level1.omt"));

        // 38 of the 322 entities have 3D bodies: explicit OmtDatabase/ASEFile properties plus the
        // classes whose art is compiled into Neutron.exe — the phone booths, doors, characters.
        Assert.Equal(38, result.MeshCount);
        Assert.Equal("bluesky3.omt", result.SkyContainer);

        // The booth the game placed twice; its mesh comes from phone.omt via C3DPhoneBooth.
        var booths = result.Document.Nodes.Count(node =>
            node.Name.Contains("[3PHO]", StringComparison.Ordinal));
        Assert.Equal(2, booths);

        // Jimmy stands at his start point wearing the default skin, not the electrocution gag.
        var jimmy = result.Document.Nodes.FirstOrDefault(node =>
            node.Name.Contains("[3JIM]", StringComparison.Ordinal));
        Assert.NotNull(jimmy);
        Assert.Contains(result.Document.Textures, texture => texture.Name == "jimycarl");

        // The sky rides under one flagged parent and stays out of the entity count.
        var sky = result.Document.Nodes.Single(static node => node.Sky);
        Assert.NotEmpty(sky.ChildNodeIndices);
    }

    [CorpusFact]
    public void EveryLevelWithAnEntityFileAssemblesCleanly()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var assembled = 0;
        var sprites = 0;
        var warnings = new List<string>();

        foreach (var file in paths.OmtFiles)
        {
            var result = LevelAssembler.Build(file, new LevelAssemblyOptions { IncludeEditorIcons = true });
            if (result.EntityFilePath is null)
            {
                continue;
            }

            warnings.AddRange(result.Warnings);
            sprites += result.SpriteCount;
            assembled++;

            // A level that assembles must still export: the billboards go through the same
            // instancing path as the geometry.
            var (glb, triangles) = GltfModelExporter.BuildGlbBytes(result.Document);
            Assert.NotNull(glb);
            Assert.True(triangles > 0);
        }

        // The only complaint across the whole game is one editor marker asking icons.omt for a
        // chunk it does not hold; see GamCorpusTests for the detail. World sprites all resolve.
        Assert.Equal(
            ["Sprite database 'icons.omt' has no canvas with chunk id 45."],
            warnings);
        // 33 of the 35 entity files pair with a container. Level3B and Level3E do not: both hold
        // four objects and no geometry ships under those names, which is where the four sprites
        // missing from the corpus-wide 2,646 go.
        Assert.Equal(33, assembled);
        Assert.Equal(2642, sprites);
    }
}
