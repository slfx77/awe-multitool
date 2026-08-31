using System.Numerics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Helpers;
using SharpGLTF.Schema2;
using SharpGLTF.Scenes;
using Xunit;

namespace AweMultitool.Tests.Core.Formats.Granny;

public sealed class Gr2ModelCorpusTests(TestPaths paths)
{
    [CorpusFact]
    public void MayaColorMapUsageResolvesAsBaseColor()
    {
        var build = paths.Build(AweGame.NightyNightmare);
        Assert.SkipUnless(build is not null, "Nighty Nightmare is not staged.");
        var path = build.File("models/barricade/barricade_model.gr2");
        Assert.SkipUnless(path is not null, "The barricade fixture is not staged.");
        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(
            File.ReadAllBytes(path), Path.GetFileName(path)));
        var callbacks = 0;
        var document = Gr2ModelBuilder.Build(
            tree,
            "barricade_model",
            decodeProprietaryTexture: (_, textureName) =>
            {
                callbacks++;
                return new ModelTexture
                {
                    Name = textureName,
                    Width = 1,
                    Height = 1,
                    PngBytes = ImageWriter.WritePngToMemory(
                        1, 1, new byte[] { 255, 255, 255, 255 }),
                };
            });

        Assert.NotNull(document);
        Assert.Equal(1, callbacks);
        Assert.Single(document.Textures);
        Assert.Equal(0, Assert.Single(document.Materials).TextureIndex);
    }

    [CorpusFact]
    public void TrashcanRigidBindingCancelsAtBindAndExportsManagedDxt3()
    {
        var document = Build(
            AweGame.LightsCameraPants,
            "scenes/L00_Minigames/Javver/models/trashcan_model.GR2");

        var mesh = Assert.Single(document.Meshes);
        var primitive = Assert.Single(mesh.Primitives);
        Assert.Equal(240, primitive.Vertices.Length);
        Assert.Equal(324, primitive.TriangleCount);
        Assert.Null(primitive.VertexSkin);
        var texture = Assert.Single(document.Textures);
        Assert.Equal(256, texture.Width);
        Assert.Equal(256, texture.Height);
        Assert.True(texture.PngBytes.AsSpan().StartsWith(
            new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }));

        var meshNodeIndex = document.Nodes.FindIndex(node => node.MeshIndex == 0);
        Assert.True(meshNodeIndex >= 0);
        var parentIndex = document.Nodes.FindIndex(node =>
            node.ChildNodeIndices.Contains(meshNodeIndex));
        Assert.True(parentIndex >= 0);
        AssertIdentity(document.Nodes[meshNodeIndex].Transform *
            document.Nodes[parentIndex].Transform);

        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(glb);
        Assert.Equal(324, triangles);
        using var stream = new MemoryStream(glb, writable: false);
        Assert.NotEmpty(ModelRoot.ReadGLB(stream).LogicalScenes);
    }

    [CorpusFact]
    public void BubbleMachineUsesItsThreeLocalMaterialsAndSkipsHelpers()
    {
        var document = Build(
            AweGame.LightsCameraPants,
            "Models/bubblemach/bubblemac_model.GR2");

        var mesh = Assert.Single(document.Meshes);
        Assert.Equal("Box08", mesh.Name);
        Assert.Equal(3, mesh.Primitives.Count);
        Assert.Equal([12, 12, 196],
            mesh.Primitives.Select(primitive => primitive.TriangleCount));
        Assert.Equal([0, 1, 2],
            mesh.Primitives.Select(primitive => primitive.MaterialIndex));
        Assert.Equal(3, document.Materials.Count);
        Assert.Equal(3, document.Textures.Count);
        Assert.Equal(220, document.TriangleCount);
    }

    [CorpusFact]
    public void RepresentativeSkinnedModelsBuildAndExport()
    {
        var bonefish = Build(
            AweGame.NightyNightmare,
            "models/Bonefish/Bonefish_model.GR2");
        Assert.Equal(3, bonefish.Meshes.Count);
        Assert.Equal(1_258, VertexCount(bonefish));
        Assert.Equal(890, bonefish.TriangleCount);
        Assert.Equal(13, Assert.Single(bonefish.Skins).JointNodeIndices.Length);
        AssertBounds(
            bonefish,
            new Vector3(-29.777096f, -65.841736f, -21.873075f),
            new Vector3(17.080614f, 54.361652f, 21.306963f));
        AssertValidGlb(bonefish, 890);

        var spongeBob = Build(
            AweGame.BattleForBikiniBottom,
            "Models/People/sb/SB_Model.GR2");
        var spongeMesh = Assert.Single(spongeBob.Meshes);
        Assert.Equal(1_024, Assert.Single(spongeMesh.Primitives).Vertices.Length);
        Assert.Equal(1_264, spongeBob.TriangleCount);
        Assert.Equal(59, Assert.Single(spongeBob.Skins).JointNodeIndices.Length);
        AssertValidGlb(spongeBob, 1_264);

        var jellyfish = Build(
            AweGame.LightsCameraPants,
            "Models/jellyfish/jellyfish_model.GR2");
        var jellyMesh = Assert.Single(jellyfish.Meshes);
        Assert.Equal(245, Assert.Single(jellyMesh.Primitives).Vertices.Length);
        Assert.Equal(434, jellyfish.TriangleCount);
        Assert.Single(jellyfish.Textures);
        AssertValidGlb(jellyfish, 434);
    }

    [CorpusFact]
    public void EveryCanonicalModelBuildsWithoutSemanticFallbacks()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        var files = 0;
        var documents = 0;
        var meshes = 0;
        var primitives = 0;
        long vertices = 0;
        long triangles = 0;
        var expectedMalformed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BattleForBikiniBottom|Models/People/Triviabot/Triviabot_Model.GR2|" +
                "Mesh 'Bot' contains a non-finite vertex at row 17|uv=<NaN, -2.1059141E+37>",
            "Movie|Items/Chapter5/flashlight2b_model.GR2|" +
                "Mesh 'Flashlight' contains a non-finite vertex at row 158|uv=<NaN, NaN>",
            "Movie|Items/Chapter5/flashlighta_model.GR2|" +
                "Mesh 'Flashlight' contains a non-finite vertex at row 158|uv=<NaN, NaN>",
            "Movie|Items/Chapter5/flashlightb_model.GR2|" +
                "Mesh 'Flashlight' contains a non-finite vertex at row 158|uv=<NaN, NaN>",
            "LightsCameraPants|Models/dutchman/dutchman_model.GR2|" +
                "transform 'Transform' is non-finite",
            "LightsCameraPants|Models/dutchman_show/dutchman_model.GR2|" +
                "transform 'Transform' is non-finite",
            "LightsCameraPants|Models/dutchman/clothing/costume3_model.GR2|" +
                "transform 'Transform' is non-finite",
        };
        var malformed = 0;
        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                files++;
                var tree = Gr2TypeTree.Parse(Gr2Container.Parse(
                    File.ReadAllBytes(path), Path.GetFileName(path)));
                ModelDocument? document;
                try
                {
                    document = Gr2ModelBuilder.Build(
                        tree, Path.GetFileNameWithoutExtension(path));
                }
                catch (Exception exception)
                {
                    var relative = Path.GetRelativePath(build.InstalledDir, path)
                        .Replace('\\', '/');
                    var prefix = $"{build.Game}|{relative}|";
                    var expected = expectedMalformed.FirstOrDefault(candidate =>
                    {
                        var parts = candidate.Split('|');
                        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                            exception.Message.Contains(parts[2], StringComparison.Ordinal) &&
                            (parts.Length == 3 || exception.Message.Contains(
                                parts[3], StringComparison.Ordinal));
                    });
                    if (exception is InvalidDataException && expected is not null)
                    {
                        expectedMalformed.Remove(expected);
                        malformed++;
                        continue;
                    }

                    throw new InvalidDataException($"Failed to build {path}.", exception);
                }
                if (document is null)
                {
                    continue;
                }

                documents++;
                meshes += document.Meshes.Count;
                primitives += document.Meshes.Sum(mesh => mesh.Primitives.Count);
                vertices += VertexCount(document);
                triangles += document.TriangleCount;
            }
        }

        Assert.Empty(expectedMalformed);
        Assert.Equal(3_143, files);
        Assert.Equal(7, malformed);
        Assert.Equal(958, documents);
        Assert.Equal(1_661, meshes);
        Assert.Equal(1_902, primitives);
        Assert.Equal(715_493, vertices);
        Assert.Equal(695_051, triangles);
    }

    private ModelDocument Build(AweGame game, string relativePath)
    {
        var build = paths.Build(game);
        Assert.SkipUnless(build is not null, $"{game} is not staged.");
        var path = build.File(relativePath);
        Assert.SkipUnless(path is not null, $"{relativePath} is not staged.");
        var tree = Gr2TypeTree.Parse(Gr2Container.Parse(
            File.ReadAllBytes(path), Path.GetFileName(path)));
        return Gr2ModelBuilder.Build(tree, Path.GetFileNameWithoutExtension(path))!;
    }

    private static int VertexCount(ModelDocument document) =>
        document.Meshes.Sum(mesh =>
            mesh.Primitives.Count == 0 ? 0 : mesh.Primitives[0].Vertices.Length);

    private static void AssertValidGlb(ModelDocument document, int expectedTriangles)
    {
        AssertValidArmatures(document);
        var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
        Assert.NotNull(glb);
        Assert.Equal(expectedTriangles, triangles);
        using var stream = new MemoryStream(glb, writable: false);
        var parsed = ModelRoot.ReadGLB(stream);
        Assert.True(parsed.LogicalSkins.Count >= document.Skins.Count);
        Assert.All(parsed.LogicalSkins, skin => Assert.True(skin.JointsCount > 0));
        Assert.NotEmpty(parsed.LogicalScenes);
    }

    private static void AssertValidArmatures(ModelDocument document)
    {
        var builders = new NodeBuilder?[document.Nodes.Count];
        var visited = new HashSet<int>();
        foreach (var root in document.Scenes.SelectMany(scene => scene.RootNodeIndices))
        {
            Build(root, parent: null);
        }

        foreach (var skin in document.Skins)
        {
            var joints = skin.JointNodeIndices.Select(index => builders[index]!).ToArray();
            Assert.True(NodeBuilder.IsValidArmature(joints));
        }

        void Build(int index, NodeBuilder? parent)
        {
            if (!visited.Add(index))
            {
                return;
            }

            var node = document.Nodes[index];
            var builder = parent is null
                ? new NodeBuilder(node.Name)
                : parent.CreateNode(node.Name);
            builders[index] = builder;
            foreach (var child in node.ChildNodeIndices)
            {
                Build(child, builder);
            }
        }
    }

    private static void AssertBounds(ModelDocument document, Vector3 low, Vector3 high)
    {
        var positions = document.Meshes
            .Where(mesh => mesh.Primitives.Count > 0)
            .SelectMany(mesh => mesh.Primitives[0].Vertices)
            .Select(vertex => vertex.Position)
            .ToArray();
        var actualLow = new Vector3(
            positions.Min(value => value.X),
            positions.Min(value => value.Y),
            positions.Min(value => value.Z));
        var actualHigh = new Vector3(
            positions.Max(value => value.X),
            positions.Max(value => value.Y),
            positions.Max(value => value.Z));
        Assert.True(Vector3.Distance(low, actualLow) < 2e-3f &&
            Vector3.Distance(high, actualHigh) < 2e-3f,
            $"Expected [{low}..{high}], actual [{actualLow}..{actualHigh}].");
    }

    private static void AssertIdentity(Matrix4x4 matrix)
    {
        const float tolerance = 2e-3f;
        ReadOnlySpan<float> actual =
        [
            matrix.M11, matrix.M12, matrix.M13, matrix.M14,
            matrix.M21, matrix.M22, matrix.M23, matrix.M24,
            matrix.M31, matrix.M32, matrix.M33, matrix.M34,
            matrix.M41, matrix.M42, matrix.M43, matrix.M44,
        ];
        ReadOnlySpan<float> expected =
        [
            1, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1,
        ];
        for (var index = 0; index < actual.Length; index++)
        {
            Assert.InRange(MathF.Abs(actual[index] - expected[index]), 0, tolerance);
        }
    }
}
