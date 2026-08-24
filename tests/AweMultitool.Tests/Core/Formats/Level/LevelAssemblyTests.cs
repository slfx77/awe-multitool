using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Level;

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

        // 82 declared sprites plus the level's 23 blue and 5 red Neutron atoms, minus the nine
        // pickups C3DPickupItem hides at spawn: eight "?" placeholder quest items (the hidden
        // canvas, sprites.omt 106) and egg2b, whose InitallyActive of 0 waits for its script.
        Assert.Equal(101, result.SpriteCount);

        // A pickup atom contributes one billboard node per frame of its eight-frame spin.
        var billboards = result.Document.Nodes.Where(node => node.Billboard is not null).ToList();
        var flipbookNodes = billboards.Count(node => node.Flipbook is not null);
        Assert.Equal(28 * 8, flipbookNodes);
        Assert.Equal(result.SpriteCount - 28 + flipbookNodes, billboards.Count);

        // Every placement of a sprite shares one quad, so the level's 47 trees cost one mesh; the
        // atoms add eight frame quads per tint. Hiding the placeholder pickups retires exactly one
        // quad — the "?" itself; egg2b shared its art with a sprite that is still placed.
        var spriteMeshes = billboards.Select(node => node.MeshIndex).Distinct().Count();
        Assert.Equal(16 + 16, spriteMeshes);

        // The canopies are what the geometry alone is missing: the containers ship bare trunks.
        var trees = billboards.Count(node => node.Name.Contains("3TRE", StringComparison.Ordinal));
        Assert.Equal(47, trees);
    }

    /// <summary>
    /// The story-progress filter reproduces the game's entity gate: the check decompiled at
    /// <c>0x40e340</c>, driven by the <c>scene</c> task's single rising counter.
    /// </summary>
    [CorpusFact]
    public void StoryProgressFiltersTheLevelPopulation()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var level1 = Path.Combine(paths.OmtDir!, "level1.omt");

        // The gates are the values at which the population changes; 108 is the moment picking up
        // a scooter part moves the scene task from 100 to 108, and level1 stages art for it.
        var gates = LevelAssembler.StoryGates(level1);
        Assert.NotEmpty(gates);
        Assert.Contains(0, gates);
        Assert.Contains(108, gates);

        static int Placed(string path, int? progress)
        {
            var result = LevelAssembler.Build(path, new LevelAssemblyOptions
            {
                StoryProgress = progress,
            });
            return result.SpriteCount + result.MeshCount;
        }

        var everything = Placed(level1, null);
        var atStart = Placed(level1, 0);
        var midStory = Placed(level1, 108);

        // No filter places every gated variant at once, so any specific moment shows less.
        Assert.True(atStart < everything, $"start {atStart} vs everything {everything}");
        Assert.True(midStory < everything, $"mid {midStory} vs everything {everything}");

        // The story moves things: the two moments must not present the same population.
        Assert.NotEqual(atStart, midStory);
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

        // 32 of the 322 entities show a 3D body: explicit OmtDatabase/ASEFile properties plus the
        // classes whose art is compiled into Neutron.exe — the phone booths, doors, characters.
        // Six more carry bodies the game never shows standing in the level. Five declare
        // InitiallyVisible 0 without a story gate to bring them back — the two launch-pad rockets,
        // the shrink ray and the two hydrant water effects, all waiting on a trigger. The sixth is
        // Jimmy's own rocket, whose row configures the hidden one his constructor already made.
        Assert.Equal(32, result.MeshCount);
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
