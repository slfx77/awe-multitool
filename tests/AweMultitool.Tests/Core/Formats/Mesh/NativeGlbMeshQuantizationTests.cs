// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Security.Cryptography;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks quantized imported GLBs through actual AWE preparation, thumbnail, capture admission and original-byte export.</summary>
/// <remarks>Portable checks establish retained geometry and dispatch admission, not GPU execution or game-corpus parity.</remarks>
public sealed class NativeGlbMeshQuantizationTests
{
    private static readonly int[] TriangleIndices = [0, 1, 2];

    /// <summary>Both source routes preserve accessor meaning and identity while registered export retains the original quantized bytes.</summary>
    /// <param name="thumbnail">Whether to invoke the actual thumbnail preparation route.</param>
    /// <returns>Completion after prepared export succeeds despite replacement of the original source file.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationRetainsExactGeometryAndOriginalExport(bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "quantized source.glb");
        var bytes = NativeGlbMeshQuantizationFixture.Create();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);

        var prepared = Prepare(path, thumbnail, token);

        Assert.Null(prepared.Document);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        Assert.Equal(1, scene.DefaultSceneIndex);
        AssertGeometry(scene, token);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnailScene, out var sceneIndex,
            out var reason, token), reason);
        Assert.Same(scene, thumbnailScene);
        Assert.Equal(1, sceneIndex);
        var materialChecks = 0;
        Assert.True(CaptureCommand.TryAdmitNativeScene(null, scene, prepared.NativeUnsupportedReason,
            null, false, (captured, state, currentToken) =>
            {
                materialChecks++;
                Assert.Same(scene, captured);
                Assert.Null(state);
                Assert.Equal(token, currentToken);
            }, out var captureScene, out reason, token), reason);
        Assert.Equal(1, materialChecks);
        Assert.Same(scene, captureScene);

        await File.WriteAllTextAsync(path, "source replaced after quantized preparation", token);
        var exported = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared,
            Path.Combine(directory.Root, "export"), "quantized selected"), token);

        Assert.Equal(1, exported.Triangles);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(exported.OutputPath!, token));
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        Assert.Same(scene, prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        AssertGeometry(scene, token);
    }

    /// <summary>An integer normal without normalization is malformed source and cannot silently select the browser renderer.</summary>
    /// <param name="thumbnail">Whether to invoke thumbnail preparation rather than Models preparation.</param>
    /// <returns>Completion after writing the independently malformed fixture and observing source admission failure.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidQuantizedNormalCannotBecomeCapabilityFallback(bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "malformed quantized source.glb");
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, NativeGlbMeshQuantizationFixture.Create(invalidNormal: true), token);

        Assert.Throws<InvalidDataException>(() => Prepare(path, thumbnail, token));
    }

    /// <summary>Quantization support does not admit unrelated unsupported extensions or discard their original source bytes.</summary>
    /// <param name="thumbnail">Whether to invoke the actual thumbnail source route.</param>
    /// <returns>Completion after retained fallback content survives source-file replacement.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnrelatedUnsupportedExtensionRetainsExplicitFallback(bool thumbnail)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "unsupported quantized source.glb");
        var bytes = NativeGlbMeshQuantizationFixture.Create(unsupportedExtension: true);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);

        var prepared = Prepare(path, thumbnail, token);

        Assert.Null(prepared.Document);
        Assert.Null(prepared.SharedScene);
        Assert.Contains("MULTITOOL_unknown_quantized_fixture", prepared.NativeUnsupportedReason, StringComparison.Ordinal);
        var materialChecked = false;
        Assert.False(CaptureCommand.TryAdmitNativeScene(null, prepared.SharedScene, prepared.NativeUnsupportedReason,
            null, false, (_, _, _) => materialChecked = true, out var scene, out var reason, token));
        Assert.False(materialChecked);
        Assert.Null(scene);
        Assert.Equal(prepared.NativeUnsupportedReason, reason);
        await File.WriteAllTextAsync(path, "unsupported source replaced after preparation", token);
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Equal(bytes, prepared.GetExportGlb(token).Glb);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
    }

    /// <summary>Uses the same source preparation entry points as Models and the thumbnail workflow.</summary>
    /// <param name="path">The fixture's original source path.</param><param name="thumbnail">The selected application route.</param>
    /// <param name="token">The source-preparation lifetime.</param><returns>The owned application preparation.</returns>
    private static ModelPreviewPreparation Prepare(string path, bool thumbnail, CancellationToken token)
    {
        var request = new ModelPreviewRequest(ModelSource.Glb, path, "quantized source");
        return thumbnail ? ModelPreviewBuilder.PrepareThumbnail(request, null, token).Model
            : ModelPreviewBuilder.Prepare(request, cancellationToken: token);
    }

    /// <summary>Checks literal decoded accessor values and placed geometry without using another importer or exporter as an oracle.</summary>
    /// <param name="scene">The exact source-independent document retained by preparation.</param>
    /// <param name="token">The pose-evaluation lifetime.</param>
    private static void AssertGeometry(ModelDocument scene, CancellationToken token)
    {
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(TriangleIndices, primitive.Indices);
        Assert.Equal(new[] { new Vector3(-32768, 0, 0), new Vector3(32767, 0, 0), new Vector3(0, 16384, 0) },
            primitive.Vertices.Select(vertex => vertex.Position));
        Assert.All(primitive.Vertices, vertex => Assert.Equal(-Vector3.UnitZ, vertex.Normal));
        Assert.Equal(new[] { new Vector2(-1, 0), new Vector2(1, 0), new Vector2(0, 1) },
            primitive.Vertices.Select(vertex => vertex.TexCoord));
        var tangents = Assert.IsType<SceneTangents>(primitive.Tangents);
        Assert.Equal(3, tangents.Values.Count);
        Assert.All(tangents.Values, tangent => Assert.Equal(new Vector4(1, 0, 0, -1), tangent));
        var material = scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
        Assert.Equal("quantized surface", material.Name);
        Assert.True(material.Unlit);
        Assert.True(material.DoubleSided);
        var binding = Assert.IsType<SceneTextureBinding>(material.Texture);
        Assert.Equal(NativeGlbDdsFixture.FallbackPng, scene.Images[binding.ImageIndex].CopyContent());
        var node = Assert.Single(scene.Nodes);
        Assert.Equal(Matrix4x4.CreateScale(1f / 32768, 1f / 16384, 1) * Matrix4x4.CreateTranslation(2, 3, 4),
            node.LocalTransform);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, token);
        evaluator.EvaluateRest(pose, token);
        Assert.Equal(new[] { new Vector3(1, 3, 4), new Vector3(2 + 32767f / 32768, 3, 4), new Vector3(2, 4, 4) },
            pose.GetWorldPositions(0).ToArray());
    }
}
