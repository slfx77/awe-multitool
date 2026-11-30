using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks legacy material and empty-result behavior through the normalized export path.</summary>
public sealed class SharedGltfMaterialFallbackTests
{
    /// <summary>Missing prepared references retain the old white surface without weakening native OMT source admission.</summary>
    /// <param name="index">The original missing material reference, including the explicit collision sentinel.</param>
    /// <param name="disk">Whether to exercise disk publication or browser serialization.</param>
    [Theory]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    [InlineData(-2, false)]
    [InlineData(-2, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(int.MaxValue, false)]
    [InlineData(int.MaxValue, true)]
    public void MissingMaterialUsesSharedDefaultWithOriginalReference(int index, bool disk)
    {
        var token = TestContext.Current.CancellationToken;
        var source = Triangle(ModelSourceKind.Omt, index);
        var primitive = source.Meshes[0].Primitives[0];
        var bytes = Export(source, disk);
        var legacy = Export(Triangle(ModelSourceKind.Generic, index), disk);
        var graph = ModelRoot.ParseGLB(bytes);
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Null(ModelRoot.ParseGLB(legacy).Extras?["multitoolSceneSource"]);
        var metadata = Assert.IsType<JsonObject>(graph.Extras?["aweMaterialFallback"]);
        Assert.Equal(1, metadata["version"]!.GetValue<int>());
        Assert.Equal("legacy-white-unlit-double-sided", metadata["policy"]!.GetValue<string>());
        Assert.Equal(1, metadata["sourceMaterialCount"]!.GetValue<int>());
        var row = Assert.Single(metadata["references"]!.AsArray())!;
        Assert.Equal(0, row["preparedMesh"]!.GetValue<int>());
        Assert.Equal(0, row["preparedPrimitive"]!.GetValue<int>());
        Assert.Equal(index, row["sourceMaterial"]!.GetValue<int>());
        Assert.Equal(1, row["exportMaterial"]!.GetValue<int>());
        var expected = UsedMaterial(legacy);
        var actual = UsedMaterial(bytes);
        Assert.Equal(expected.BaseColor, actual.BaseColor);
        Assert.Equal(Vector4.One, actual.BaseColor);
        Assert.Equal(expected.AlphaMode, actual.AlphaMode);
        Assert.Equal(expected.DoubleSided, actual.DoubleSided);
        Assert.Equal(expected.Unlit, actual.Unlit);
        Assert.True(actual.DoubleSided);
        Assert.True(actual.Unlit);
        Assert.Null(actual.Texture);
        Assert.Same(primitive, source.Meshes[0].Primitives[0]);
        Assert.Equal(index, primitive.MaterialIndex);
        Assert.Equal("{\"origin\":7}", source.ExtrasJson);
        if (index != -1)
        {
            Assert.False(ModelNeutralSceneAdapter.TryAdapt(source, out _, out _, token));
            Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
        }
    }

    /// <summary>Originally empty documents complete normalization without invoking another writer or creating output.</summary>
    /// <param name="kind">The actual application producer identity.</param>
    [Theory]
    [InlineData(ModelSourceKind.Ase)]
    [InlineData(ModelSourceKind.Omt)]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void EmptySourceProducesSharedEmptyResult(ModelSourceKind kind)
    {
        var token = TestContext.Current.CancellationToken;
        using var output = new ModelExportTestDirectory();
        var source = Triangle(kind, 0);
        source.Meshes.Clear();
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(source, out var normalized, out var reason, token), reason);
        Assert.Empty(normalized!.Meshes);
        Assert.Equal(0, SceneValidation.CountSceneTriangles(normalized, token));
        var browser = GltfModelExporter.BuildBrowserGlbBytes(source, token);
        var generated = GltfModelExporter.BuildExportGlbBytes(source, token);
        var saved = GltfModelExporter.Save(source, output.Root, "empty", token);
        Assert.Null(browser.GlbBytes);
        Assert.Null(generated.GlbBytes);
        Assert.Null(saved.OutputPath);
        Assert.Equal(0, browser.Triangles);
        Assert.Equal(0, generated.Triangles);
        Assert.Equal(0, saved.Triangles);
        Assert.False(Directory.Exists(output.Root));
        Assert.Single(source.Nodes);
        Assert.Single(source.Materials);
    }

    /// <summary>Source metadata conflicts and cancellation cannot overwrite provenance or create a partial file.</summary>
    [Fact]
    public void ReservedMaterialRecordAndCancellationPreserveSource()
    {
        var token = TestContext.Current.CancellationToken;
        using var output = new ModelExportTestDirectory();
        var source = Triangle(ModelSourceKind.Omt, -2);
        const string metadata = "{\"aweMaterialFallback\":{\"source\":true}}";
        source.ExtrasJson = metadata;
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.Save(source, output.Root, "collision", token));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(source, output.Root, "canceled",
            new CancellationToken(true)));
        Assert.Equal(metadata, source.ExtrasJson);
        Assert.Equal(-2, source.Meshes[0].Primitives[0].MaterialIndex);
        Assert.False(Directory.Exists(output.Root));
    }

    /// <summary>Already resolved surfaces retain their original material without a generated fallback record.</summary>
    [Fact]
    public void ValidMaterialNeedsNoFallbackRecord()
    {
        var bytes = Export(Triangle(ModelSourceKind.Omt, 0), false);
        Assert.Null(ModelRoot.ParseGLB(bytes).Extras?["aweMaterialFallback"]);
        Assert.Equal(new Vector4(1, 0, 0, 1), UsedMaterial(bytes).BaseColor);
    }

    /// <summary>Builds identical geometry and source materials for current exports and the frozen legacy baseline.</summary>
    /// <param name="kind">The source family, with Generic identifying the frozen legacy fixture.</param>
    /// <param name="materialIndex">The original primitive reference.</param>
    /// <returns>A privately owned one-triangle scene.</returns>
    private static LegacyModelDocument Triangle(ModelSourceKind kind, int materialIndex)
    {
        var source = new LegacyModelDocument
        {
            Name = "fallback",
            SourceKind = kind,
            SourceIdentity = "fixture:fallback",
            ExtrasJson = "{\"origin\":7}"
        };
        source.Materials.Add(new RenderMaterial { Name = "authored", Unlit = true, BaseColor = new Vector4(1, 0, 0, 1) });
        var mesh = new ModelMesh { Name = "mesh" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = materialIndex,
            Indices = [0, 1, 2],
            Vertices = [new(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)]
        });
        source.Meshes.Add(mesh);
        source.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0 });
        source.Scenes.Add(new ModelScene { Name = "scene", RootNodeIndices = { 0 } });
        return source;
    }

    /// <summary>Reads the frozen Generic baseline or exercises the current production output route.</summary>
    /// <param name="source">The prepared source identifying the baseline or current export.</param>
    /// <param name="disk">Whether to use the disk export entry point.</param>
    /// <returns>Frozen legacy or current encoded GLB bytes.</returns>
    private static byte[] Export(LegacyModelDocument source, bool disk) => source.SourceKind == ModelSourceKind.Generic
        ? LegacyGltfBaseline.Read(source, disk)
        : ExportActual(source, disk);

    /// <summary>Runs actual encoding or staged publication and checks triangle counts.</summary>
    /// <param name="source">The prepared source model.</param>
    /// <param name="disk">Whether to use the disk export entry point.</param>
    /// <returns>The generated GLB bytes.</returns>
    private static byte[] ExportActual(LegacyModelDocument source, bool disk)
    {
        var token = TestContext.Current.CancellationToken;
        if (!disk) return Assert.IsType<byte[]>(GltfModelExporter.BuildBrowserGlbBytes(source, token).GlbBytes);
        using var output = new ModelExportTestDirectory();
        var saved = GltfModelExporter.Save(source, output.Root, "material", token);
        Assert.Equal(1, saved.Triangles);
        return File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
    }

    /// <summary>Resolves the surface actually used by the exported triangle, independently of unused source materials.</summary>
    /// <param name="bytes">The real encoded model.</param>
    /// <returns>The imported surface selected by the primitive's material reference.</returns>
    private static SceneMaterial UsedMaterial(byte[] bytes)
    {
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "fallback", "fixture:fallback",
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        return scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
    }
}
