using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the shared writer against frozen legacy output for absent prepared texture bytes.</summary>
public sealed class SharedGltfTextureFallbackTests
{
    /// <summary>Missing prepared art no longer selects a separate writer, while valid later slots and material policy survive.</summary>
    /// <param name="kind">The real source family admitted by the shared export adapter.</param>
    /// <param name="disk">Whether to test the interchange or browser material policy.</param>
    [Theory]
    [InlineData(ModelSourceKind.Ase, false)]
    [InlineData(ModelSourceKind.Ase, true)]
    [InlineData(ModelSourceKind.Omt, false)]
    [InlineData(ModelSourceKind.Omt, true)]
    [InlineData(ModelSourceKind.Granny1, false)]
    [InlineData(ModelSourceKind.Granny1, true)]
    [InlineData(ModelSourceKind.Granny2, false)]
    [InlineData(ModelSourceKind.Granny2, true)]
    public void EmptyImagesUseSharedWriterWithoutChangingLegacyMaterialBehavior(ModelSourceKind kind, bool disk)
    {
        var source = Effects(kind);
        var original = source.Textures[1];
        var bytes = Export(source, disk);
        var legacyBytes = Export(Effects(ModelSourceKind.Generic), disk);
        var graph = ModelRoot.ParseGLB(bytes);
        var legacy = ModelRoot.ParseGLB(legacyBytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Null(legacy.Extras?["multitoolSceneSource"]);
        AssertFallbackProvenance(graph.Extras!["aweTextureFallback"]!.AsObject());
        Assert.Equal(37, graph.Extras!["sourceMarker"]!.GetValue<int>());
        AssertMaterialPolicy(ReadJson(legacyBytes), ReadJson(bytes));
        Assert.Null(graph.LogicalMaterials[0].FindChannel("BaseColor")!.Value.Texture);
        Assert.Null(graph.LogicalMaterials[2].FindChannel("BaseColor")!.Value.Texture);
        var texture = graph.LogicalMaterials[1].FindChannel("BaseColor")!.Value.Texture!;
        Assert.Equal(original.PngBytes, texture.FallbackImage.Content.Content.ToArray());
        Assert.True(texture.PrimaryImage.Content.IsDds);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(source, out var shared, out var reason,
            TestContext.Current.CancellationToken), reason);
        var image = Assert.Single(shared!.Images);
        Assert.Equal(original.PngBytes, image.CopyContent());
        Assert.Equal(Assert.Single(original.MipLevels).CopyContent(), Assert.Single(image.MipLevels).CopyContent());
        Assert.Equal(0, shared.Materials[1].Texture!.Value.ImageIndex);
        Assert.Equal(SceneTextureWrap.ClampToEdge, shared.Samplers[shared.Materials[1].Texture!.Value.SamplerIndex].WrapU);
        AssertSourceUnchanged(source, original);
    }

    /// <summary>An unused empty slot is discarded without changing a preceding valid material or its source ownership.</summary>
    [Fact]
    public void UnreferencedEmptyImageDoesNotForceLegacyExport()
    {
        var source = Effects(ModelSourceKind.Omt);
        source.Materials[0].TextureIndex = null;
        source.Materials[2].TextureIndex = null;
        var projection = AweExportTextures.Prepare(source, TestContext.Current.CancellationToken);
        Assert.NotSame(source, projection);
        Assert.Same(source.Materials[0], projection.Materials[0]);
        Assert.Same(source.Textures[1], Assert.Single(projection.Textures));
        Assert.Equal(0, projection.Materials[1].TextureIndex);
        Assert.Same(projection, AweExportTextures.Prepare(projection, TestContext.Current.CancellationToken));
        Assert.NotNull(ModelRoot.ParseGLB(Export(source, false)).Extras?["multitoolSceneSource"]);
        Assert.Equal(3, source.Textures.Count);
    }

    /// <summary>Compaction preserves repeated material identity and does not reinterpret invalid source bindings.</summary>
    [Fact]
    public void MaterialAliasesAndInvalidBindingsRetainTheirMeaning()
    {
        var source = Effects(ModelSourceKind.Omt);
        source.Materials.Add(source.Materials[0]);
        source.Materials.Add(new RenderMaterial { Name = "negative-index", TextureIndex = -1 });
        source.Materials.Add(new RenderMaterial { Name = "past-end", TextureIndex = 3 });
        var projection = AweExportTextures.Prepare(source, TestContext.Current.CancellationToken);
        Assert.Same(projection.Materials[0], projection.Materials[3]);
        Assert.NotSame(source.Materials[0], projection.Materials[0]);
        Assert.Null(projection.Materials[0].TextureIndex);
        Assert.Same(source.Materials[4], projection.Materials[4]);
        Assert.Same(source.Materials[5], projection.Materials[5]);
        Assert.Equal(-1, projection.Materials[4].TextureIndex);
        Assert.Equal(3, projection.Materials[5].TextureIndex);
    }

    /// <summary>Exact native/source admission still refuses missing encoded images; compatibility export is the only projection.</summary>
    [Fact]
    public void NativeAndOrdinarySourceAdaptationKeepMissingTextureRefusal()
    {
        var source = Effects(ModelSourceKind.Omt);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out var nativeReason,
            TestContext.Current.CancellationToken));
        Assert.Contains("unresolved encoded image", nativeReason, StringComparison.OrdinalIgnoreCase);
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(source, out _, out _, TestContext.Current.CancellationToken));
        Assert.Equal(3, source.Textures.Count);
        Assert.Equal(0, source.Materials[0].TextureIndex);
    }

    /// <summary>Missing prepared images cannot force native file exports back into four-slot skin reduction.</summary>
    /// <param name="matrixAnimation">Whether the source carries complete matrix controls instead of translation keys.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingImageRetainsFullSkinAndAnimationInGeneratedNativeFiles(bool matrixAnimation)
    {
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 5, matrixAnimation);
        source.Textures.Add(new ModelTexture { Name = "missing", PngBytes = [] });
        source.Materials[0].TextureIndex = 0;
        var result = GltfModelExporter.BuildExportGlbBytes(source, TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Triangles);
        var graph = ModelRoot.ParseGLB(Assert.IsType<byte[]>(result.GlbBytes));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.NotNull(graph.Extras?["aweTextureFallback"]);
        Assert.NotNull(graph.LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1"));
        Assert.Equal(5, Assert.Single(graph.LogicalSkins).JointsCount);
        var prepared = ModelPreviewPreparation.FromGlb(result.GlbBytes!, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.NotEmpty(scene.Animations);
        if (matrixAnimation) Assert.NotEmpty(scene.Animations[0].MatrixTracks);
        else Assert.NotEmpty(scene.Animations[0].TransformTracks);
        Assert.Equal(0, source.Materials[0].TextureIndex);
        Assert.Single(source.Textures);
    }

    /// <summary>Existing provenance is not overwritten, and cancellation cannot expose a partly remapped source.</summary>
    [Fact]
    public void MetadataCollisionAndCancellationLeaveTheSourceUntouched()
    {
        var source = Effects(ModelSourceKind.Omt);
        source.ExtrasJson = "{\"aweTextureFallback\":{\"source\":true}}";
        Assert.Throws<InvalidDataException>(() => AweExportTextures.Prepare(source, TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => AweExportTextures.Prepare(source, new CancellationToken(true)));
        Assert.Equal("{\"aweTextureFallback\":{\"source\":true}}", source.ExtrasJson);
        Assert.Equal(3, source.Textures.Count);
        Assert.Equal(0, source.Materials[0].TextureIndex);
        Assert.Equal(1, source.Materials[1].TextureIndex);
    }

    /// <summary>Malformed nonempty PNG bytes are not reclassified as absent prepared art.</summary>
    [Fact]
    public void NonemptyMalformedImageIsNotSilentlyDiscarded()
    {
        var source = Effects(ModelSourceKind.Omt);
        source.Textures.Clear();
        source.Textures.Add(new ModelTexture { Name = "invalid", Width = 1, Height = 1, PngBytes = [1, 2, 3, 4] });
        Assert.Same(source, AweExportTextures.Prepare(source, TestContext.Current.CancellationToken));
        Assert.ThrowsAny<Exception>(() =>
            GltfModelExporter.BuildBrowserGlbBytes(source, TestContext.Current.CancellationToken));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, source.Textures[0].PngBytes);
    }

    /// <summary>Builds identical real effect geometry for current exports and the frozen legacy baseline.</summary>
    /// <param name="kind">The source family, with Generic identifying the frozen legacy fixture.</param>
    /// <returns>A source with two empty slots around valid art and three distinct material policies.</returns>
    private static LegacyModelDocument Effects(ModelSourceKind kind)
    {
        var original = NativeLegacyGlbFixture.Effects();
        var result = new LegacyModelDocument
        {
            Name = original.Name,
            SourceKind = kind,
            SourceIdentity = original.SourceIdentity,
            ExtrasJson = "{\"sourceMarker\":37}"
        };
        result.Nodes.AddRange(original.Nodes);
        result.Meshes.AddRange(original.Meshes);
        result.Scenes.AddRange(original.Scenes);
        result.Materials.AddRange(original.Materials);
        result.Textures.Add(new ModelTexture { Name = "missing", Width = 7, Height = 9, PngBytes = [], SourceChunkId = 41 });
        result.Textures.Add(new ModelTexture
        {
            Name = "valid",
            Width = 2,
            Height = 2,
            PngBytes = Png(2),
            MipLevels = [new SceneImageMipLevel(1, 1, Png(1))],
            SourceChunkId = 42
        });
        result.Textures.Add(new ModelTexture { Name = "unused", PngBytes = [], SourceChunkId = 43 });
        result.Materials[0].TextureIndex = 0;
        result.Materials[0].BaseColor = new Vector4(.25f, .5f, .75f, .6f);
        result.Materials[0].AlphaMode = ModelAlphaMode.Mask;
        result.Materials[0].AlphaCutoff = .3f;
        result.Materials[0].Unlit = false;
        result.Materials[1].TextureIndex = 1;
        result.Materials[1].AlphaMode = ModelAlphaMode.Blend;
        result.Materials[1].RepeatTexture = false;
        result.Materials[2].TextureIndex = 0;
        result.Materials[2].BaseColor = new Vector4(1, 0, 1, .7f);
        return result;
    }

    /// <summary>Reads the frozen Generic baseline or exercises the current production output route.</summary>
    /// <param name="source">The prepared input identifying the baseline or current export.</param>
    /// <param name="disk">Whether to invoke the ordinary disk export entry point.</param>
    /// <returns>Frozen legacy or current encoded GLB bytes.</returns>
    private static byte[] Export(LegacyModelDocument source, bool disk) => source.SourceKind == ModelSourceKind.Generic
        ? LegacyGltfBaseline.Read(source, disk)
        : ExportActual(source, disk);

    /// <summary>Runs actual browser or staged disk output.</summary>
    /// <param name="source">The complete prepared input.</param>
    /// <param name="disk">Whether to invoke the ordinary disk export entry point.</param>
    /// <returns>The emitted GLB bytes after confirming the original instance triangle count.</returns>
    private static byte[] ExportActual(LegacyModelDocument source, bool disk)
    {
        if (!disk)
        {
            var result = GltfModelExporter.BuildBrowserGlbBytes(source, TestContext.Current.CancellationToken);
            Assert.Equal(7, result.Triangles);
            return Assert.IsType<byte[]>(result.GlbBytes);
        }
        using var directory = new ModelExportTestDirectory();
        var output = GltfModelExporter.Save(source, directory.Root, "textures", TestContext.Current.CancellationToken);
        Assert.Equal(7, output.Triangles);
        return File.ReadAllBytes(Assert.IsType<string>(output.OutputPath));
    }

    /// <summary>Compares visible factors and aliases while allowing the shared writer's additional provenance and mip carriers.</summary>
    /// <param name="expected">The JSON decoded from the frozen legacy baseline.</param>
    /// <param name="actual">The JSON emitted by the shared writer.</param>
    private static void AssertMaterialPolicy(JsonObject expected, JsonObject actual)
    {
        foreach (var reference in expected["materials"]!.AsArray())
        {
            var name = reference!["name"]!.GetValue<string>();
            var material = Assert.Single(actual["materials"]!.AsArray(), row => row!["name"]!.GetValue<string>() == name)!;
            Assert.True(JsonNode.DeepEquals(reference["pbrMetallicRoughness"]?["baseColorFactor"],
                material["pbrMetallicRoughness"]?["baseColorFactor"]));
            Assert.True(JsonNode.DeepEquals(reference["alphaMode"], material["alphaMode"]));
            Assert.True(JsonNode.DeepEquals(reference["alphaCutoff"], material["alphaCutoff"]));
            Assert.True(JsonNode.DeepEquals(reference["doubleSided"], material["doubleSided"]));
            Assert.True(JsonNode.DeepEquals(reference["extensions"]?["KHR_materials_unlit"],
                material["extensions"]?["KHR_materials_unlit"]));
            Assert.True(JsonNode.DeepEquals(reference["extras"]?["blend"], material["extras"]?["blend"]));
        }
    }

    /// <summary>Checks source indices and the declared omission policy in the serialized output.</summary>
    /// <param name="fallback">The GLB's texture fallback record.</param>
    private static void AssertFallbackProvenance(JsonObject fallback)
    {
        Assert.Equal(1, fallback["version"]!.GetValue<int>());
        Assert.Equal("legacy-empty-png-untextured", fallback["policy"]!.GetValue<string>());
        var textures = fallback["textures"]!.AsArray();
        Assert.Equal(3, textures.Count);
        Assert.Equal(0, textures[0]!["sourceTexture"]!.GetValue<int>());
        Assert.Null(textures[0]!["exportTexture"]);
        Assert.Equal("missing", textures[0]!["name"]!.GetValue<string>());
        Assert.Equal(41, textures[0]!["sourceChunkId"]!.GetValue<int>());
        Assert.Equal(7, textures[0]!["width"]!.GetValue<int>());
        Assert.Equal(9, textures[0]!["height"]!.GetValue<int>());
        Assert.Equal(1, textures[1]!["sourceTexture"]!.GetValue<int>());
        Assert.Equal(0, textures[1]!["exportTexture"]!.GetValue<int>());
        Assert.Equal(2, textures[2]!["sourceTexture"]!.GetValue<int>());
        Assert.Null(textures[2]!["exportTexture"]);
        var materials = fallback["materials"]!.AsArray();
        Assert.Equal(3, materials.Count);
        for (var index = 0; index < materials.Count; index++)
        {
            Assert.Equal(index, materials[index]!["sourceMaterial"]!.GetValue<int>());
            Assert.Equal(index == 1 ? 1 : 0, materials[index]!["sourceTexture"]!.GetValue<int>());
            Assert.Equal(index == 1 ? 0 : (int?)null, materials[index]!["exportTexture"]?.GetValue<int>());
        }
    }

    /// <summary>Checks original source collections and bytes after projection, material baking and shared serialization.</summary>
    /// <param name="source">The original source still owned by the caller.</param>
    /// <param name="valid">The exact original valid texture object.</param>
    private static void AssertSourceUnchanged(LegacyModelDocument source, ModelTexture valid)
    {
        Assert.Equal(3, source.Textures.Count);
        Assert.Same(valid, source.Textures[1]);
        Assert.Empty(source.Textures[0].PngBytes);
        Assert.Equal(0, source.Materials[0].TextureIndex);
        Assert.Equal(1, source.Materials[1].TextureIndex);
        Assert.Equal(0, source.Materials[2].TextureIndex);
        Assert.Equal("{\"sourceMarker\":37}", source.ExtrasJson);
    }

    /// <summary>Decodes the actual GLB JSON chunk rather than reading pre-serialization metadata.</summary>
    /// <param name="bytes">The real writer result.</param>
    /// <returns>The parsed GLB root.</returns>
    private static JsonObject ReadJson(byte[] bytes) => JsonNode.Parse(bytes.AsSpan(20,
        checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12)))))!.AsObject();

    /// <summary>Creates small known art with an explicit color and alpha.</summary>
    /// <param name="size">The square level dimension.</param>
    /// <returns>An owned encoded PNG level.</returns>
    private static byte[] Png(int size)
    {
        using var image = new Image<Rgba32>(size, size, new Rgba32(11, 71, 139, 177));
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }
}
