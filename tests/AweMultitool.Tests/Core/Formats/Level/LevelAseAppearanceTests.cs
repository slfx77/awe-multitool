// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Checks direct Levels ASE recipes against the preserved legacy material policy and actual entity composition.</summary>
public sealed class LevelAseAppearanceTests
{
    /// <summary>Different PNG properties stay distinct while identical recipes share one immutable directly prepared template.</summary>
    [Fact]
    public void ComposedEntitiesSeparatePngRecipesAndReuseIdenticalAppearance()
    {
        using var fixture = new OmtThumbnailFixture();
        var world = Path.Combine(fixture.Root, "world");
        Directory.CreateDirectory(world);
        WritePng(fixture.Root, "red", new Rgba32(255, 0, 0, 128));
        WritePng(fixture.Root, "blue", new Rgba32(0, 0, 255, 64));
        var path = Path.Combine(world, "fixture.omt");
        var asePath = Path.Combine(world, "body.ase");
        File.WriteAllBytes(path, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        File.WriteAllBytes(Path.Combine(world, "fixture.gam"), EntityPopulation());
        File.WriteAllText(asePath, Triangle);
        var token = TestContext.Current.CancellationToken;
        var scenario = Assert.Single(LevelAssembler.Scenarios(path, token));
        var options = new LevelAssemblyOptions { IncludeSky = false };

        var result = LevelPreviewBuilder.PrepareComposed(path, scenario, null, options, cancellationToken: token);

        Assert.Null(result.Preparation.Document);
        var composition = Assert.IsType<Slfx77.Multitool.Core.Models.Composition.ModelCompositionResult>(result.Composition);
        Assert.Equal(4, result.MeshCount);
        Assert.Empty(result.Warnings);
        var placements = composition.Placements.Skip(1).ToArray();
        Assert.Equal(4, placements.Length);
        var red = placements[0].Placement.Model;
        var blue = placements[1].Placement.Model;
        Assert.Same(red, placements[2].Placement.Model);
        Assert.Same(red, placements[3].Placement.Model);
        Assert.NotSame(red, blue);
        Assert.Equal(placements[0].MeshOffset, placements[2].MeshOffset);
        Assert.Equal(placements[0].MeshOffset, placements[3].MeshOffset);
        Assert.NotEqual(placements[0].MeshOffset, placements[1].MeshOffset);
        Assert.Equal(new Uri(asePath).AbsoluteUri, red.SourceIdentity);
        Assert.Equal(red.SourceIdentity, blue.SourceIdentity);
        Assert.Contains("aweAseAppearanceProfile", red.ExtrasJson!, StringComparison.Ordinal);
        Assert.Contains(red.NativeStates, row => row.Kind == "awt.ase.appearance-frame");
        Assert.Equal("red", Assert.Single(red.Images).Name);
        Assert.Equal("blue", Assert.Single(blue.Images).Name);
        Assert.NotEqual(red.Images[0].CopyContent(), blue.Images[0].CopyContent());
        Assert.Equal(new Vector4(.2f, .4f, .6f, 1), Assert.Single(red.Materials).BaseColor);
        Assert.Equal(SceneAlphaMode.Opaque, red.Materials[0].AlphaMode);
        Assert.Equal(red.Materials[0].BaseColor, blue.Materials[0].BaseColor);
        Assert.Contains(new Vector2(2, 1), red.Meshes[0].Primitives[0].Vertices.Select(vertex => vertex.TexCoord));
        Assert.Equal(SceneTextureWrap.Repeat, Assert.Single(red.Samplers).WrapU);
        Assert.Equal(SceneTextureWrap.Repeat, Assert.Single(blue.Samplers).WrapV);
        Assert.Equal(red.Meshes[0].Primitives[0].Vertices, blue.Meshes[0].Primitives[0].Vertices);
        Assert.Equal(Triangle, File.ReadAllText(asePath));
        using (var exclusive = File.Open(asePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.True(exclusive.CanWrite);

        // Compatibility assembly still uses its historical first-file recipe and never enters direct preparation.
        var legacy = LevelPreviewBuilder.Prepare(path, scenario, null, options, token);
        Assert.Null(legacy.Preparation.SharedScene);
        var legacyDocument = Assert.IsType<LegacyModelDocument>(legacy.Preparation.Document);
        Assert.DoesNotContain(legacyDocument.Textures, texture => texture.Name == "blue");
    }

    /// <summary>Helper-only ASE inputs remain absent bodies and never publish empty entity placements.</summary>
    [Fact]
    public void MeshlessAseDoesNotPublishAnEmptySharedBody()
    {
        using var fixture = new OmtThumbnailFixture();
        var world = Path.Combine(fixture.Root, "world");
        Directory.CreateDirectory(world);
        Directory.CreateDirectory(Path.Combine(fixture.Root, "png"));
        var path = Path.Combine(world, "fixture.omt");
        File.WriteAllBytes(path, OmtNativePreviewAdmissionTests.Container(fixture.Payload));
        File.WriteAllBytes(Path.Combine(world, "fixture.gam"), EntityPopulation());
        File.WriteAllText(Path.Combine(world, "body.ase"),
            "*3DSMAX_ASCIIEXPORT 200\n*GEOMOBJECT { *NODE_NAME \"helper\" }");
        var scenario = Assert.Single(LevelAssembler.Scenarios(path, TestContext.Current.CancellationToken));

        var result = LevelPreviewBuilder.PrepareComposed(path, scenario, null,
            new LevelAssemblyOptions { IncludeSky = false }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(4, result.EntityCount);
        Assert.Equal(0, result.MeshCount);
        Assert.Empty(result.Warnings);
        Assert.Equal("terrain", Assert.Single(result.Composition!.Placements).Placement.Identity);
        Assert.Null(result.Preparation.Document);
    }

    /// <summary>Fallback and additive choices preserve tint, alpha, final wrapping, donor precedence and morph timing.</summary>
    /// <param name="donorSurface">Whether a textured donor takes precedence over the requested fallback.</param>
    /// <param name="additive">Whether the immutable recipe supplies the existing class opacity.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DirectAppearanceMatchesLegacyRecipeWithoutMutatingSource(bool donorSurface, bool additive)
    {
        using var fixture = new OmtThumbnailFixture();
        WritePng(fixture.Root, "fallback", new Rgba32(255, 0, 0, 128));
        WritePng(fixture.Root, "donor", new Rgba32(0, 0, 255, 255));
        var textures = new GameTextureLibrary(fixture.Root);
        var original = Scene(hasUv: !donorSurface);
        var donor = donorSurface ? Scene(bitmap: "donor.png") : null;
        var vertices = original.Objects[0].Frames.Select(frame => frame.Vertices.ToArray()).ToArray();
        var opacity = additive ? AdditiveEffects.StrengthFor("C3DHydrant") : null;
        var appearance = new AseAppearanceOptions("fallback.png", opacity);
        var token = TestContext.Current.CancellationToken;

        var actual = AseModelAppearanceBuilder.Build(original, textures, donor, appearance, token);
        var legacy = AseSceneBuilder.Build(Scene(hasUv: !donorSurface), textures,
            donorSurface ? Scene(bitmap: "donor.png") : null, token);
        if (legacy.Textures.Count == 0)
        {
            legacy.Textures.Add(Assert.IsType<ModelTexture>(textures.Resolve("fallback.png", token)));
            foreach (var legacyMaterial in legacy.Materials) legacyMaterial.TextureIndex ??= 0;
        }
        if (opacity is { } strength) AdditiveEffects.Apply(legacy.Materials, strength);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(legacy, out var expected, out var reason, token), reason);

        var material = Assert.Single(actual.Materials);
        var expectedMaterial = Assert.Single(expected!.Materials);
        Assert.Equal(expectedMaterial.BaseColor, material.BaseColor);
        Assert.Equal(expectedMaterial.AlphaMode, material.AlphaMode);
        Assert.Equal(expectedMaterial.AlphaCutoff, material.AlphaCutoff);
        Assert.Equal(expectedMaterial.DoubleSided, material.DoubleSided);
        Assert.Equal(expectedMaterial.Unlit, material.Unlit);
        Assert.Equal(expectedMaterial.Texture, material.Texture);
        Assert.Null(material.RenderState);
        Assert.Equal(expected.Samplers, actual.Samplers);
        Assert.Equal(Assert.Single(expected.Images).CopyContent(), Assert.Single(actual.Images).CopyContent());
        Assert.Equal(donorSurface ? "donor" : "fallback", actual.Images[0].Name);
        var primitive = Assert.Single(Assert.Single(actual.Meshes).Primitives);
        var expectedPrimitive = Assert.Single(Assert.Single(expected.Meshes).Primitives);
        Assert.Equal(expectedPrimitive.Vertices, primitive.Vertices);
        Assert.Equal(expectedPrimitive.MorphTargets[0].PositionDeltas, primitive.MorphTargets[0].PositionDeltas);
        var track = Assert.Single(Assert.Single(actual.Animations).MorphTracks);
        Assert.Equal(expected.Animations[0].MorphTracks[0].Times, track.Times);
        Assert.Equal(expected.Animations[0].MorphTracks[0].Weights, track.Weights);
        var evaluator = new ScenePoseEvaluator(actual, token);
        var pose = evaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        evaluator.EvaluateClip(pose, 0, .5f, token);
        Assert.Equal(new Vector3(0, .5f, 0), pose.GetWorldPositions(0).Span[0]);
        for (var index = 0; index < vertices.Length; index++)
            Assert.Equal(vertices[index], original.Objects[0].Frames[index].Vertices);
        var ordinary = AseModelAppearanceBuilder.Build(Scene(), textures, cancellationToken: token);
        Assert.Equal(new Vector4(.2f, .4f, .6f, 1), Assert.Single(ordinary.Materials).BaseColor);
        Assert.Equal(SceneAlphaMode.Opaque, ordinary.Materials[0].AlphaMode);
        Assert.Empty(ordinary.Images);
    }

    /// <summary>One resolved image suppresses fallback for the complete scene, including other untextured surfaces.</summary>
    [Fact]
    public void ExistingImageSuppressesFallbackAcrossAllMaterials()
    {
        using var fixture = new OmtThumbnailFixture();
        WritePng(fixture.Root, "donor", new Rgba32(0, 0, 255, 255));
        WritePng(fixture.Root, "fallback", new Rgba32(255, 0, 0, 255));
        var source = Scene(bitmap: "donor.png");
        var second = Scene();
        var scene = new AseScene
        {
            Name = source.Name,
            SourceFile = source.SourceFile,
            Materials = [source.Materials[0], second.Materials[0]],
            Objects = [source.Objects[0], new AseGeometryObject
            {
                Name = "untextured", MaterialRef = 1, Frames = second.Objects[0].Frames
            }]
        };
        var actual = AseModelAppearanceBuilder.Build(scene, new GameTextureLibrary(fixture.Root), null,
            new AseAppearanceOptions("fallback.png"), TestContext.Current.CancellationToken);

        Assert.Equal("donor", Assert.Single(actual.Images).Name);
        Assert.Equal(2, actual.Materials.Count);
        Assert.NotNull(actual.Materials[0].Texture);
        Assert.Null(actual.Materials[1].Texture);
        Assert.Equal(new Vector4(.2f, .4f, .6f, 1), actual.Materials[1].BaseColor);
    }

    /// <summary>Cancellation during final UV traversal prevents completion, and an invalid opacity is rejected at capture.</summary>
    [Fact]
    public void CancellationAndInvalidAppearanceCannotPublishCompletedMaterials()
    {
        using var fixture = new OmtThumbnailFixture();
        WritePng(fixture.Root, "fallback", new Rgba32(255, 0, 0, 255));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var materials = new AseAppearanceMaterials(new GameTextureLibrary(fixture.Root), cancellation.Token);
        materials.Resolve("fixture.ase", "fixture.ase", new AseMaterial { Name = "plain" }, false, true);
        var mesh = Assert.Single(AseModelAppearanceBuilder.Build(Scene(),
            cancellationToken: TestContext.Current.CancellationToken).Meshes);
        var appearance = new AseAppearanceOptions("fallback.png", .3f);

        var failure = Assert.Throws<OperationCanceledException>(() => materials.Complete(CanceledMeshes(), appearance));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.Throws<OperationCanceledException>(() => AseModelAppearanceBuilder.Build(
            Scene(), null, null, appearance, cancellation.Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AseAppearanceOptions(additiveOpacity: float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AseAppearanceOptions(additiveOpacity: -1));

        IEnumerable<SceneMesh> CanceledMeshes()
        {
            cancellation.Cancel();
            yield return mesh;
        }
    }

    /// <summary>Authors two original poses with a deliberately repeating UV and no class-bound texture name.</summary>
    private static AseScene Scene(bool hasUv = true, string? bitmap = null) => new()
    {
        Name = "synthetic Levels ASE",
        SourceFile = "__level_ase_recipe__.ase",
        Materials = [new AseMaterial { Name = "plain", Diffuse = new(.2f, .4f, .6f), DiffuseBitmap = bitmap }],
        Objects = [new AseGeometryObject
        {
            Name = "body", MaterialRef = 0,
            Frames = [Frame(0, 0, hasUv), Frame(4800, 1, hasUv)]
        }]
    };

    /// <summary>Retains exact source-space Z-up motion and complete triangle domains.</summary>
    private static AseMeshFrame Frame(int time, float height, bool hasUv) => new()
    {
        TimeValue = time,
        Vertices = [new(0, 0, height), new(1, 0, height), new(0, 1, height)],
        Faces = [new(0, 1, 2, 0)],
        CornerNormals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ],
        TexCoords = hasUv ? [Vector2.Zero, new(2, 0), Vector2.UnitY] : [],
        TexFaces = hasUv ? [new(0, 1, 2)] : []
    };

    /// <summary>Creates tiny independent loose textures under the existing game resolver's explicit png root.</summary>
    private static void WritePng(string root, string name, Rgba32 color)
    {
        var directory = Path.Combine(root, "png");
        Directory.CreateDirectory(directory);
        using var image = new Image<Rgba32>(2, 2, color);
        image.SaveAsPng(Path.Combine(directory, name + ".png"));
    }

    /// <summary>Writes four explicit ASE entities: red, blue, red again and a case-only variant of the red recipe.</summary>
    private static byte[] EntityPopulation()
    {
        using var stream = new MemoryStream();
        stream.Write("TEST"u8);
        Word(stream, 4);
        for (var index = 0; index < 4; index++)
        {
            stream.Write("TEST"u8);
            Word(stream, 6);
            TextProperty(stream, "ObjectTag", "same label");
            TextProperty(stream, "ASEFile", index == 3 ? "BODY.ASE" : "body.ase");
            TextProperty(stream, "PNGFile", index switch
            {
                1 => "blue.png",
                3 => "RED.PNG",
                _ => "red.png"
            });
            var x = BitConverter.SingleToUInt32Bits(10f * index);
            NumericProperty(stream, "PositionX", x);
            NumericProperty(stream, "PositionY", 0);
            NumericProperty(stream, "PositionZ", 0);
            Word(stream, x);
        }
        return stream.ToArray();
    }

    /// <summary>Writes one original text property, retaining both independently stored length fields.</summary>
    private static void TextProperty(Stream stream, string name, string value)
    {
        ShortText(stream, name);
        Word(stream, (uint)GamValueKind.Text);
        Word(stream, checked((uint)value.Length));
        ShortText(stream, value);
    }

    /// <summary>Writes one original real property without reinterpreting its authored bits.</summary>
    private static void NumericProperty(Stream stream, string name, uint value)
    {
        ShortText(stream, name);
        Word(stream, (uint)GamValueKind.Real);
        Word(stream, 4);
        Word(stream, value);
    }

    /// <summary>Writes a GAM count-prefixed ASCII string.</summary>
    private static void ShortText(Stream stream, string value)
    {
        stream.WriteByte(checked((byte)value.Length));
        stream.Write(Encoding.ASCII.GetBytes(value));
    }

    /// <summary>Writes an original big-endian GAM word.</summary>
    private static void Word(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private const string Triangle = """
        *3DSMAX_ASCIIEXPORT 200
        *MATERIAL_LIST {
            *MATERIAL_COUNT 1
            *MATERIAL 0 { *MATERIAL_NAME "plain" *MATERIAL_DIFFUSE 0.2 0.4 0.6 }
        }
        *GEOMOBJECT {
            *NODE_NAME "body"
            *MATERIAL_REF 0
            *MESH {
                *TIMEVALUE 0
                *MESH_NUMVERTEX 3
                *MESH_NUMFACES 1
                *MESH_VERTEX_LIST {
                    *MESH_VERTEX 0 0 0 0
                    *MESH_VERTEX 1 1 0 0
                    *MESH_VERTEX 2 0 1 0
                }
                *MESH_FACE_LIST {
                    *MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_MTLID 0
                }
                *MESH_NUMTVERTEX 3
                *MESH_NUMTVFACES 1
                *MESH_TVERTLIST {
                    *MESH_TVERT 0 0 0 0
                    *MESH_TVERT 1 2 0 0
                    *MESH_TVERT 2 0 1 0
                }
                *MESH_TFACELIST { *MESH_TFACE 0 0 1 2 }
                *MESH_NORMALS {
                    *MESH_FACENORMAL 0 0 0 1
                    *MESH_VERTEXNORMAL 0 0 0 1
                    *MESH_VERTEXNORMAL 1 0 0 1
                    *MESH_VERTEXNORMAL 2 0 0 1
                }
            }
        }
        """;
}
