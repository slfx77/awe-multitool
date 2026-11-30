using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks generated GUI file exports independently of retained browser projection and original GLB bytes.</summary>
public sealed class SharedGltfPreparedExportTests
{
    private static readonly float[] SampleTimes = [0, .5f, 1, 0];

    /// <summary>A prewarmed browser cannot truncate file skinning or change the GUI's additive art and matrix playback.</summary>
    /// <param name="kind">The representative Granny producer.</param>
    /// <param name="influenceCount">Complete source slots, including slots beyond the browser's four.</param>
    /// <param name="matrixAnimation">Whether the final influence receives raw-matrix animation.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1, 5, false)]
    [InlineData(ModelSourceKind.Granny2, 10, true)]
    public async Task PreparedExportRetainsFullSkinAndGuiMaterials(
        ModelSourceKind kind, int influenceCount, bool matrixAnimation)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(kind, influenceCount, matrixAnimation);
        var art = AddAdditiveArt(source);
        var browserCalls = 0;
        var fileCalls = 0;
        var prepared = new ModelPreviewPreparation(source, 1, export: document =>
        {
            browserCalls++;
            return GltfModelExporter.BuildGlbBytes(document);
        }, exportForFile: (document, cancellationToken) =>
        {
            fileCalls++;
            return GltfModelExporter.BuildExportGlbBytes(document, cancellationToken);
        });
        var browser = prepared.GetGlb(token);
        Assert.Null(ModelRoot.ParseGLB(browser.Glb!).LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1"));
        var request = new ModelExportRequest(prepared, output.Root, "prepared");
        var first = await AweOperations.ExportModelAsync(request, token);
        var second = await AweOperations.ExportModelAsync(request, token);
        Assert.Equal(first, second);
        Assert.Equal(1, second.Triangles);
        var bytes = await File.ReadAllBytesAsync(second.OutputPath!, token);
        Assert.Equal(prepared.GetExportGlb(token).Glb, bytes);
        Assert.Same(browser.Glb, prepared.GetGlb(token).Glb);
        Assert.Equal(browser.Triangles, prepared.Triangles);
        Assert.Equal(1, browserCalls);
        Assert.Equal(1, fileCalls);
        Assert.Single(Directory.GetFiles(output.Root));
        AssertFullSkinAndMaterials(source, bytes, art, matrixAnimation);
        Assert.Equal(art, source.Textures[0].PngBytes);
        Assert.Equal(ModelAlphaMode.Add, source.Materials[0].AlphaMode);
    }

    /// <summary>Failed or canceled file work preserves both the destination and browser cache, and retries only the file writer.</summary>
    /// <param name="cancel">Whether the first file writer returns after cancellation instead of throwing an encoding error.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileFailureAndCancellationDoNotPoisonEitherCache(bool cancel)
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false);
        var browser = GltfModelExporter.BuildGlbBytes(source);
        var encoded = GltfModelExporter.BuildExportGlbBytes(source, token);
        Directory.CreateDirectory(output.Root);
        var path = Path.Combine(output.Root, "retry.glb");
        await File.WriteAllBytesAsync(path, browser.GlbBytes!, token);
        using var cancellation = new CancellationTokenSource();
        var expectedFailure = new InvalidDataException("Synthetic full-influence export failure.");
        var browserCalls = 0;
        var fileCalls = 0;
        var prepared = new ModelPreviewPreparation(source, 1, export: _ =>
        {
            browserCalls++;
            return (browser.GlbBytes, 17);
        }, exportForFile: (document, currentToken) =>
        {
            Assert.Same(source, document);
            if (++fileCalls == 1)
            {
                if (!cancel) throw expectedFailure;
                Assert.Equal(cancellation.Token, currentToken);
                cancellation.Cancel();
            }
            return encoded;
        });
        var preview = prepared.GetGlb(token);
        var request = new ModelExportRequest(prepared, output.Root, "retry");
        if (cancel)
        {
            var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                AweOperations.ExportModelAsync(request, cancellation.Token));
            Assert.Equal(cancellation.Token, failure.CancellationToken);
        }
        else
            Assert.Same(expectedFailure, await Assert.ThrowsAsync<InvalidDataException>(() =>
                AweOperations.ExportModelAsync(request, token)));
        Assert.Equal(browser.GlbBytes, await File.ReadAllBytesAsync(path, token));
        Assert.Same(preview.Glb, prepared.GetGlb(token).Glb);
        Assert.Same(source, prepared.Document);
        var retried = await AweOperations.ExportModelAsync(request, token);
        Assert.Equal(encoded.GlbBytes, await File.ReadAllBytesAsync(retried.OutputPath!, token));
        Assert.Same(encoded.GlbBytes, prepared.GetExportGlb(token).Glb);
        Assert.Equal(encoded.Triangles, retried.Triangles);
        Assert.Equal(17, prepared.Triangles);
        Assert.Equal(1, browserCalls);
        Assert.Equal(2, fileCalls);
        Assert.Throws<OperationCanceledException>(() => prepared.GetExportGlb(new CancellationToken(canceled: true)));
        Assert.Equal(2, fileCalls);
        Assert.Single(Directory.GetFiles(output.Root));
    }

    /// <summary>Reopened complete GLBs retain exact source bytes and never invoke either generated-model encoder.</summary>
    [Fact]
    public async Task DirectGlbKeepsOriginalFullInfluenceBytes()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny2, 10, true);
        var bytes = GltfModelExporter.BuildExportGlbBytes(source, token).GlbBytes!;
        var prepared = new ModelPreviewPreparation(null, 1, bytes,
            export: _ => throw new InvalidOperationException("Original GLB must not enter the browser writer."),
            exportForFile: (_, _) => throw new InvalidOperationException("Original GLB must not enter the file writer."));
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        var saved = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "original"), token);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(saved.OutputPath!, token));
    }

    /// <summary>Ordinary generated models keep their single successful cache and do not request a full-influence file writer.</summary>
    [Fact]
    public void OrdinaryModelReusesBrowserCache()
    {
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false);
        var original = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = original.MaterialIndex,
            Vertices = original.Vertices,
            Indices = original.Indices,
            VertexSkin = original.VertexSkin!.Select(static binding => binding with { AllInfluences = null }).ToArray()
        };
        var encoded = GltfModelExporter.BuildGlbBytes(source);
        var calls = 0;
        var prepared = new ModelPreviewPreparation(source, 1, export: _ => { calls++; return encoded; },
            exportForFile: (_, _) => throw new InvalidOperationException("Ordinary skin must reuse its original cache."));
        Assert.Same(encoded.GlbBytes, prepared.GetExportGlb(token).Glb);
        Assert.Same(encoded.GlbBytes, prepared.GetGlb(token).Glb);
        Assert.Same(encoded.GlbBytes, prepared.GetExportGlb(token).Glb);
        Assert.Equal(1, calls);
    }

    /// <summary>Completing missing skin rows preserves every available influence and permits both file export workflows.</summary>
    [Fact]
    public async Task IncompleteFullInfluenceFileExportPreservesAvailableBindings()
    {
        using var output = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var source = SharedGltfExportTests.FullInfluenceSkin(ModelSourceKind.Granny1, 5, false);
        var original = GltfModelExporter.BuildExportGlbBytes(source, token).GlbBytes!;
        Directory.CreateDirectory(output.Root);
        var path = Path.Combine(output.Root, "preserved.glb");
        await File.WriteAllBytesAsync(path, original, token);
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Indices = [.. primitive.Indices, 1, 3, 2],
            Vertices = [.. primitive.Vertices, primitive.Vertices[0]],
            VertexSkin = primitive.VertexSkin
        };
        var prepared = new ModelPreviewPreparation(source, 1);
        Assert.NotNull(prepared.GetGlb(token).Glb);
        var encoded = prepared.GetExportGlb(token);
        Assert.Equal(2, encoded.Triangles);
        var saved = GltfModelExporter.Save(source, output.Root, "preserved", token);
        Assert.Equal(2, saved.Triangles);
        var cli = ModelRoot.ParseGLB(await File.ReadAllBytesAsync(path, token));
        Assert.NotNull(cli.Extras?["aweAttributeDefaults"]);
        Assert.NotNull(cli.LogicalMeshes[0].Primitives[0].GetVertexAccessor("JOINTS_1"));
        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, "preserved"), token);
        var bytes = await File.ReadAllBytesAsync(path, token);
        Assert.Equal(encoded.Glb, bytes);
        Assert.NotEqual(original, bytes);
        Assert.Equal(2, result.Triangles);
        var exported = ModelRoot.ParseGLB(bytes).LogicalMeshes[0].Primitives[0];
        Assert.Equal(.5f, exported.GetVertexAccessor("WEIGHTS_1").AsVector4Array()[0].X);
        Assert.Equal(Vector4.UnitX, exported.GetVertexAccessor("WEIGHTS_0").AsVector4Array()[3]);
        Assert.Equal(Vector4.Zero, exported.GetVertexAccessor("WEIGHTS_1").AsVector4Array()[3]);
        Assert.Equal(3, source.Meshes[0].Primitives[0].VertexSkin!.Count);
        Assert.Same(primitive.VertexSkin, source.Meshes[0].Primitives[0].VertexSkin);
        Assert.Single(Directory.GetFiles(output.Root));
    }

    /// <summary>Adds pixels whose alpha deliberately differs from their brightest color channel.</summary>
    /// <param name="source">The owned test model receiving the additive material and original PNG.</param>
    /// <returns>A separate copy of the authored PNG for exact file and source comparisons.</returns>
    private static byte[] AddAdditiveArt(LegacyModelDocument source)
    {
        using var image = new Image<Rgba32>(2, 1);
        image[0, 0] = new Rgba32(17, 51, 34, 7);
        image[1, 0] = new Rgba32(192, 16, 32, 254);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        var bytes = stream.ToArray();
        source.Textures.Add(new ModelTexture
        {
            Name = "gui additive art",
            PngBytes = bytes,
            Width = 2,
            Height = 1,
            HasTransparency = true,
            HasSoftAlpha = true
        });
        source.Materials[0].TextureIndex = 0;
        source.Materials[0].AlphaMode = ModelAlphaMode.Add;
        source.Materials[0].BaseColor = new Vector4(.8f, .6f, .4f, .3f);
        return (byte[])bytes.Clone();
    }

    /// <summary>Checks actual skin buffers, preserved art and independently calculated native points after file reopening.</summary>
    /// <param name="source">The source model with all positive influence weights.</param>
    /// <param name="bytes">The actual file bytes from the registered operation.</param>
    /// <param name="art">The original encoded texture that GUI export must retain exactly.</param>
    /// <param name="matrixAnimation">Whether the model needs both matrix protocol declarations.</param>
    private static void AssertFullSkinAndMaterials(LegacyModelDocument source, byte[] bytes, byte[] art, bool matrixAnimation)
    {
        var token = TestContext.Current.CancellationToken;
        var graph = ModelRoot.ParseGLB(bytes);
        var primitive = Assert.Single(Assert.Single(graph.LogicalMeshes).Primitives);
        var sourcePrimitive = source.Meshes[0].Primitives[0];
        var influences = sourcePrimitive.VertexSkin![0].AllInfluences!;
        for (var influence = 0; influence < influences.Count; influence++)
        {
            var set = influence / 4;
            var slot = influence % 4;
            Assert.Equal(influences[influence].JointIndex, primitive.GetVertexAccessor("JOINTS_" + set).AsVector4Array()[0][slot]);
            Assert.Equal(influences[influence].Weight, primitive.GetVertexAccessor("WEIGHTS_" + set).AsVector4Array()[0][slot]);
        }
        var material = primitive.Material;
        Assert.Equal("add", material.Extras!["blend"]!.GetValue<string>());
        var channel = material.FindChannel("BaseColor")!.Value;
        Assert.Equal(source.Materials[0].BaseColor, channel.Color);
        Assert.True(channel.Texture!.PrimaryImage.Content.IsPng);
        Assert.Equal(art, channel.Texture.PrimaryImage.Content.Content.ToArray());
        if (matrixAnimation)
        {
            Assert.NotNull(graph.Extras?["multitoolMatrixAnimations"]);
            Assert.NotNull(graph.Extras?["aweMatrixAnimations"]);
        }
        var reopened = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity, token);
        Assert.Null(reopened.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(reopened.SharedScene);
        var nativeMaterial = scene.Materials[scene.Meshes[0].Primitives[0].MaterialIndex!.Value];
        Assert.Equal(SceneAlphaMode.Additive, nativeMaterial.AlphaMode);
        Assert.Equal(art, scene.Images[nativeMaterial.Texture!.Value.ImageIndex].CopyContent());
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        Assert.Single(pose.Instances);
        foreach (var time in SampleTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            var shift = new Vector3(0, influences[^1].Weight * (6 + 4 * time), 0);
            var actual = pose.GetWorldPositions(0).Span;
            for (var vertex = 0; vertex < sourcePrimitive.Vertices.Length; vertex++)
                Assert.True(Vector3.Distance(sourcePrimitive.Vertices[vertex].Position + shift, actual[vertex]) < .0001f);
        }
    }
}
