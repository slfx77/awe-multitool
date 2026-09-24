using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>
///     Gates for assembling a level from its container plus its entity file.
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
    ///     The story-progress filter reproduces the game's entity gate: the check decompiled at
    ///     <c>0x40e340</c>, driven by the <c>scene</c> task's single rising counter.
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
                StoryProgress = progress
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

        // Nothing to complain about. The one dangling reference in the game — C3DLEAVES asking
        // icons.omt for chunk 45 — is no longer looked up at all: C3DLeaves installs its own canvas
        // and never reads the row, so the row's value is a stale editor marker and the assembler
        // now skips it the way the engine does. GamCorpusTests still pins the raw reference.
        Assert.Empty(warnings);

        // 33 of the 35 entity files pair with a container. Level3B and Level3E do not: both hold
        // four objects and no geometry ships under those names, which is where the four sprites
        // missing from the corpus-wide 2,646 go. The 26 C3DLeaves rows account for the rest of the
        // gap against the old total: they place nothing now, in either layer.
        Assert.Equal(33, assembled);
        Assert.Equal(2616, sprites);
    }

    /// <summary>
    ///     Arrows are world art in both games, despite raising the editor-only byte like any marker.
    /// </summary>
    /// <remarks>
    ///     They mark the doors the player can enter, and they bob. <c>C3DArrow</c> overrides a slot of
    ///     its own vtable with a routine that reads its <c>RequiredTask</c> counter and shows itself
    ///     when <c>ExactLevel</c> matches or <c>RequiredLevel</c> is reached — <c>0x40f620</c> in the
    ///     first game, <c>0x420710</c> in the sequel. Reading the byte as a verdict rather than as a
    ///     starting state hid all 47 of the first game's arrows, which is the mistake this pins.
    /// </remarks>
    [CorpusFact]
    public void ArrowsAreWorldArtEvenThoughTheyAreEditorFlagged()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");

        var arrow = GamClassTable.Default.Find("3ARR");
        Assert.True(arrow?.EditorOnly, "the class does raise the byte");
        Assert.Equal("storyGate", arrow?.SelfShows);

        // The first game's checkpoints are drawn too, by a different mechanism: each hides itself
        // when passed and un-hides the next, so one flag stands lit at a time.
        Assert.Equal("activation", GamClassTable.Default.Find("3CHK")?.SelfShows);

        // Level1's eight arrows are placed as world sprites, not as editor icons.
        var world = LevelAssembler.Build(Path.Combine(paths.OmtDir!, "level1.omt"));
        var arrows = world.Document.Nodes.Count(node =>
            node.Billboard is not null && node.Name.Contains("[3ARR]", StringComparison.Ordinal));

        Assert.Equal(8, arrows);
    }

    /// <summary>
    ///     The sequel assembles with its own class table: bodies for its Granny characters, canopies on
    ///     its trees, and its checkpoint markers in the editor layer rather than the world.
    /// </summary>
    /// <remarks>
    ///     The checkpoints are the case that broke the old rule. The first game kept its markers in
    ///     <c>icons.omt</c>, so filtering by container name reproduced what the player saw. The sequel
    ///     gives <c>C3DCheckPoint</c> a canvas in <c>sprites.omt</c> — the world database — and the
    ///     engine hides it by class instead (the byte its constructor raises at <c>0x426e8e</c>). A
    ///     name-based filter draws all 296 of them.
    /// </remarks>
    [CorpusFact]
    public void TheSequelAssemblesWithItsOwnRules()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        // Level3c has both: 18 checkpoint markers and 51 trees, out of the same container.
        var level = negatron!.File("omt/level3c.omt");
        Assert.NotNull(level);

        var world = LevelAssembler.Build(level!);
        var withIcons = LevelAssembler.Build(level!, new LevelAssemblyOptions { IncludeEditorIcons = true });

        Assert.Empty(world.Warnings);
        Assert.Equal(458, world.EntityCount);

        static int Count(LevelAssemblyResult result, string code)
        {
            return result.Document.Nodes.Count(node =>
                node.Billboard is not null && node.Name.Contains($"[{code}]", StringComparison.Ordinal));
        }

        // Checkpoints: none in the world, all 18 in the editor layer.
        Assert.Equal(0, Count(world, "3CHK"));
        Assert.Equal(18, Count(withIcons, "3CHK"));

        // Trees keep their canopies: C3DTree raises no editor byte, so its sprite is world art even
        // though it comes from the same container the checkpoint markers use.
        Assert.Equal(51, Count(world, "3TRE"));
        Assert.Equal(Count(withIcons, "3TRE"), Count(world, "3TRE"));

        // Bodies resolve, Granny ones included — the sequel's characters are all .grn.
        Assert.True(world.MeshCount > 0, "the sequel's classes must resolve bodies");
        Assert.Equal(5, world.Document.Skins.Count);
        Assert.Equal(6, withIcons.Document.Skins.Count);
        Assert.Equal(6, withIcons.Document.Nodes.Count(static node => node.SkinIndex is not null));
        Assert.Equal("skylevel5.omt", world.SkyContainer);

        var (glb, _) = GltfModelExporter.BuildGlbBytes(withIcons.Document);
        var root = ReadGlbJson(Assert.IsType<byte[]>(glb));
        Assert.Contains(root.GetProperty("nodes").EnumerateArray(), static node =>
            node.TryGetProperty("extras", out var extras) && extras.TryGetProperty("billboard", out _));
        Assert.Contains(root.GetProperty("nodes").EnumerateArray(), static node =>
            node.TryGetProperty("extras", out var extras) && extras.TryGetProperty("sky", out _));
    }

    /// <summary>
    ///     Every sequel container that has an entity file assembles and exports, with no unresolved art
    ///     beyond the assets its own install does not ship.
    /// </summary>
    [CorpusFact]
    public void EverySequelLevelAssemblesCleanly()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        var omtFiles = negatron!.Files("*.omt");
        var scenarios = omtFiles.SelectMany(LevelAssembler.Scenarios).ToList();

        Assert.Equal(26, scenarios.Count);
        Assert.Equal(26, scenarios.Select(static item => item.EntityFilePath)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(22, scenarios.Select(static item => item.ContainerPath)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count());

        static string[] EntityStems(IEnumerable<LevelScenario> values)
        {
            return [.. values.Select(static item => item.EntityStem).Order(StringComparer.OrdinalIgnoreCase)];
        }

        Assert.Equal(
            ["Level3", "Level3e"],
            EntityStems(scenarios.Where(static item =>
                item.ContainerStem.Equals("level3", StringComparison.OrdinalIgnoreCase))),
            StringComparer.OrdinalIgnoreCase);
        Assert.Equal(
            ["Level5", "Level5d", "Level5e"],
            EntityStems(scenarios.Where(static item =>
                item.ContainerStem.Equals("level5", StringComparison.OrdinalIgnoreCase))),
            StringComparer.OrdinalIgnoreCase);
        Assert.Equal(
            ["Level5c", "Level5f"],
            EntityStems(scenarios.Where(static item =>
                item.ContainerStem.Equals("level5c", StringComparison.OrdinalIgnoreCase))),
            StringComparer.OrdinalIgnoreCase);

        var promotion = Assert.Single(scenarios, static item =>
            item.EntityStem.Equals("Promotion", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Bonus01", promotion.ContainerStem, true);
        var unrelatedPromotion = negatron.File("omt/promotion.omt")!;
        Assert.Empty(LevelAssembler.Scenarios(unrelatedPromotion));
        Assert.Throws<ArgumentException>(() => LevelAssembler.Build(
            new LevelScenario(unrelatedPromotion, promotion.EntityFilePath)));

        var table = GamClassTable.ForFile(scenarios[0].EntityFilePath);
        var shippedContainers = omtFiles
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = negatron.Files("*.gam")
            .Where(file => table.ContainerForEntity(file) is { } container &&
                           !shippedContainers.Contains(container))
            .Select(static file => Path.GetFileNameWithoutExtension(file).ToLowerInvariant())
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["level2", "level3b", "level4c", "template"], missing);

        var level5 = negatron.File("omt/level5.omt")!;
        Assert.Throws<InvalidOperationException>(() => LevelAssembler.Build(level5));
        Assert.Throws<InvalidOperationException>(() => LevelAssembler.StoryGates(level5));
        var level5d = LevelAssembler.FindScenario(level5, "Level5d.gam");
        Assert.NotNull(level5d);
        Assert.EndsWith("Level5d.gam", level5d!.EntityFilePath, StringComparison.OrdinalIgnoreCase);

        var warnings = new List<string>();
        foreach (var scenario in scenarios)
        {
            var result = LevelAssembler.Build(
                scenario, new LevelAssemblyOptions { IncludeEditorIcons = true });
            Assert.Equal(scenario, result.Scenario);
            Assert.Equal(
                Path.GetFullPath(scenario.EntityFilePath),
                Path.GetFullPath(result.EntityFilePath!),
                true);
            warnings.AddRange(result.Warnings);

            var (glb, triangles) = GltfModelExporter.BuildGlbBytes(result.Document);
            Assert.NotNull(glb);
            Assert.True(triangles > 0);
        }

        // Three complaints, all of them the game's own. C3DUltraLord's eight meshes were never
        // shipped, and two rows name canvases that do not exist: a VR01 checkpoint asks for 310 and
        // a transport effect in Level1 asks for 400, while sprites.omt stops at 305. Both are
        // editor markers, so the player never met either mistake.
        Assert.Equal(
            [
                "Mesh 'ultrastop.ASE' was not found beside the level.",
                "Sprite database 'sprites.omt' has no canvas with chunk id 310.",
                "Sprite database 'sprites.omt' has no canvas with chunk id 400."
            ],
            warnings.Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>A placed Granny character retains a complete independent rig and its Y-up bind.</summary>
    [CorpusFact]
    public void TheSequelPreservesGrannySkinsAndUprightBindPose()
    {
        var negatron = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipWhen(negatron is null, "Jimmy vs. Negatron is not staged.");

        var scenario = Assert.Single(LevelAssembler.Scenarios(negatron!.File("omt/level1b.omt")!));
        var result = LevelAssembler.Build(scenario);
        var document = result.Document;

        var characters = document.Nodes
            .Select((node, index) => (Node: node, Index: index))
            .Where(item => item.Node.Name.Contains("[3JIM]", StringComparison.Ordinal) ||
                           item.Node.Name.Contains("[3AIJ]", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(2, characters.Count);

        var meshNodes = characters.Select(character =>
        {
            var descendants = Descendants(document, character.Index).ToHashSet();
            return Assert.Single(
                descendants.Select(index => (Node: document.Nodes[index], Index: index)),
                static item => item.Node.MeshIndex is not null && item.Node.SkinIndex is not null);
        }).ToList();

        Assert.Single(meshNodes.Select(static item => item.Node.MeshIndex).Distinct());
        Assert.Equal(2, meshNodes.Select(static item => item.Node.SkinIndex).Distinct().Count());

        var skins = meshNodes.Select(item => document.Skins[item.Node.SkinIndex!.Value]).ToList();
        Assert.Equal(skins[0].JointNodeIndices.Length, skins[1].JointNodeIndices.Length);
        Assert.Empty(skins[0].JointNodeIndices.Intersect(skins[1].JointNodeIndices));

        foreach (var meshNode in meshNodes)
        {
            var mesh = document.Meshes[meshNode.Node.MeshIndex!.Value];
            Assert.All(mesh.Primitives, primitive =>
            {
                Assert.NotNull(primitive.VertexSkin);
                Assert.Equal(primitive.Vertices.Length, primitive.VertexSkin!.Count);
            });
        }

        var world = WorldTransforms(document);
        foreach (var (character, meshNode) in characters.Zip(meshNodes))
        {
            Assert.True(Matrix4x4.Invert(world[character.Index], out var inversePlacement));
            var positions = BindPositions(document, meshNode.Index, world)
                .Select(position => Vector3.Transform(position, inversePlacement))
                .ToList();
            var minimum = new Vector3(
                positions.Min(static value => value.X),
                positions.Min(static value => value.Y),
                positions.Min(static value => value.Z));
            var maximum = new Vector3(
                positions.Max(static value => value.X),
                positions.Max(static value => value.Y),
                positions.Max(static value => value.Z));
            var extent = maximum - minimum;

            Assert.InRange(extent.X, 125f, 127f);
            Assert.InRange(extent.Y, 212f, 214f);
            Assert.InRange(extent.Z, 70f, 72f);
        }

        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(glb);
        Assert.True(triangles > 0);
        SkinnedGlbAssert.IsSkinned(
            glb, "level1b", document.Nodes.Count, document.Skins[0].JointNodeIndices.Length,
            false);

        var root = ReadGlbJson(glb);
        var exportedSkinnedNodes = root.GetProperty("nodes").EnumerateArray()
            .Where(static node => node.TryGetProperty("skin", out _) && node.TryGetProperty("mesh", out _))
            .ToList();
        Assert.Equal(2, exportedSkinnedNodes.Count);
        Assert.Single(exportedSkinnedNodes.Select(static node => node.GetProperty("mesh").GetInt32()).Distinct());
        Assert.Equal(2,
            exportedSkinnedNodes.Select(static node => node.GetProperty("skin").GetInt32()).Distinct().Count());
    }

    private static IEnumerable<int> Descendants(LegacyModelDocument document, int parent)
    {
        var pending = new Stack<int>(document.Nodes[parent].ChildNodeIndices);
        while (pending.TryPop(out var index))
        {
            yield return index;
            foreach (var child in document.Nodes[index].ChildNodeIndices)
            {
                pending.Push(child);
            }
        }
    }

    private static Matrix4x4[] WorldTransforms(LegacyModelDocument document)
    {
        var world = new Matrix4x4[document.Nodes.Count];
        var visited = new HashSet<int>();

        void Visit(int index, Matrix4x4 parent)
        {
            if (!visited.Add(index))
            {
                return;
            }

            world[index] = document.Nodes[index].Transform * parent;
            foreach (var child in document.Nodes[index].ChildNodeIndices)
            {
                Visit(child, world[index]);
            }
        }

        foreach (var root in document.Scenes.SelectMany(static scene => scene.RootNodeIndices))
        {
            Visit(root, Matrix4x4.Identity);
        }

        return world;
    }

    private static IEnumerable<Vector3> BindPositions(
        LegacyModelDocument document, int meshNodeIndex, Matrix4x4[] world)
    {
        var node = document.Nodes[meshNodeIndex];
        var skin = document.Skins[node.SkinIndex!.Value];
        foreach (var primitive in document.Meshes[node.MeshIndex!.Value].Primitives)
        {
            for (var vertexIndex = 0; vertexIndex < primitive.Vertices.Length; vertexIndex++)
            {
                var binding = primitive.VertexSkin![vertexIndex];
                var position = Vector3.Zero;
                for (var influence = 0; influence < 4; influence++)
                {
                    var weight = Component(binding.Weights, influence);
                    var joint = (int)Component(binding.Joints, influence);
                    if (weight <= 0 || (uint)joint >= (uint)skin.JointNodeIndices.Length)
                    {
                        continue;
                    }

                    var matrix = skin.InverseBindMatrices[joint] * world[skin.JointNodeIndices[joint]];
                    position += Vector3.Transform(primitive.Vertices[vertexIndex].Position, matrix) * weight;
                }

                yield return position;
            }
        }
    }

    private static float Component(Vector4 value, int index)
    {
        return index switch
        {
            0 => value.X,
            1 => value.Y,
            2 => value.Z,
            _ => value.W
        };
    }

    private static JsonElement ReadGlbJson(byte[] glb)
    {
        var chunkLength = BitConverter.ToInt32(glb, 12);
        using var json = JsonDocument.Parse(glb.AsMemory(20, chunkLength));
        return json.RootElement.Clone();
    }
}